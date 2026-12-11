using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using DiskAudit.Models;
using Microsoft.Win32.SafeHandles;

namespace DiskAudit.Scanning;

/// <summary>
/// Быстрый скан NTFS: читает главную файловую таблицу (MFT) тома напрямую, как WizTree.
/// Том открывается ТОЛЬКО на чтение (GENERIC_READ). Требуются права администратора.
/// </summary>
public static class MftScanner
{
    private const uint GENERIC_READ = 0x80000000;
    private const uint FILE_SHARE_READ = 0x1, FILE_SHARE_WRITE = 0x2, FILE_SHARE_DELETE = 0x4;
    private const uint OPEN_EXISTING = 3;
    private const long RefMask = 0x0000FFFFFFFFFFFF;
    private const uint FileSignature = 0x454C4946; // "FILE"
    private const int ChunkSize = 8 * 1024 * 1024;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode,
        IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    public static ScanResult Scan(string driveRoot, ScanCounters counters, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        counters.Phase = "Чтение MFT";
        string letter = driveRoot.Substring(0, 2); // "C:"

        using var volume = CreateFileW(@"\\.\" + letter, GENERIC_READ,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (volume.IsInvalid)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Не удалось открыть том " + letter + " на чтение");

        // --- Загрузочный сектор ---
        var boot = new byte[4096];
        ReadExact(volume, boot, 0);
        if (Encoding.ASCII.GetString(boot, 3, 4) != "NTFS")
            throw new InvalidOperationException("Том не NTFS");

        int bytesPerSector = BitConverter.ToUInt16(boot, 0x0B);
        int spcRaw = boot[0x0D];
        long sectorsPerCluster = spcRaw <= 0x80 ? spcRaw : 1L << (256 - spcRaw);
        long clusterSize = bytesPerSector * sectorsPerCluster;
        long mftLcn = BitConverter.ToInt64(boot, 0x30);
        int cpr = (sbyte)boot[0x40];
        int recordSize = cpr > 0 ? (int)(cpr * clusterSize) : 1 << -cpr;
        if (bytesPerSector < 512 || clusterSize <= 0 || recordSize < 512 || recordSize > 65536)
            throw new InvalidOperationException("Неожиданные параметры NTFS");

        // --- Запись 0 ($MFT): где лежит сама таблица ---
        int firstLen = (int)(((recordSize + clusterSize - 1) / clusterSize) * clusterSize);
        var first = new byte[firstLen];
        ReadExact(volume, first, mftLcn * clusterSize);
        if (BitConverter.ToUInt32(first, 0) != FileSignature || !ApplyFixup(first, 0, recordSize))
            throw new InvalidOperationException("Повреждена запись $MFT");
        var (runs, mftDataSize) = ReadMftRuns(first, recordSize);
        if (runs.Count == 0 || mftDataSize <= 0)
            throw new InvalidOperationException("Не найдены данные $MFT");

        long total = mftDataSize / recordSize;
        var parser = new Parser(total, recordSize);

        // --- Чтение всей MFT подряд, кусками, разбор записей параллельно ---
        var buf = new byte[ChunkSize + recordSize];
        int carry = 0;
        long index = 0;
        foreach (var (lcn, length) in runs)
        {
            long pos = lcn * clusterSize;
            long remaining = length * clusterSize;
            while (remaining > 0 && index < total)
            {
                ct.ThrowIfCancellationRequested();
                int toRead = (int)Math.Min(ChunkSize, remaining);
                ReadExact(volume, buf.AsSpan(carry, toRead), pos);
                pos += toRead;
                remaining -= toRead;

                int avail = carry + toRead;
                int n = avail / recordSize;
                long startIndex = index;
                int count = (int)Math.Min(n, total - startIndex);
                Parallel.For(0, count, i => parser.Parse(buf, i * recordSize, startIndex + i));
                index += count;
                Interlocked.Add(ref counters.Items, count);

                carry = avail - n * recordSize;
                if (carry > 0) Buffer.BlockCopy(buf, n * recordSize, buf, 0, carry);
            }
        }

        counters.Phase = "Построение дерева";
        var root = parser.BuildTree(driveRoot);
        counters.Phase = "Подсчёт размеров";
        var (files, dirs) = FsTree.FinalizeTree(root);

        return new ScanResult
        {
            Root = root,
            Method = "MFT (быстрый)",
            Elapsed = sw.Elapsed,
            Files = files,
            Dirs = dirs,
            IsDriveRoot = true,
        };
    }

    private static void ReadExact(SafeFileHandle h, Span<byte> buffer, long offset)
    {
        int done = 0;
        while (done < buffer.Length)
        {
            int n = RandomAccess.Read(h, buffer.Slice(done), offset + done);
            if (n <= 0) throw new EndOfStreamException("Неожиданный конец тома");
            done += n;
        }
    }

    /// <summary>Проверка и восстановление "update sequence" в записи (защита от рваной записи сектора).</summary>
    private static bool ApplyFixup(byte[] b, int off, int recordSize)
    {
        int usaOfs = BitConverter.ToUInt16(b, off + 4);
        int usaCount = BitConverter.ToUInt16(b, off + 6);
        if (usaOfs == 0 || usaCount < 2 || usaOfs + usaCount * 2 > recordSize) return false;
        ushort usn = BitConverter.ToUInt16(b, off + usaOfs);
        for (int i = 1; i < usaCount; i++)
        {
            int p = off + i * 512 - 2;
            if (p + 2 > off + recordSize) break;
            if (BitConverter.ToUInt16(b, p) != usn) return false;
            b[p] = b[off + usaOfs + i * 2];
            b[p + 1] = b[off + usaOfs + i * 2 + 1];
        }
        return true;
    }

    private static (List<(long lcn, long length)> runs, long dataSize) ReadMftRuns(byte[] rec, int recordSize)
    {
        var runs = new List<(long, long)>();
        int a = BitConverter.ToUInt16(rec, 0x14);
        while (a + 16 <= recordSize)
        {
            uint type = BitConverter.ToUInt32(rec, a);
            if (type == 0xFFFFFFFF) break;
            int len = (int)BitConverter.ToUInt32(rec, a + 4);
            if (len <= 0 || a + len > recordSize) break;
            if (type == 0x80 && rec[a + 8] != 0 && rec[a + 9] == 0)
            {
                long dataSize = BitConverter.ToInt64(rec, a + 0x30);
                int p = a + BitConverter.ToUInt16(rec, a + 0x20);
                long lcn = 0;
                while (p < a + len)
                {
                    byte header = rec[p];
                    if (header == 0) break;
                    int lenSize = header & 0x0F, offSize = header >> 4;
                    if (p + 1 + lenSize + offSize > a + len) break;
                    long runLen = 0;
                    for (int i = 0; i < lenSize; i++) runLen |= (long)rec[p + 1 + i] << (8 * i);
                    long runOff = 0;
                    for (int i = 0; i < offSize; i++) runOff |= (long)rec[p + 1 + lenSize + i] << (8 * i);
                    if (offSize > 0 && offSize < 8 && (rec[p + lenSize + offSize] & 0x80) != 0)
                        runOff |= -1L << (8 * offSize); // знак
                    p += 1 + lenSize + offSize;
                    if (offSize == 0) continue; // разрежённый участок: у $MFT не встречается
                    lcn += runOff;
                    runs.Add((lcn, runLen));
                }
                return (runs, dataSize);
            }
            a += len;
        }
        return (runs, 0);
    }

    private sealed class Parser
    {
        private readonly long _total;
        private readonly int _recordSize;
        private readonly long[] _parent;
        private readonly string?[] _name;
        private readonly byte[] _nameSpace;
        private readonly long[] _size;
        private readonly byte[] _flags; // 1 = используется (базовая запись), 2 = папка
        private readonly long[] _mtime;
        private readonly long[] _atime;
        private readonly uint[] _attrs;
        private readonly object _extLock = new();

        public Parser(long total, int recordSize)
        {
            _total = total;
            _recordSize = recordSize;
            _parent = new long[total];
            _name = new string?[total];
            _nameSpace = new byte[total];
            _size = new long[total];
            _flags = new byte[total];
            _mtime = new long[total];
            _atime = new long[total];
            _attrs = new uint[total];
        }

        public void Parse(byte[] b, int off, long index)
        {
            if (BitConverter.ToUInt32(b, off) != FileSignature) return;
            if (!ApplyFixup(b, off, _recordSize)) return;
            ushort fl = BitConverter.ToUInt16(b, off + 0x16);
            if ((fl & 1) == 0) return; // запись не используется

            long baseRef = (long)BitConverter.ToUInt64(b, off + 0x20) & RefMask;
            long target = baseRef != 0 ? baseRef : index;
            if (target < 0 || target >= _total) return;

            if (baseRef == 0) _flags[index] = (byte)(1 | ((fl & 2) != 0 ? 2 : 0));

            // Записи-расширения (атрибуты не поместились в базовую) пишем в базовую под замком.
            if (baseRef != 0)
            {
                lock (_extLock) ParseAttributes(b, off, target, extension: true);
            }
            else
            {
                ParseAttributes(b, off, target, extension: false);
            }
        }

        private void ParseAttributes(byte[] b, int off, long target, bool extension)
        {
            int end = off + Math.Min(_recordSize, (int)BitConverter.ToUInt32(b, off + 0x18));
            if (end <= off) end = off + _recordSize;
            int a = off + BitConverter.ToUInt16(b, off + 0x14);
            while (a + 16 <= end)
            {
                uint type = BitConverter.ToUInt32(b, a);
                if (type == 0xFFFFFFFF) break;
                int len = (int)BitConverter.ToUInt32(b, a + 4);
                if (len <= 0 || a + len > end) break;
                bool nonResident = b[a + 8] != 0;
                int nameLen = b[a + 9];

                switch (type)
                {
                    case 0x10: // $STANDARD_INFORMATION
                        if (!nonResident && !extension)
                        {
                            int vo = a + BitConverter.ToUInt16(b, a + 0x14);
                            if (vo + 0x24 <= end)
                            {
                                _mtime[target] = BitConverter.ToInt64(b, vo + 0x08);
                                _atime[target] = BitConverter.ToInt64(b, vo + 0x18);
                                _attrs[target] = BitConverter.ToUInt32(b, vo + 0x20);
                            }
                        }
                        break;

                    case 0x30: // $FILE_NAME
                        if (!nonResident)
                        {
                            int vo = a + BitConverter.ToUInt16(b, a + 0x14);
                            if (vo + 66 > end) break;
                            int nlen = b[vo + 64];
                            byte ns = b[vo + 65];
                            if (vo + 66 + nlen * 2 > end) break;
                            // Предпочитаем длинное имя (Win32/POSIX), короткое DOS-имя (ns=2) берём только если других нет.
                            if (_name[target] == null || (_nameSpace[target] == 2 && ns != 2))
                            {
                                _name[target] = Encoding.Unicode.GetString(b, vo + 66, nlen * 2);
                                _nameSpace[target] = ns;
                                _parent[target] = (long)BitConverter.ToUInt64(b, vo) & RefMask;
                            }
                        }
                        break;

                    case 0x80: // $DATA, только основной поток (без имени)
                        if (nameLen == 0)
                        {
                            if (!nonResident)
                                _size[target] = BitConverter.ToUInt32(b, a + 0x10);
                            else if (BitConverter.ToInt64(b, a + 0x10) == 0) // первый фрагмент содержит реальный размер
                                _size[target] = BitConverter.ToInt64(b, a + 0x30);
                        }
                        break;
                }
                a += len;
            }
        }

        public FsNode BuildTree(string driveRoot)
        {
            const uint Offline = 0x1000, RecallOnDataAccess = 0x400000;
            var nodes = new FsNode?[_total];
            for (long i = 0; i < _total; i++)
            {
                if ((_flags[i] & 1) == 0 || _name[i] == null) continue;
                bool isDir = (_flags[i] & 2) != 0;
                bool cloudOnly = (_attrs[i] & (Offline | RecallOnDataAccess)) != 0;
                nodes[i] = new FsNode(_name[i]!, isDir, null)
                {
                    Size = isDir || cloudOnly ? 0 : _size[i],
                    LastWriteUtc = FromFileTime(_mtime[i]),
                    LastAccessUtc = FromFileTime(_atime[i]),
                };
            }

            const long RootRecord = 5;
            var root = (RootRecord < _total ? nodes[RootRecord] : null) ?? new FsNode(driveRoot, true, null);
            root.Name = driveRoot;
            root.IsDir = true;

            for (long i = 0; i < _total; i++)
            {
                var n = nodes[i];
                if (n == null || i == RootRecord) continue;
                long p = _parent[i];
                if (p < 0 || p >= _total) continue;
                var pn = p == RootRecord ? root : nodes[p];
                if (pn == null || !pn.IsDir || ReferenceEquals(pn, n)) continue; // осиротевшие записи пропускаем
                pn.AddChild(n);
            }
            return root;
        }

        private static DateTime FromFileTime(long ft)
        {
            if (ft <= 0 || ft > 2650467743999999999L) return DateTime.MinValue;
            return DateTime.FromFileTimeUtc(ft);
        }
    }
}
