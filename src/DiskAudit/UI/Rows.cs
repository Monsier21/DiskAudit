using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using DiskAudit.Analysis;
using DiskAudit.Models;

namespace DiskAudit.UI;

/// <summary>Любая строка интерфейса, за которой стоит файл или папка.</summary>
public interface INodeRow
{
    FsNode Node { get; }
}

public sealed class DriveItem
{
    public string Root { get; init; } = "";
    public string Label { get; init; } = "";
    public string Format { get; init; } = "";
    public long Total { get; init; }
    public long Free { get; init; }
    public string Display => $"{Root}  {(string.IsNullOrWhiteSpace(Label) ? "Локальный диск" : Label)}  [{Format}]  свободно {Fmt.Size(Free)} из {Fmt.Size(Total)}";
}

public sealed class TreeItemVM : INotifyPropertyChanged, INodeRow
{
    private const int MaxChildren = 300;
    private readonly string? _label;
    private bool _expanded;
    private bool _loaded;

    public TreeItemVM(FsNode node, long parentSize)
    {
        Node = node;
        Percent = parentSize > 0 ? node.Size * 100.0 / parentSize : 100;
        if (node.IsDir && node.Children is { Count: > 0 })
            Children.Add(new TreeItemVM()); // заглушка, чтобы был виден треугольник раскрытия
        else
            _loaded = true;
    }

    // Заглушка
    private TreeItemVM()
    {
        Node = new FsNode("…", false, null);
        _label = "…";
        _loaded = true;
    }

    // Строка "ещё N объектов"
    private TreeItemVM(FsNode parent, string label, long size)
    {
        Node = parent;
        _label = label;
        _restSize = size;
        Percent = parent.Size > 0 ? size * 100.0 / parent.Size : 0;
        _loaded = true;
    }

    private readonly long _restSize = -1;

    public FsNode Node { get; }
    public ObservableCollection<TreeItemVM> Children { get; } = new();
    public string Name => _label ?? Node.Name;
    public string Icon => _label != null ? "" : Node.IsDir ? "" : "";
    public Brush IconBrush => Node.IsDir && _label == null ? FolderBrush : FileBrush;
    public string SizeText => Fmt.Size(_restSize >= 0 ? _restSize : Node.Size);
    public double Percent { get; }
    public string PercentText => Fmt.Percent(Percent);
    public double BarWidth => Math.Max(1, Math.Min(100, Percent) * 0.5);
    public string ToolTipText => _label ?? $"{Node.FullPath}\n{Fmt.Size(Node.Size)}" + (Node.IsDir ? $", файлов: {Node.FileCount:N0}" : "");

    public bool IsExpanded
    {
        get => _expanded;
        set
        {
            if (_expanded == value) return;
            _expanded = value;
            if (value) Load();
            OnChanged();
        }
    }

    private void Load()
    {
        if (_loaded) return;
        _loaded = true;
        Children.Clear();
        var kids = Node.Children!;
        int shown = Math.Min(kids.Count, MaxChildren);
        for (int i = 0; i < shown; i++) Children.Add(new TreeItemVM(kids[i], Node.Size));
        if (kids.Count > shown)
        {
            long rest = 0;
            for (int i = shown; i < kids.Count; i++) rest += kids[i].Size;
            Children.Add(new TreeItemVM(Node, $"… ещё {kids.Count - shown:N0} объектов", rest));
        }
    }

    private static readonly Brush FolderBrush = Frozen("#D9A520");
    private static readonly Brush FileBrush = Frozen("#64748B");

    internal static Brush Frozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class FileRow : INodeRow
{
    public FileRow(FsNode node)
    {
        Node = node;
        Category = FileTypes.Categorize(node.Extension);
        Folder = node.Parent?.FullPath ?? "";
    }
    public FsNode Node { get; }
    public string Name => Node.Name;
    public long Size => Node.Size;
    public string SizeText => Fmt.Size(Node.Size);
    public string Category { get; }
    public DateTime ModifiedDate => Node.LastWriteUtc;
    public string Modified => Fmt.Date(Node.LastWriteUtc);
    public string Folder { get; }
}

public sealed class TypeRow
{
    public TypeRow(TypeStat s, long total, long max)
    {
        Name = s.Name;
        Size = s.Size;
        Count = s.Count;
        Percent = total > 0 ? s.Size * 100.0 / total : 0;
        BarWidth = max > 0 ? Math.Max(2, s.Size * 160.0 / max) : 2;
        Brush = FileTypes.BrushOf(s.Category);
        Category = s.Category;
    }
    public string Name { get; }
    public string Category { get; }
    public long Size { get; }
    public string SizeText => Fmt.Size(Size);
    public long Count { get; }
    public double Percent { get; }
    public string PercentText => Fmt.Percent(Percent);
    public double BarWidth { get; }
    public Brush Brush { get; }
}

public sealed class RecVM
{
    private const int MaxItems = 200;
    private static readonly Brush SafeBrush = TreeItemVM.Frozen("#16A34A");
    private static readonly Brush CheckBrush = TreeItemVM.Frozen("#D97706");
    private static readonly Brush DontBrush = TreeItemVM.Frozen("#DC2626");

    public RecVM(Recommendation r)
    {
        Rec = r;
        Items = r.Items.OrderByDescending(i => i.Node.Size).Take(MaxItems).Select(i => new RecItemRow(i)).ToList();
    }
    public Recommendation Rec { get; }
    public string Title => Rec.Title;
    public string Why => Rec.Why;
    public string HowTo => Rec.HowTo;
    public string SizeText => Fmt.Size(Rec.Size);
    public string LevelText => Rec.Level switch
    {
        RecLevel.Safe => "БЕЗОПАСНО",
        RecLevel.Check => "ПРОВЕРЬ",
        _ => "НЕ ТРОГАЙ",
    };
    public Brush LevelBrush => Rec.Level switch
    {
        RecLevel.Safe => SafeBrush,
        RecLevel.Check => CheckBrush,
        _ => DontBrush,
    };
    public string HowToHeader => Rec.Level == RecLevel.DontTouch ? "Что можно сделать:" : "Как удалить вручную:";
    public List<RecItemRow> Items { get; }
    public string ItemsHeader => Rec.Items.Count > Items.Count
        ? $"Что найдено: {Rec.Items.Count:N0} (показаны {Items.Count} крупнейших)"
        : $"Что найдено: {Rec.Items.Count:N0}";
}

public sealed class RecItemRow : INodeRow
{
    public RecItemRow(RecItem item)
    {
        Node = item.Node;
        Hint = item.Hint;
        Path = item.Node.FullPath;
    }
    public FsNode Node { get; }
    public string Path { get; }
    public string? Hint { get; }
    public Visibility HintVisibility => string.IsNullOrEmpty(Hint) ? Visibility.Collapsed : Visibility.Visible;
    public string SizeText => Fmt.Size(Node.Size);
}

public sealed class DupGroupVM
{
    public DupGroupVM(DuplicateGroup g)
    {
        Group = g;
        Files = g.Files.Select(f => new DupFileRow(f)).ToList();
    }
    public DuplicateGroup Group { get; }
    public string Header => $"Копий: {Group.Files.Count} × {Fmt.Size(Group.Size)}  ·  лишнее место: {Fmt.Size(Group.Wasted)}";
    public string FirstName => Group.Files[0].Name;
    public List<DupFileRow> Files { get; }
}

public sealed class DupFileRow : INodeRow
{
    public DupFileRow(FsNode node) { Node = node; Path = node.FullPath; }
    public FsNode Node { get; }
    public string Path { get; }
    public string Modified => Fmt.Date(Node.LastWriteUtc);
}
