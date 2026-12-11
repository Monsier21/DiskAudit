using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using DiskAudit.Analysis;
using DiskAudit.Models;

namespace DiskAudit.UI;

/// <summary>
/// Карта диска (treemap): каждый прямоугольник — файл или папка, площадь пропорциональна размеру.
/// Двойной щелчок по папке — войти в неё.
/// </summary>
public sealed class TreemapControl : FrameworkElement
{
    private sealed class Tile
    {
        public Rect Rect;
        public FsNode Node = null!;
        public int Depth;
        public bool HasHeader;
    }

    private const int MaxItemsPerLevel = 2500;
    private const double HeaderHeight = 16;

    private readonly List<Tile> _tiles = new();
    private readonly Dictionary<string, Brush> _fileBrushes = new();
    private FsNode? _root;
    private Size _laidOutFor;
    private bool _dirty = true;
    private Tile? _hover;

    private static readonly Brush Background = Frozen(Color.FromRgb(0xF1, 0xF5, 0xF9));
    private static readonly Brush[] DirBrushes =
    {
        Frozen(Color.FromRgb(0x33, 0x41, 0x55)),
        Frozen(Color.FromRgb(0x47, 0x55, 0x69)),
        Frozen(Color.FromRgb(0x64, 0x74, 0x8B)),
        Frozen(Color.FromRgb(0x7C, 0x8A, 0x9E)),
    };
    private static readonly Pen BorderPen = FrozenPen(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF), 0.6);
    private static readonly Pen HoverPen = FrozenPen(Color.FromRgb(0xFA, 0xCC, 0x15), 2.5);
    private static readonly Typeface Face = new("Segoe UI");
    private static readonly Typeface FaceBold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public TreemapControl()
    {
        ClipToBounds = true;
        Cursor = Cursors.Hand;
    }

    /// <summary>Сколько уровней вложенности рисовать внутри папок.</summary>
    public int MaxDepth { get; set; } = 2;

    public FsNode? Root
    {
        get => _root;
        set
        {
            _root = value;
            _dirty = true;
            _hover = null;
            InvalidateVisual();
            RootChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Узел под курсором в момент вызова контекстного меню.</summary>
    public FsNode? ContextNode { get; private set; }

    public event EventHandler? RootChanged;
    public event EventHandler<FsNode?>? HoverChanged;
    public event EventHandler<FsNode>? NodeClicked;

    protected override Size MeasureOverride(Size availableSize) => new(0, 0);

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        _dirty = true;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = new Size(ActualWidth, ActualHeight);
        dc.DrawRectangle(Background, null, new Rect(size));
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        if (_root == null || _root.Size <= 0 || size.Width < 10 || size.Height < 10)
        {
            var empty = Text(_root == null ? "Здесь появится карта диска после сканирования" : "Пусто", 14, Brushes.Gray, Face, size.Width, dpi);
            if (empty != null) dc.DrawText(empty, new Point(Math.Max(0, (size.Width - empty.Width) / 2), size.Height / 2 - 10));
            return;
        }

        if (_dirty || _laidOutFor != size) Layout(size);

        foreach (var t in _tiles) DrawTile(dc, t, dpi);
        if (_hover != null) dc.DrawRectangle(null, HoverPen, _hover.Rect);
    }

    private void DrawTile(DrawingContext dc, Tile t, double dpi)
    {
        var r = t.Rect;
        Brush fill = t.Node.IsDir ? DirBrushes[Math.Min(t.Depth, DirBrushes.Length - 1)] : FileBrush(t.Node);
        dc.DrawRectangle(fill, BorderPen, r);

        if (t.HasHeader)
        {
            var ft = Text(t.Node.Name + "  " + Fmt.Size(t.Node.Size), 11, Brushes.White, FaceBold, r.Width - 6, dpi);
            if (ft != null) dc.DrawText(ft, new Point(r.X + 3, r.Y + 1));
            return;
        }

        if (r.Width > 46 && r.Height > 16)
        {
            var name = Text(t.Node.Name, 11, Brushes.White, Face, r.Width - 6, dpi);
            if (name != null) dc.DrawText(name, new Point(r.X + 3, r.Y + 2));
            if (r.Height > 32)
            {
                var sz = Text(Fmt.Size(t.Node.Size), 10, Brushes.White, Face, r.Width - 6, dpi);
                if (sz != null) dc.DrawText(sz, new Point(r.X + 3, r.Y + 16));
            }
        }
    }

    private Brush FileBrush(FsNode n)
    {
        string cat = FileTypes.Categorize(n.Extension);
        if (_fileBrushes.TryGetValue(cat, out var b)) return b;
        var c = FileTypes.ColorOf(cat);
        var light = Color.FromRgb((byte)Math.Min(255, c.R + 50), (byte)Math.Min(255, c.G + 50), (byte)Math.Min(255, c.B + 50));
        var g = new LinearGradientBrush(light, c, 45);
        g.Freeze();
        _fileBrushes[cat] = g;
        return g;
    }

    private static FormattedText? Text(string s, double em, Brush brush, Typeface face, double maxWidth, double dpi)
    {
        if (maxWidth < 8) return null;
        var ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, em, brush, dpi)
        {
            MaxTextWidth = maxWidth,
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis,
        };
        return ft;
    }

    // ---------------- Разметка ----------------

    private void Layout(Size size)
    {
        _tiles.Clear();
        _laidOutFor = size;
        _dirty = false;
        if (_root == null) return;
        var rect = new Rect(0, 0, size.Width, size.Height);
        if (!_root.IsDir)
        {
            _tiles.Add(new Tile { Rect = rect, Node = _root });
            return;
        }
        LayoutChildren(_root, rect, 0);
    }

    private void LayoutChildren(FsNode node, Rect rect, int depth)
    {
        if (node.Children == null) return;
        var items = new List<FsNode>();
        foreach (var c in node.Children) // дети уже отсортированы по убыванию размера
        {
            if (c.Size <= 0) break;
            items.Add(c);
            if (items.Count >= MaxItemsPerLevel) break;
        }
        if (items.Count == 0) return;

        var rects = Squarify(items, rect);
        for (int i = 0; i < items.Count; i++)
        {
            var r = rects[i];
            if (r.Width < 2 || r.Height < 2) continue;
            var tile = new Tile { Rect = r, Node = items[i], Depth = depth };
            _tiles.Add(tile);
            if (items[i].IsDir && depth < MaxDepth && r.Width > 60 && r.Height > 40)
            {
                tile.HasHeader = true;
                var inner = new Rect(r.X + 2, r.Y + HeaderHeight, r.Width - 4, r.Height - HeaderHeight - 2);
                if (inner.Width > 4 && inner.Height > 4) LayoutChildren(items[i], inner, depth + 1);
            }
        }
    }

    /// <summary>Squarified treemap (Bruls, Huizing, van Wijk). Возвращает прямоугольники в порядке элементов.</summary>
    private static List<Rect> Squarify(List<FsNode> items, Rect rect)
    {
        var result = new List<Rect>(items.Count);
        double total = 0;
        foreach (var n in items) total += n.Size;
        double scale = rect.Width * rect.Height / total;
        var r = rect;
        int i = 0;
        while (i < items.Count)
        {
            double shortSide = Math.Min(r.Width, r.Height);
            if (shortSide <= 0.5)
            {
                for (; i < items.Count; i++) result.Add(new Rect(r.X, r.Y, 0, 0));
                break;
            }
            double ss = shortSide * shortSide;
            double maxA = items[i].Size * scale;
            int j = i;
            double sum = 0, prevWorst = double.MaxValue;
            while (j < items.Count)
            {
                double a = items[j].Size * scale;
                double s = sum + a;
                double worst = Math.Max(ss * maxA / (s * s), s * s / (ss * a));
                if (j > i && worst > prevWorst) break;
                prevWorst = worst;
                sum = s;
                j++;
            }

            if (r.Width >= r.Height)
            {
                double w = Math.Min(r.Width, sum / r.Height);
                double y = r.Y;
                for (int k = i; k < j; k++)
                {
                    double h = items[k].Size * scale / w;
                    result.Add(new Rect(r.X, y, w, Math.Max(0, h)));
                    y += h;
                }
                r = new Rect(r.X + w, r.Y, Math.Max(0, r.Width - w), r.Height);
            }
            else
            {
                double h = Math.Min(r.Height, sum / r.Width);
                double x = r.X;
                for (int k = i; k < j; k++)
                {
                    double w = items[k].Size * scale / h;
                    result.Add(new Rect(x, r.Y, Math.Max(0, w), h));
                    x += w;
                }
                r = new Rect(r.X, r.Y + h, r.Width, Math.Max(0, r.Height - h));
            }
            i = j;
        }
        return result;
    }

    // ---------------- Мышь ----------------

    private Tile? HitTest(Point p)
    {
        for (int i = _tiles.Count - 1; i >= 0; i--)
            if (_tiles[i].Rect.Contains(p)) return _tiles[i];
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var t = HitTest(e.GetPosition(this));
        if (!ReferenceEquals(t, _hover))
        {
            _hover = t;
            InvalidateVisual();
            HoverChanged?.Invoke(this, t?.Node);
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover != null)
        {
            _hover = null;
            InvalidateVisual();
        }
        HoverChanged?.Invoke(this, null);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var t = HitTest(e.GetPosition(this));
        if (t == null) return;
        if (e.ClickCount == 2)
        {
            var target = t.Node.IsDir ? t.Node : t.Node.Parent;
            if (target != null && !ReferenceEquals(target, _root)) Root = target;
        }
        else
        {
            NodeClicked?.Invoke(this, t.Node);
        }
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        ContextNode = HitTest(e.GetPosition(this))?.Node;
        base.OnMouseRightButtonDown(e);
    }

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Pen FrozenPen(Color c, double thickness)
    {
        var p = new Pen(new SolidColorBrush(c), thickness);
        p.Freeze();
        return p;
    }
}
