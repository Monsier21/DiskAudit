using System.Collections.Concurrent;
using System.Security.Cryptography;
using DiskAudit.Models;
using DiskAudit.Scanning;

namespace DiskAudit.Analysis;

public sealed class DuplicateGroup
{
    public long Size { get; init; }
    public List<FsNode> Files { get; init; } = new();
    public long Wasted => Size * (Files.Count - 1);
}

/// <summary>
/// Поиск дубликатов: сначала по размеру, затем по хешу начала и конца файла, затем по полному SHA-256.
/// Файлы открываются только на чтение (FileAccess.Read).
/// </summary>
public static class DuplicateFinder
{
    private const int PartialBlock = 64 * 1024;

    public static List<DuplicateGroup> Find(IReadOnlyList<FsNode> files, long minSize, ScanCounters counters, CancellationToken ct)
    {
        counters.Phase = "Поиск дубликатов";
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";

        var bySize = files.Where(f => f.Size >= minSize)
            .GroupBy(f => f.Size)
            .Where(g => g.Count() > 1)
            .ToList();

        var results = new ConcurrentBag<DuplicateGroup>();
        Parallel.ForEach(bySize, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, g =>
        {
            var candidates = g
                .Select(f => (node: f, path: f.FullPath))
                .Where(x => !x.path.StartsWith(windows, StringComparison.OrdinalIgnoreCase)
                            && !x.path.Contains("\\System Volume Information\\", StringComparison.OrdinalIgnoreCase)
                            && !x.path.Contains("\\$", StringComparison.Ordinal))
                .ToList();
            if (candidates.Count < 2) return;

            foreach (var partialGroup in GroupByHash(candidates, partial: true, ct))
            {
                if (partialGroup.Count < 2) continue;
                foreach (var fullGroup in GroupByHash(partialGroup, partial: false, ct))
                {
                    if (fullGroup.Count < 2) continue;
                    results.Add(new DuplicateGroup { Size = g.Key, Files = fullGroup.Select(x => x.node).ToList() });
                }
            }
            Interlocked.Add(ref counters.Items, candidates.Count);
        });

        return results.OrderByDescending(d => d.Wasted).ToList();
    }

    private static IEnumerable<List<(FsNode node, string path)>> GroupByHash(
        List<(FsNode node, string path)> items, bool partial, CancellationToken ct)
    {
        var map = new Dictionary<string, List<(FsNode, string)>>();
        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            var h = Hash(item.path, partial);
            if (h == null) continue;
            if (!map.TryGetValue(h, out var list)) map[h] = list = new List<(FsNode, string)>();
            list.Add(item);
        }
        return map.Values;
    }

    private static string? Hash(string path, bool partial)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
            if (!partial) return Convert.ToHexString(SHA256.HashData(fs));

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buf = new byte[PartialBlock];
            int read = fs.ReadAtLeast(buf, buf.Length, throwOnEndOfStream: false);
            hash.AppendData(buf, 0, read);
            if (fs.Length > PartialBlock * 2)
            {
                fs.Seek(-PartialBlock, SeekOrigin.End);
                read = fs.ReadAtLeast(buf, buf.Length, throwOnEndOfStream: false);
                hash.AppendData(buf, 0, read);
            }
            return Convert.ToHexString(hash.GetHashAndReset());
        }
        catch
        {
            return null; // нет доступа или файл занят: просто пропускаем
        }
    }
}
