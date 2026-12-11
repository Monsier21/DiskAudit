using System.Windows.Media;

namespace DiskAudit.Analysis;

public static class FileTypes
{
    public const string Other = "Прочее";
    public const string NoExtension = "Без расширения";

    private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Color> Colors = new();
    private static readonly Dictionary<string, SolidColorBrush> Brushes = new();
    public static readonly List<string> Categories = new();

    static FileTypes()
    {
        Add("Видео", "#E11D48", ".mp4 .mkv .avi .mov .wmv .flv .webm .m4v .ts .m2ts .mts .mpg .mpeg .3gp .vob");
        Add("Изображения", "#F59E0B", ".jpg .jpeg .png .gif .bmp .tif .tiff .webp .heic .heif .raw .cr2 .cr3 .nef .arw .dng .psd .svg .ico .avif");
        Add("Музыка и звук", "#8B5CF6", ".mp3 .flac .wav .aac .ogg .m4a .wma .opus .ape .aiff");
        Add("Документы", "#2563EB", ".pdf .doc .docx .xls .xlsx .ppt .pptx .odt .ods .odp .txt .rtf .epub .djvu .fb2 .csv .md .one");
        Add("Архивы", "#0D9488", ".zip .rar .7z .tar .gz .tgz .bz2 .xz .zst .cab .lz4");
        Add("Образы дисков", "#0891B2", ".iso .img .bin .cue .mdf .mds .nrg .wim .esd .swm");
        Add("Виртуальные диски", "#4F46E5", ".vhd .vhdx .avhdx .vmdk .vdi .qcow2");
        Add("Программы", "#16A34A", ".exe .msi .msix .msixbundle .appx .appxbundle .dll .sys .apk .ocx .drv .mui");
        Add("Игровые ресурсы", "#65A30D", ".pak .vpk .bsa .ba2 .upk .uasset .forge .rpf .bundle .assets .ucas .utoc .gcf .wad");
        Add("Разработка", "#64748B", ".cs .js .mjs .ts .tsx .jsx .py .java .cpp .c .h .hpp .rs .go .json .xml .yml .yaml .pdb .lib .o .obj .class .jar .node .map .whl .nupkg");
        Add("Базы данных и почта", "#B45309", ".db .sqlite .sqlite3 .mdb .accdb .ldf .ndf .edb .pst .ost .ldb");
        Add("Логи, временные, дампы", "#DC2626", ".log .tmp .temp .dmp .mdmp .hdmp .etl .evtx .bak .old .chk");
        Colors[Other] = (Color)ColorConverter.ConvertFromString("#94A3B8");
        Colors[NoExtension] = (Color)ColorConverter.ConvertFromString("#A8A29E");
        Categories.Add(Other);
        Categories.Add(NoExtension);
        foreach (var kv in Colors)
        {
            var b = new SolidColorBrush(kv.Value);
            b.Freeze();
            Brushes[kv.Key] = b;
        }
    }

    private static void Add(string category, string color, string extensions)
    {
        Categories.Add(category);
        Colors[category] = (Color)ColorConverter.ConvertFromString(color);
        foreach (var e in extensions.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            Map.TryAdd(e, category);
    }

    public static string Categorize(string extension)
    {
        if (extension.Length == 0) return NoExtension;
        return Map.TryGetValue(extension, out var c) ? c : Other;
    }

    public static Color ColorOf(string category) => Colors.TryGetValue(category, out var c) ? c : Colors[Other];
    public static SolidColorBrush BrushOf(string category) => Brushes.TryGetValue(category, out var b) ? b : Brushes[Other];
    public static string ColorHex(string category) { var c = ColorOf(category); return $"#{c.R:X2}{c.G:X2}{c.B:X2}"; }
}
