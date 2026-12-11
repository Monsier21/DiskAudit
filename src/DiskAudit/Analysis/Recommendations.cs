using DiskAudit.Models;
using DiskAudit.Scanning;

namespace DiskAudit.Analysis;

public enum RecLevel { Safe = 0, Check = 1, DontTouch = 2 }

public sealed class RecItem
{
    public RecItem(FsNode node, string? hint) { Node = node; Hint = hint; }
    public FsNode Node { get; }
    public string? Hint { get; }
}

public sealed class Recommendation
{
    public Recommendation(RecLevel level, string title, string why, string howTo)
    {
        Level = level; Title = title; Why = why; HowTo = howTo;
    }

    public RecLevel Level { get; }
    public string Title { get; }
    public string Why { get; }
    public string HowTo { get; }
    public List<RecItem> Items { get; } = new();
    public long Size => Items.Sum(i => i.Node.Size);

    /// <summary>Убирает пункты, которые лежат внутри других пунктов этой же рекомендации (чтобы не считать дважды).</summary>
    public void RemoveNested()
    {
        var set = new HashSet<FsNode>(Items.Select(i => i.Node));
        Items.RemoveAll(i =>
        {
            for (var p = i.Node.Parent; p != null; p = p.Parent)
                if (set.Contains(p)) return true;
            return false;
        });
        var seen = new HashSet<FsNode>();
        Items.RemoveAll(i => !seen.Add(i.Node));
    }
}

/// <summary>
/// Правила рекомендаций. Программа только СОВЕТУЕТ: что можно удалить, почему, и как сделать это вручную.
/// </summary>
public static class RecommendationEngine
{
    private sealed class Rule
    {
        public Rule(RecLevel level, string title, string why, string howTo, params (string Path, string? Hint)[] paths)
        {
            Level = level; Title = title; Why = why; HowTo = howTo; Paths = paths;
        }
        public RecLevel Level { get; }
        public string Title { get; }
        public string Why { get; }
        public string HowTo { get; }
        public (string Path, string? Hint)[] Paths { get; }
    }

    private static readonly string[] InstallerExtensions =
        { ".exe", ".msi", ".msix", ".iso", ".img", ".zip", ".rar", ".7z", ".apk", ".dmg", ".torrent" };
    private static readonly string[] VirtualDiskExtensions = { ".vhdx", ".vhd", ".avhdx", ".vmdk", ".vdi", ".qcow2" };

    public static List<Recommendation> Build(ScanResult scan, AnalysisResult a)
    {
        string L = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string A = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string U = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string W = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string P = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        string sys = Path.GetPathRoot(W) ?? "C:\\";
        string root = scan.Root.FullPath.TrimEnd('\\');

        string[] browsers =
        {
            L + @"\Google\Chrome\User Data\*",
            L + @"\Microsoft\Edge\User Data\*",
            L + @"\Yandex\YandexBrowser\User Data\*",
            L + @"\BraveSoftware\Brave-Browser\User Data\*",
            L + @"\Vivaldi\User Data\*",
        };
        var browserPaths = new List<(string, string?)>();
        foreach (var b in browsers)
        {
            string name = b.Split('\\')[^3];
            browserPaths.Add((b + @"\Cache", name));
            browserPaths.Add((b + @"\Code Cache", name));
            browserPaths.Add((b + @"\GPUCache", name));
            browserPaths.Add((b + @"\Service Worker\CacheStorage", name + ": кэш сайтов"));
        }
        browserPaths.Add((L + @"\Mozilla\Firefox\Profiles\*\cache2", "Firefox"));
        browserPaths.Add((L + @"\Opera Software\Opera Stable\Cache", "Opera"));
        browserPaths.Add((L + @"\Opera Software\Opera GX Stable\Cache", "Opera GX"));

        var rules = new List<Rule>
        {
            // ---------- БЕЗОПАСНО ----------
            new(RecLevel.Safe, "Временные файлы пользователя",
                "Программы складывают сюда временные данные и часто забывают их убрать. Всё, что не занято прямо сейчас, можно удалить.",
                "Win+R → введите %temp% → Enter → Ctrl+A → Delete. Файлы, которые «используются», пропустите.\nИли: Параметры → Система → Память → Временные файлы.",
                (L + @"\Temp", null)),
            new(RecLevel.Safe, "Временные файлы Windows",
                "Системная папка временных файлов. Её очищает штатная «Очистка диска».",
                "Пуск → «Очистка диска» → выберите диск → «Очистить системные файлы» → отметьте «Временные файлы».\nИли: Параметры → Система → Память → Временные файлы.",
                (W + @"\Temp", null)),
            new(RecLevel.Safe, "Скачанные обновления Windows",
                "Установочные пакеты обновлений, которые уже установлены. При необходимости Windows скачает их снова.",
                "Пуск → «Очистка диска» → «Очистить системные файлы» → «Очистка обновлений Windows» и «Временные файлы Центра обновления».",
                (W + @"\SoftwareDistribution\Download", null)),
            new(RecLevel.Safe, "Кэш оптимизации доставки",
                "Копии обновлений, которые Windows раздаёт другим компьютерам. Не нужны для работы системы.",
                "Пуск → «Очистка диска» → «Очистить системные файлы» → «Файлы оптимизации доставки».",
                (W + @"\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache", null)),
            new(RecLevel.Safe, "Кэш браузеров",
                "Сохранённые копии страниц и картинок. Браузер снова наполнит кэш, сайты в первый раз откроются чуть медленнее. Пароли и вкладки не затрагиваются.",
                "В браузере нажмите Ctrl+Shift+Delete → выберите «Изображения и другие файлы, сохранённые в кэше» → период «Всё время» → Удалить.",
                browserPaths.ToArray()),
            new(RecLevel.Safe, "Кэш шейдеров видеокарты",
                "Скомпилированные шейдеры DirectX и драйвера. Пересоздаются автоматически; первые запуски игр могут быть чуть медленнее.",
                "Параметры → Система → Память → Временные файлы → «Кэш шейдеров DirectX».\nДля папок NVIDIA/AMD: закройте игры и удалите содержимое папки вручную.",
                (L + @"\D3DSCache", "DirectX"), (L + @"\NVIDIA\DXCache", "NVIDIA"), (L + @"\NVIDIA\GLCache", "NVIDIA"),
                (L + @"\AMD\DxCache", "AMD"), (L + @"\AMD\DxcCache", "AMD"), (L + @"\AMD\GLCache", "AMD"), (L + @"\AMD\VkCache", "AMD")),
            new(RecLevel.Safe, "Дампы памяти и отчёты об ошибках",
                "Снимки памяти после сбоев программ и системы. Нужны только для диагностики.",
                "Пуск → «Очистка диска» → «Очистить системные файлы» → «Файлы дампа памяти» и «Файлы отчётов об ошибках».\nПапку CrashDumps можно очистить вручную.",
                (W + @"\MEMORY.DMP", null), (W + @"\Minidump", null), (W + @"\LiveKernelReports", null),
                (L + @"\CrashDumps", null), (L + @"\Microsoft\Windows\WER", null), (P + @"\Microsoft\Windows\WER", null)),
            new(RecLevel.Safe, "Кэш эскизов проводника",
                "Миниатюры картинок и видео. Пересоздаются при открытии папок.",
                "Пуск → «Очистка диска» → отметьте «Эскизы».",
                (L + @"\Microsoft\Windows\Explorer", null)),

            // ---------- ПРОВЕРЬ ----------
            new(RecLevel.Check, "Корзина",
                "Удалённые файлы всё ещё занимают место, пока корзина не очищена.",
                "Откройте Корзину, проверьте, нет ли нужного, затем «Очистить корзину».",
                (root + @"\$Recycle.Bin", null)),
            new(RecLevel.Check, "Предыдущая версия Windows (Windows.old)",
                "Копия старой системы после крупного обновления. Нужна только для отката (обычно 10 дней после обновления).",
                "Не удаляйте через проводник. Пуск → «Очистка диска» → «Очистить системные файлы» → «Предыдущие установки Windows».",
                (sys + "Windows.old", null)),
            new(RecLevel.Check, "Остатки установки обновлений Windows",
                "Временные папки установщика крупных обновлений.",
                "Пуск → «Очистка диска» → «Очистить системные файлы» → «Временные файлы установки Windows».",
                (sys + "$WINDOWS.~BT", null), (sys + "$Windows.~WS", null), (sys + "ESD", null)),
            new(RecLevel.Check, "Файл гибернации (hiberfil.sys)",
                "Занимает место, сравнимое с объёмом ОЗУ. Нужен для гибернации и «быстрого запуска».",
                "Если гибернацией не пользуетесь: командная строка от имени администратора → powercfg /h off. Файл исчезнет сам.\nВручную не удаляйте.",
                (sys + "hiberfil.sys", null)),
            new(RecLevel.Check, "Кэши инструментов разработчика",
                "Скачанные пакеты. Восстанавливаются при следующей сборке проекта, но придётся скачать заново.",
                "Используйте команду, указанную у каждой папки (подсказка под путём).",
                (U + @"\.nuget\packages", "dotnet nuget locals all --clear"),
                (L + @"\npm-cache", "npm cache clean --force"), (A + @"\npm-cache", "npm cache clean --force"),
                (L + @"\pip\Cache", "pip cache purge"), (L + @"\Yarn\Cache", "yarn cache clean"),
                (L + @"\pnpm\store", "pnpm store prune"), (L + @"\pnpm-cache", "pnpm store prune"),
                (U + @"\.gradle\caches", "закройте IDE и удалите папку"), (U + @"\.m2\repository", "удалите папку, Maven скачает нужное"),
                (U + @"\.cargo\registry", "cargo cache --autoclean (или удалите папку)"), (L + @"\go-build", "go clean -cache"),
                (U + @"\AppData\Local\JetBrains\Transient", "закройте IDE JetBrains и удалите папку"),
                (L + @"\Docker\log", "журналы Docker Desktop")),
            new(RecLevel.Check, "Резервные копии iPhone / iPad",
                "Старые резервные копии устройств Apple бывают очень большими.",
                "Откройте iTunes или «Устройства Apple» → Настройки → Устройства → удалите ненужные копии.",
                (A + @"\Apple Computer\MobileSync\Backup", null), (U + @"\Apple\MobileSync\Backup", null)),
            new(RecLevel.Check, "Загрузки Telegram",
                "Файлы, которые вы когда-то открыли в Telegram. Обычно всё это есть в самом чате.",
                "Откройте папку, удалите ненужное. В Telegram: Настройки → Продвинутые → Управление памятью → Очистить кэш.",
                (U + @"\Downloads\Telegram Desktop", null)),

            // ---------- НЕ ТРОГАЙ (для понимания, куда ушло место) ----------
            new(RecLevel.DontTouch, "Файл подкачки (pagefile.sys, swapfile.sys)",
                "Виртуальная память Windows. Без него система и игры могут падать.",
                "Не удаляйте. Размер можно настроить: Win+R → sysdm.cpl → Дополнительно → Быстродействие → Параметры → Дополнительно → Виртуальная память.",
                (sys + "pagefile.sys", null), (sys + "swapfile.sys", null)),
            new(RecLevel.DontTouch, "Хранилище компонентов (WinSxS)",
                "Системные компоненты. Реальный размер меньше видимого: многие файлы — жёсткие ссылки на файлы Windows.",
                "Никогда не удаляйте вручную. Безопасная очистка: командная строка от администратора →\nDism.exe /Online /Cleanup-Image /StartComponentCleanup",
                (W + @"\WinSxS", null)),
            new(RecLevel.DontTouch, "Кэш установщика (Windows\\Installer)",
                "Нужен для удаления и обновления установленных программ.",
                "Не удаляйте. Чтобы уменьшить: удалите ненужные программы через Параметры → Приложения.",
                (W + @"\Installer", null)),
            new(RecLevel.DontTouch, "Точки восстановления (System Volume Information)",
                "Теневые копии и точки восстановления системы.",
                "Вручную не трогайте. Win+R → sysdm.cpl → Защита системы → Настроить → уменьшите лимит или нажмите «Удалить».",
                (root + @"\System Volume Information", null)),
        };

        var list = new List<Recommendation>();
        foreach (var rule in rules)
        {
            var rec = new Recommendation(rule.Level, rule.Title, rule.Why, rule.HowTo);
            foreach (var (path, hint) in rule.Paths)
                foreach (var n in FsTree.Find(scan.Root, path))
                    rec.Items.Add(new RecItem(n, hint));
            AddIfUseful(rec, list);
        }

        var now = DateTime.UtcNow;

        // Старые установщики и архивы в Загрузках
        var downloads = FsTree.Find(scan.Root, U + @"\Downloads").FirstOrDefault();
        if (downloads != null)
        {
            var rec = new Recommendation(RecLevel.Check, "Старые установщики и архивы в «Загрузках»",
                "Установщики программ, образы и архивы старше 30 дней. После установки они обычно не нужны.",
                "Откройте «Загрузки», отсортируйте по размеру и удалите то, что уже установлено или распаковано.");
            foreach (var f in EnumerateFiles(downloads))
            {
                if (f.LastWriteUtc != DateTime.MinValue && f.LastWriteUtc < now.AddDays(-30)
                    && InstallerExtensions.Contains(f.Extension))
                    rec.Items.Add(new RecItem(f, null));
            }
            AddIfUseful(rec, list);
        }

        // node_modules
        {
            var rec = new Recommendation(RecLevel.Check, "Папки node_modules",
                "Зависимости JavaScript-проектов. Полностью восстанавливаются командой npm install.",
                "Удалите node_modules в проектах, с которыми сейчас не работаете. Массово: npx npkill (покажет список и даст выбрать).");
            foreach (var n in a.NodeModules.Where(n => n.Size >= 50L * 1024 * 1024))
                rec.Items.Add(new RecItem(n, null));
            AddIfUseful(rec, list);
        }

        // Steam shadercache
        {
            var rec = new Recommendation(RecLevel.Check, "Кэш шейдеров Steam",
                "Предкомпилированные шейдеры игр. Steam пересоздаст их при следующем запуске игры.",
                "Закройте Steam и удалите подпапки в steamapps\\shadercache для игр, в которые не играете (имя подпапки — ID игры в Steam).");
            foreach (var n in a.SteamShaderCaches) rec.Items.Add(new RecItem(n, null));
            AddIfUseful(rec, list);
        }

        // Виртуальные диски
        {
            var rec = new Recommendation(RecLevel.Check, "Виртуальные диски (WSL, Docker, VM)",
                "Файлы виртуальных машин растут и сами не уменьшаются, даже если внутри всё удалено.",
                "Не удаляйте, если пользуетесь. Docker: docker system prune -a. WSL: wsl --shutdown, затем сжать диск (Optimize-VHD или diskpart → compact vdisk). Ненужные машины удаляйте в самой программе виртуализации.");
            foreach (var f in a.AllFiles)
                if (f.Size >= 1L << 30 && VirtualDiskExtensions.Contains(f.Extension))
                    rec.Items.Add(new RecItem(f, null));
            AddIfUseful(rec, list);
        }

        // Большие давно не изменявшиеся файлы
        {
            var rec = new Recommendation(RecLevel.Check, "Большие файлы, которые не менялись больше года",
                "Крупные файлы старше года. Возможно, они больше не нужны или их стоит перенести на внешний диск или в облако.",
                "Откройте каждый файл в проводнике и решите сами: удалить, перенести или оставить.");
            string[] excluded =
            {
                W + "\\",
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + "\\",
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) + "\\",
                P + "\\",
            };
            var stale = a.AllFiles
                .Where(f => f.Size >= 200L * 1024 * 1024 && f.LastWriteUtc != DateTime.MinValue && f.LastWriteUtc < now.AddDays(-365)
                            && !f.Name.StartsWith('$') && !f.Name.EndsWith(".sys", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f.Size)
                .Select(f => (f, path: f.FullPath))
                .Where(x => !excluded.Any(e => e.Length > 1 && x.path.StartsWith(e, StringComparison.OrdinalIgnoreCase))
                            && !x.path.Contains("\\steamapps\\", StringComparison.OrdinalIgnoreCase)
                            && !x.path.Contains("\\System Volume Information\\", StringComparison.OrdinalIgnoreCase))
                .Take(100);
            foreach (var (f, _) in stale)
                rec.Items.Add(new RecItem(f, "изменён " + f.LastWriteUtc.ToLocalTime().ToString("dd.MM.yyyy")));
            AddIfUseful(rec, list);
        }

        return Sort(list);
    }

    public static Recommendation? FromDuplicates(List<DuplicateGroup> groups)
    {
        if (groups.Count == 0) return null;
        var rec = new Recommendation(RecLevel.Check, "Дубликаты файлов",
            "Одинаковые по содержимому файлы (совпадает SHA-256). Показаны лишние копии, одна копия в каждой группе не считается.",
            "Сравните пути и оставьте одну копию. Убедитесь, что копия не нужна программе (например, лежит в папке игры или проекта).");
        foreach (var g in groups)
        {
            var keep = g.Files[0];
            string keepPath = keep.FullPath;
            foreach (var f in g.Files.Skip(1))
                rec.Items.Add(new RecItem(f, "такая же копия: " + keepPath));
        }
        return rec;
    }

    public static List<Recommendation> Sort(IEnumerable<Recommendation> recs) =>
        recs.OrderBy(r => r.Level).ThenByDescending(r => r.Size).ToList();

    private static void AddIfUseful(Recommendation rec, List<Recommendation> list)
    {
        rec.RemoveNested();
        if (rec.Items.Count > 0 && rec.Size > 0) list.Add(rec);
    }

    private static IEnumerable<FsNode> EnumerateFiles(FsNode dir)
    {
        var stack = new Stack<FsNode>();
        stack.Push(dir);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            if (!n.IsDir) { yield return n; continue; }
            if (n.Children != null) foreach (var c in n.Children) stack.Push(c);
        }
    }
}
