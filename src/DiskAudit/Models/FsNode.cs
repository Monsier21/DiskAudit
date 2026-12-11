using System.Text;

namespace DiskAudit.Models;

/// <summary>Узел дерева файловой системы: папка или файл. Только данные, никаких операций с диском.</summary>
public sealed class FsNode
{
    public string Name;
    public FsNode? Parent;
    public List<FsNode>? Children;
    /// <summary>Для файла: размер. Для папки: суммарный размер всего содержимого.</summary>
    public long Size;
    /// <summary>Для папки: число файлов во всём поддереве.</summary>
    public long FileCount;
    public bool IsDir;
    public DateTime LastWriteUtc;
    public DateTime LastAccessUtc;

    public FsNode(string name, bool isDir, FsNode? parent)
    {
        Name = name;
        IsDir = isDir;
        Parent = parent;
    }

    public void AddChild(FsNode child)
    {
        child.Parent = this;
        (Children ??= new List<FsNode>()).Add(child);
    }

    public string FullPath
    {
        get
        {
            var parts = new List<string>();
            for (var n = this; n != null; n = n.Parent) parts.Add(n.Name);
            var sb = new StringBuilder(parts[^1]);
            for (int i = parts.Count - 2; i >= 0; i--)
            {
                if (sb.Length > 0 && sb[^1] != '\\') sb.Append('\\');
                sb.Append(parts[i]);
            }
            return sb.ToString();
        }
    }

    public string Extension
    {
        get
        {
            if (IsDir) return "";
            int i = Name.LastIndexOf('.');
            if (i <= 0 || i == Name.Length - 1) return "";
            return Name.Substring(i).ToLowerInvariant();
        }
    }

    public bool HasAncestorNamed(string name)
    {
        for (var p = Parent; p != null; p = p.Parent)
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public bool IsUnder(FsNode ancestor)
    {
        for (var p = Parent; p != null; p = p.Parent)
            if (ReferenceEquals(p, ancestor)) return true;
        return false;
    }
}

public static class FsTree
{
    /// <summary>Считает размеры папок снизу вверх и сортирует детей по убыванию размера.</summary>
    public static (long files, long dirs) FinalizeTree(FsNode root)
    {
        long files = 0, dirs = 0;
        var stack = new Stack<(FsNode node, bool visited)>();
        stack.Push((root, false));
        while (stack.Count > 0)
        {
            var (n, visited) = stack.Pop();
            if (!n.IsDir) continue;
            if (!visited)
            {
                dirs++;
                if (n.Children == null) { n.Size = 0; n.FileCount = 0; continue; }
                stack.Push((n, true));
                foreach (var c in n.Children)
                {
                    if (c.IsDir) stack.Push((c, false));
                    else files++;
                }
            }
            else
            {
                long size = 0, count = 0;
                foreach (var c in n.Children!)
                {
                    size += c.Size;
                    count += c.IsDir ? c.FileCount : 1;
                }
                n.Size = size;
                n.FileCount = count;
                n.Children!.Sort((a, b) => b.Size.CompareTo(a.Size));
            }
        }
        return (files, dirs);
    }

    /// <summary>
    /// Ищет узлы по полному пути. Сегмент "*" совпадает с любой папкой.
    /// Пример: C:\Users\me\AppData\Local\Google\Chrome\User Data\*\Cache
    /// </summary>
    public static List<FsNode> Find(FsNode root, string pattern)
    {
        var result = new List<FsNode>();
        string rootPath = root.FullPath.TrimEnd('\\');
        pattern = pattern.TrimEnd('\\');
        if (string.Equals(pattern, rootPath, StringComparison.OrdinalIgnoreCase)) { result.Add(root); return result; }
        if (!pattern.StartsWith(rootPath + "\\", StringComparison.OrdinalIgnoreCase)) return result;

        var segments = pattern.Substring(rootPath.Length + 1).Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var current = new List<FsNode> { root };
        foreach (var seg in segments)
        {
            var next = new List<FsNode>();
            bool any = seg == "*";
            foreach (var n in current)
            {
                if (n.Children == null) continue;
                foreach (var c in n.Children)
                {
                    if (any ? c.IsDir : string.Equals(c.Name, seg, StringComparison.OrdinalIgnoreCase))
                        next.Add(c);
                }
            }
            current = next;
            if (current.Count == 0) break;
        }
        return current;
    }
}
