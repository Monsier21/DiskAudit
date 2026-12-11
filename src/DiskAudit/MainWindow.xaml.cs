using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DiskAudit.Analysis;
using DiskAudit.Export;
using DiskAudit.Models;
using DiskAudit.Scanning;
using DiskAudit.UI;
using Microsoft.Win32;

namespace DiskAudit;

public partial class MainWindow : Window
{
    private static readonly long[] DupSizes = { 1L << 20, 10L << 20, 100L << 20 };

    private readonly string? _autoScan;
    private readonly bool _isAdmin = SysShell.IsAdmin();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private CancellationTokenSource? _cts;
    private ScanCounters? _counters;
    private ScanResult? _scan;
    private AnalysisResult? _analysis;
    private List<DuplicateGroup>? _dups;
    private DriveItem? _scannedDrive;
    private (long size, long items)? _recycleBin;

    public MainWindow(string? autoScan)
    {
        InitializeComponent();
        _autoScan = autoScan;
        _timer.Tick += (_, _) => UpdateProgressText();
        Treemap.RootChanged += (_, _) => UpdateMapHeader();
        Treemap.HoverChanged += Treemap_HoverChanged;
        LoadDrives();
        BuildLegend();
        UpdateAdminUi();
        Loaded += async (_, _) =>
        {
            if (_autoScan != null) await StartScan(_autoScan, isDriveRoot: true);
        };
    }

    // ---------------- Диски и права ----------------

    private static DriveItem? ReadDrive(string root)
    {
        try
        {
            var d = new DriveInfo(root);
            if (!d.IsReady) return null;
            return new DriveItem { Root = d.RootDirectory.FullName, Label = d.VolumeLabel, Format = d.DriveFormat, Total = d.TotalSize, Free = d.TotalFreeSpace };
        }
        catch { return null; }
    }

    private void RefreshDriveList()
    {
        var selected = (DriveCombo.SelectedItem as DriveItem)?.Root;
        LoadDrives();
        if (selected != null && DriveCombo.ItemsSource is List<DriveItem> list)
            DriveCombo.SelectedItem = list.FirstOrDefault(i => string.Equals(i.Root, selected, StringComparison.OrdinalIgnoreCase)) ?? DriveCombo.SelectedItem;
    }

    private void LoadDrives()
    {
        var items = new List<DriveItem>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady || (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable)) continue;
                items.Add(new DriveItem
                {
                    Root = d.RootDirectory.FullName,
                    Label = d.VolumeLabel,
                    Format = d.DriveFormat,
                    Total = d.TotalSize,
                    Free = d.TotalFreeSpace,
                });
            }
            catch { /* диск недоступен — пропускаем */ }
        }
        DriveCombo.ItemsSource = items;
        string sysRoot = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? "C:\\";
        DriveCombo.SelectedItem = items.FirstOrDefault(i => string.Equals(i.Root, _autoScan ?? sysRoot, StringComparison.OrdinalIgnoreCase))
                                  ?? items.FirstOrDefault();
    }

    private void UpdateAdminUi()
    {
        ElevateButton.Visibility = _isAdmin ? Visibility.Collapsed : Visibility.Visible;
        AdminText.Text = _isAdmin
            ? "Права администратора: NTFS читается через MFT (быстро)"
            : "Обычный режим: обход папок. Для скана за секунды — «Быстрый режим»";
    }

    private void ElevateButton_Click(object sender, RoutedEventArgs e)
    {
        var drive = (DriveCombo.SelectedItem as DriveItem)?.Root ?? "C:\\";
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--scan {drive.Substring(0, 2)}")
            {
                UseShellExecute = true,
                Verb = "runas",
            });
            Application.Current.Shutdown();
        }
        catch (Win32Exception)
        {
            StatusText.Text = "Запуск от имени администратора отменён.";
        }
    }

    // ---------------- Сканирование ----------------

    private async void ScanButton_Click(object sender, RoutedEventArgs e)
    {
        if (DriveCombo.SelectedItem is DriveItem d) await StartScan(d.Root, isDriveRoot: true);
    }

    private async void FolderButton_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Выберите папку для анализа" };
        if (dlg.ShowDialog(this) == true) await StartScan(dlg.FolderName, isDriveRoot: false);
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private static bool IsNtfs(string root)
    {
        try { return string.Equals(new DriveInfo(root).DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    private async Task StartScan(string path, bool isDriveRoot)
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        var counters = _counters = new ScanCounters();
        bool useMft = isDriveRoot && _isAdmin && IsNtfs(path);

        SetBusy(true);
        SummaryText.Text = $"Сканирую {path} ({(useMft ? "быстрый режим, чтение MFT" : "обход папок")})…";
        _timer.Start();
        try
        {
            var result = await Task.Run(() =>
            {
                if (useMft)
                {
                    try { return MftScanner.Scan(path, counters, ct); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        counters.Note = "Быстрый режим не сработал (" + ex.Message + "), использован обычный обход.";
                        counters.Reset();
                    }
                }
                return DirectoryScanner.Scan(path, counters, ct);
            }, ct);
            result.Note = counters.Note;

            counters.Phase = "Анализ";
            var analysis = await Task.Run(() => Analyzer.Analyze(result), ct);

            // Свободное место читаем заново после каждого скана (раньше бралось значение с момента запуска программы).
            _scannedDrive = isDriveRoot ? ReadDrive(path) : null;
            _recycleBin = SysShell.QueryRecycleBin(isDriveRoot ? path : Path.GetPathRoot(path));
            RefreshDriveList();

            _scan = result;
            _analysis = analysis;
            _dups = null;
            ShowResults();
        }
        catch (Exception ex) when (IsCancel(ex))
        {
            StatusText.Text = "Сканирование остановлено.";
            if (_scan == null) SummaryText.Text = "Сканирование остановлено. Выберите диск и нажмите «Сканировать диск».";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Ошибка сканирования", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _timer.Stop();
            _cts.Dispose();
            _cts = null;
            SetBusy(false);
        }
    }

    private static bool IsCancel(Exception ex) =>
        ex is OperationCanceledException
        || (ex is AggregateException ae && ae.Flatten().InnerExceptions.All(x => x is OperationCanceledException));

    private void SetBusy(bool busy)
    {
        ScanButton.IsEnabled = FolderButton.IsEnabled = DriveCombo.IsEnabled = !busy;
        FindDupButton.IsEnabled = !busy && _analysis != null;
        ExportHtmlButton.IsEnabled = ExportCsvButton.IsEnabled = !busy && _scan != null;
        CancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        Progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateProgressText()
    {
        var c = _counters;
        if (c == null) return;
        StatusText.Text = $"{c.Phase}… обработано объектов: {Interlocked.Read(ref c.Items):N0}";
    }

    // ---------------- Показ результатов ----------------

    private void ShowResults()
    {
        var r = _scan!;
        var a = _analysis!;
        var root = r.Root;

        FolderTree.ItemsSource = new List<TreeItemVM> { new(root, root.Size) { IsExpanded = true } };
        TreeEmptyHint.Visibility = Visibility.Collapsed;
        Treemap.Root = root;

        TopFilesGrid.ItemsSource = a.TopFiles.Select(f => new FileRow(f)).ToList();
        long maxCat = a.Categories.Count > 0 ? a.Categories[0].Size : 0;
        CategoryGrid.ItemsSource = a.Categories.Select(s => new TypeRow(s, root.Size, maxCat)).ToList();
        ExtGrid.ItemsSource = a.Extensions.Select(s => new TypeRow(s, root.Size, a.Extensions.Count > 0 ? a.Extensions[0].Size : 0)).ToList();
        ShowRecommendations();

        string summary = $"{root.FullPath}: найдено {Fmt.Size(root.Size)} в {r.Files:N0} файлах и {r.Dirs:N0} папках · {Fmt.Duration(r.Elapsed)} · метод: {r.Method}";
        var d = _scannedDrive;
        if (d != null && d.Total > 0)
        {
            long used = d.Total - d.Free;
            summary = $"Диск {d.Root} [{d.Format}]: занято {Fmt.Size(used)} из {Fmt.Size(d.Total)}, свободно {Fmt.Size(d.Free)}\n" + summary;
            long hidden = used - root.Size;
            if (hidden > (long)(d.Total * 0.02))
                summary += $"\nНе учтено {Fmt.Size(hidden)}: системные области или папки без доступа" + (_isAdmin ? "." : " (в «Быстром режиме» будет видно всё).");
            UsageBarHost.Visibility = Visibility.Visible;
            UsageBar.Width = UsageBarHost.Width * used / d.Total;
        }
        else
        {
            UsageBarHost.Visibility = Visibility.Collapsed;
        }
        if (_recycleBin is { } rb && rb.size > 0)
            summary += $"\nВ Корзине {Fmt.Size(rb.size)} ({rb.items:N0} объектов): файлы, удалённые через Проводник, освобождают место только после очистки Корзины.";
        if (r.Errors > 0) summary += $"\nНет доступа к {r.Errors:N0} папкам" + (_isAdmin ? "." : " (запустите «Быстрый режим», чтобы увидеть всё).");
        if (!string.IsNullOrEmpty(r.Note)) summary += "\n" + r.Note;
        SummaryText.Text = summary;
        StatusText.Text = "Готово. Правая кнопка мыши на любом элементе — «Открыть в проводнике».";

        DupList.ItemsSource = null;
        DupStatus.Text = "Сравнивает содержимое файлов (SHA-256). Файлы только читаются. Папка Windows пропускается.";
    }

    private void ShowRecommendations()
    {
        if (_analysis == null) return;
        var all = new List<Recommendation>(_analysis.Recommendations);
        if (_dups != null)
        {
            var dupRec = RecommendationEngine.FromDuplicates(_dups);
            if (dupRec != null) all.Add(dupRec);
        }
        all = RecommendationEngine.Sort(all);
        RecList.ItemsSource = all.Select(x => new RecVM(x)).ToList();

        long safe = all.Where(x => x.Level == RecLevel.Safe).Sum(x => x.Size);
        long check = all.Where(x => x.Level == RecLevel.Check).Sum(x => x.Size);
        RecSummary.Text = $"Можно спокойно освободить: {Fmt.Size(safe)}  ·  Стоит проверить: {Fmt.Size(check)}";
        RecTab.Header = $"Рекомендации ({Fmt.Size(safe + check)})";
    }

    private void BuildLegend()
    {
        foreach (var cat in FileTypes.Categories)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 2) };
            sp.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = FileTypes.BrushOf(cat), Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = cat, FontSize = 11, Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush") });
            Legend.Children.Add(sp);
        }
        var dir = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 2) };
        dir.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = TreeItemVM.Frozen("#475569"), Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center });
        dir.Children.Add(new TextBlock { Text = "Папка (мелкие файлы внутри)", FontSize = 11, Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush") });
        Legend.Children.Add(dir);
    }

    // ---------------- Карта ----------------

    private void UpdateMapHeader()
    {
        var n = Treemap.Root;
        UpButton.IsEnabled = n?.Parent != null;
        MapPath.Text = n == null ? "" : $"{n.FullPath}   —   {Fmt.Size(n.Size)}" + (n.IsDir ? $", файлов: {n.FileCount:N0}" : "");
    }

    private void Treemap_HoverChanged(object? sender, FsNode? node)
    {
        if (node == null) return;
        var root = Treemap.Root;
        string pct = root != null && root.Size > 0 ? Fmt.Percent(node.Size * 100.0 / root.Size) : "";
        MapHover.Text = $"{node.FullPath}   —   {Fmt.Size(node.Size)} ({pct})" + (node.IsDir ? "" : $", изменён {Fmt.Date(node.LastWriteUtc)}");
    }

    private void UpButton_Click(object sender, RoutedEventArgs e)
    {
        if (Treemap.Root?.Parent != null) Treemap.Root = Treemap.Root.Parent;
    }

    private void RootButton_Click(object sender, RoutedEventArgs e)
    {
        if (_scan != null) Treemap.Root = _scan.Root;
    }

    private void FolderTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is TreeItemVM vm)
        {
            var target = vm.Node.IsDir ? vm.Node : vm.Node.Parent;
            if (target != null && !ReferenceEquals(target, Treemap.Root)) Treemap.Root = target;
        }
    }

    private void MapOpen_Click(object sender, RoutedEventArgs e)
    {
        if (Treemap.ContextNode != null) Open(Treemap.ContextNode);
    }

    private void MapEnter_Click(object sender, RoutedEventArgs e)
    {
        var n = Treemap.ContextNode;
        if (n == null) return;
        Treemap.Root = n.IsDir ? n : n.Parent ?? n;
    }

    private void MapCopy_Click(object sender, RoutedEventArgs e)
    {
        if (Treemap.ContextNode != null) CopyPath(Treemap.ContextNode);
    }

    // ---------------- Действия со строками (только просмотр) ----------------

    private static FsNode? NodeFrom(object sender) =>
        (sender as FrameworkElement)?.DataContext is INodeRow row ? row.Node : null;

    private void Open(FsNode node)
    {
        var msg = SysShell.OpenInExplorer(node);
        if (msg != null) StatusText.Text = msg;
    }

    private void CopyPath(FsNode node)
    {
        try
        {
            Clipboard.SetText(node.FullPath);
            StatusText.Text = "Путь скопирован: " + node.FullPath;
        }
        catch (Exception ex)
        {
            StatusText.Text = "Не удалось скопировать: " + ex.Message;
        }
    }

    private void OpenInExplorer_Click(object sender, RoutedEventArgs e)
    {
        var n = NodeFrom(sender);
        if (n != null) Open(n);
    }

    private void OpenRow_Click(object sender, RoutedEventArgs e)
    {
        var n = NodeFrom(sender);
        if (n != null) Open(n);
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        var n = NodeFrom(sender);
        if (n != null) CopyPath(n);
    }

    private void ShowOnMap_Click(object sender, RoutedEventArgs e)
    {
        var n = NodeFrom(sender);
        if (n == null) return;
        Treemap.Root = n.IsDir ? n : n.Parent ?? n;
        Tabs.SelectedIndex = 0;
    }

    private void Grid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if ((sender as DataGrid)?.SelectedItem is INodeRow row) Open(row.Node);
    }

    // ---------------- Дубликаты ----------------

    private async void FindDup_Click(object sender, RoutedEventArgs e)
    {
        if (_analysis == null || _cts != null) return;
        long min = DupSizes[Math.Clamp(DupMinSize.SelectedIndex, 0, DupSizes.Length - 1)];
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        var counters = _counters = new ScanCounters();
        var files = _analysis.AllFiles;
        SetBusy(true);
        DupStatus.Text = "Ищу дубликаты… Это читает содержимое файлов, на HDD может занять несколько минут.";
        _timer.Start();
        try
        {
            var groups = await Task.Run(() => DuplicateFinder.Find(files, min, counters, ct), ct);
            _dups = groups;
            DupList.ItemsSource = groups.Take(300).Select(g => new DupGroupVM(g)).ToList();
            long wasted = groups.Sum(g => g.Wasted);
            DupStatus.Text = groups.Count == 0
                ? "Дубликатов не найдено."
                : $"Групп: {groups.Count:N0}, лишнее место: {Fmt.Size(wasted)}" + (groups.Count > 300 ? " (показаны 300 крупнейших групп)" : "");
            ShowRecommendations();
            StatusText.Text = "Поиск дубликатов завершён.";
        }
        catch (Exception ex) when (IsCancel(ex))
        {
            DupStatus.Text = "Поиск остановлен.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _timer.Stop();
            _cts.Dispose();
            _cts = null;
            SetBusy(false);
        }
    }

    // ---------------- Экспорт ----------------

    private void ExportHtml_Click(object sender, RoutedEventArgs e)
    {
        if (_scan == null || _analysis == null) return;
        var dlg = new SaveFileDialog
        {
            Title = "Сохранить отчёт",
            Filter = "HTML-отчёт (*.html)|*.html",
            FileName = $"DiskAudit_{SafeName(_scan.Root.FullPath)}_{DateTime.Now:yyyy-MM-dd_HHmm}.html",
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var recs = new List<Recommendation>(_analysis.Recommendations);
            if (_dups != null && RecommendationEngine.FromDuplicates(_dups) is { } dr) recs.Add(dr);
            ReportExporter.WriteHtml(dlg.FileName, _scan, _analysis, RecommendationEngine.Sort(recs), _dups, _scannedDrive);
            StatusText.Text = "Отчёт сохранён: " + dlg.FileName;
            Process.Start(new ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Не удалось сохранить отчёт", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        if (_scan == null || _analysis == null) return;
        var dlg = new SaveFileDialog
        {
            Title = "Сохранить CSV",
            Filter = "CSV для Excel (*.csv)|*.csv",
            FileName = $"DiskAudit_{SafeName(_scan.Root.FullPath)}_{DateTime.Now:yyyy-MM-dd_HHmm}.csv",
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            ReportExporter.WriteCsv(dlg.FileName, _scan, _analysis);
            StatusText.Text = "CSV сохранён: " + dlg.FileName;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Не удалось сохранить CSV", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string SafeName(string path)
    {
        var chars = path.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray();
        return new string(chars).Trim('_');
    }
}
