using System.Diagnostics;
using DiskAudit.Models;

namespace DiskAudit.Scanning;

/// <summary>
/// Обычный многопоточный обход папок. Работает без прав администратора и на любой ФС (exFAT, FAT32, сеть).
/// Только перечисляет файлы, ничего не открывает на запись.
/// </summary>
public static class DirectoryScanner
{
    private const int ParallelDepth = 4;
    private const int RecallOnDataAccess = 0x400000; // облачный файл OneDrive без локальной копии

    public static ScanResult Scan(string path, ScanCounters counters, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        counters.Phase = "Обход папок";
        string rootName = path.Length > 3 ? path.TrimEnd('\\') : path;
        var root = new FsNode(rootName, true, null);
        try { root.LastWriteUtc = Directory.GetLastWriteTimeUtc(path); } catch { }

        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            ReturnSpecialDirectories = false,
            AttributesToSkip = 0,
        };

        void Walk(FsNode node, string dirPath, int depth)
        {
            ct.ThrowIfCancellationRequested();
            var subdirs = new List<(FsNode node, string path)>();
            try
            {
                foreach (var e in new DirectoryInfo(dirPath).EnumerateFileSystemInfos("*", options))
                {
                    var attr = e.Attributes;
                    if ((attr & FileAttributes.Directory) != 0)
                    {
                        // Ссылки и точки соединения пропускаем, чтобы не считать одно и то же дважды.
                        if ((attr & FileAttributes.ReparsePoint) != 0) continue;
                        var d = new FsNode(e.Name, true, node) { LastWriteUtc = e.LastWriteTimeUtc };
                        node.AddChild(d);
                        subdirs.Add((d, e.FullName));
                    }
                    else if (e is FileInfo fi)
                    {
                        bool cloudOnly = ((int)attr & RecallOnDataAccess) != 0 || (attr & FileAttributes.Offline) != 0;
                        var f = new FsNode(e.Name, false, node)
                        {
                            Size = cloudOnly ? 0 : fi.Length,
                            LastWriteUtc = e.LastWriteTimeUtc,
                            LastAccessUtc = e.LastAccessTimeUtc,
                        };
                        node.AddChild(f);
                    }
                    Interlocked.Increment(ref counters.Items);
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception)
            {
                Interlocked.Increment(ref counters.Errors);
            }

            if (depth < ParallelDepth && subdirs.Count > 1)
            {
                Parallel.ForEach(subdirs, new ParallelOptions { CancellationToken = ct },
                    s => Walk(s.node, s.path, depth + 1));
            }
            else
            {
                foreach (var s in subdirs) Walk(s.node, s.path, depth + 1);
            }
        }

        Walk(root, path, 0);

        counters.Phase = "Подсчёт размеров";
        var (files, dirs) = FsTree.FinalizeTree(root);
        return new ScanResult
        {
            Root = root,
            Method = "обход папок",
            Elapsed = sw.Elapsed,
            Files = files,
            Dirs = dirs,
            Errors = Interlocked.Read(ref counters.Errors),
            IsDriveRoot = path.Length <= 3,
        };
    }
}
