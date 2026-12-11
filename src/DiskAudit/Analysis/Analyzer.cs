using DiskAudit.Models;
using DiskAudit.Scanning;

namespace DiskAudit.Analysis;

public sealed class TypeStat
{
    public string Name = "";
    public string Category = "";
    public long Size;
    public long Count;
}

public sealed class AnalysisResult
{
    public List<FsNode> AllFiles { get; } = new();
    public List<FsNode> TopFiles { get; set; } = new();
    public List<TypeStat> Categories { get; set; } = new();
    public List<TypeStat> Extensions { get; set; } = new();
    public List<FsNode> NodeModules { get; } = new();
    public List<FsNode> SteamShaderCaches { get; } = new();
    public List<Recommendation> Recommendations { get; set; } = new();
}

public static class Analyzer
{
    public const int TopFilesCount = 300;

    public static AnalysisResult Analyze(ScanResult scan)
    {
        var res = new AnalysisResult();
        var cats = new Dictionary<string, TypeStat>();
        var exts = new Dictionary<string, TypeStat>(StringComparer.OrdinalIgnoreCase);
        var heap = new PriorityQueue<FsNode, long>();

        var stack = new Stack<FsNode>();
        stack.Push(scan.Root);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            if (n.IsDir)
            {
                if (n.Children == null) continue;
                if (string.Equals(n.Name, "node_modules", StringComparison.OrdinalIgnoreCase) && !n.HasAncestorNamed("node_modules"))
                    res.NodeModules.Add(n);
                if (string.Equals(n.Name, "shadercache", StringComparison.OrdinalIgnoreCase)
                    && n.Parent != null && string.Equals(n.Parent.Name, "steamapps", StringComparison.OrdinalIgnoreCase))
                    res.SteamShaderCaches.Add(n);
                foreach (var c in n.Children) stack.Push(c);
            }
            else
            {
                res.AllFiles.Add(n);
                string ext = n.Extension;
                string cat = FileTypes.Categorize(ext);
                Accumulate(cats, cat, cat, n.Size);
                Accumulate(exts, ext.Length == 0 ? "(без расширения)" : ext, cat, n.Size);
                heap.Enqueue(n, n.Size);
                if (heap.Count > TopFilesCount) heap.Dequeue();
            }
        }

        var top = new List<FsNode>(heap.Count);
        while (heap.Count > 0) top.Add(heap.Dequeue());
        top.Reverse();
        res.TopFiles = top;
        res.Categories = cats.Values.Where(s => s.Size > 0).OrderByDescending(s => s.Size).ToList();
        res.Extensions = exts.Values.Where(s => s.Size > 0).OrderByDescending(s => s.Size).Take(100).ToList();
        res.Recommendations = RecommendationEngine.Build(scan, res);
        return res;
    }

    private static void Accumulate(Dictionary<string, TypeStat> map, string key, string category, long size)
    {
        if (!map.TryGetValue(key, out var s))
        {
            s = new TypeStat { Name = key, Category = category };
            map[key] = s;
        }
        s.Size += size;
        s.Count++;
    }
}
