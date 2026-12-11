using System.Globalization;
using System.Net;
using System.Text;
using DiskAudit.Analysis;
using DiskAudit.Models;
using DiskAudit.Scanning;
using DiskAudit.UI;

namespace DiskAudit.Export;

/// <summary>Экспорт отчёта. Пишет только в файл, который пользователь сам выбрал в диалоге сохранения.</summary>
public static class ReportExporter
{
    private static string H(string s) => WebUtility.HtmlEncode(s);

    public static void WriteHtml(string file, ScanResult scan, AnalysisResult a, List<Recommendation> recs,
        List<DuplicateGroup>? dups, DriveItem? drive)
    {
        var root = scan.Root;
        var sb = new StringBuilder();
        sb.Append("""
<!DOCTYPE html>
<html lang="ru"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
""");
        sb.Append($"<title>DiskAudit — {H(root.FullPath)}</title>");
        sb.Append("""
<style>
body{font-family:"Segoe UI",system-ui,sans-serif;margin:0;background:#f6f7f9;color:#111827}
main{max-width:1100px;margin:0 auto;padding:28px 20px 60px}
h1{font-size:26px;margin:0 0 6px} h2{font-size:19px;margin:34px 0 12px}
.meta{color:#6b7280;margin:0 0 4px}
.cards{display:grid;grid-template-columns:repeat(auto-fit,minmax(200px,1fr));gap:12px;margin-top:18px}
.card{background:#fff;border:1px solid #e5e7eb;border-radius:10px;padding:14px}
.card b{display:block;font-size:22px;margin-top:4px}
.rec{background:#fff;border:1px solid #e5e7eb;border-left:6px solid var(--c);border-radius:10px;padding:12px 16px;margin-bottom:10px}
.rec h3{margin:0;font-size:16px;display:flex;gap:10px;align-items:center}
.rec h3 .sz{margin-left:auto;font-size:18px}
.badge{background:var(--c);color:#fff;font-size:11px;font-weight:700;border-radius:4px;padding:1px 6px}
.how{background:#f3f4f6;border-radius:6px;padding:8px 10px;white-space:pre-wrap;margin:6px 0}
.why{color:#4b5563;margin:6px 0}
table{width:100%;border-collapse:collapse;background:#fff;border:1px solid #e5e7eb;border-radius:10px;overflow:hidden;font-size:13px}
th,td{padding:6px 10px;text-align:left;border-bottom:1px solid #f0f1f3;vertical-align:top}
th{background:#f3f4f6} td.n{text-align:right;white-space:nowrap}
.bar{height:9px;border-radius:2px;background:#3b82f6;display:inline-block;vertical-align:middle}
.path{word-break:break-all;color:#374151}
details summary{cursor:pointer;color:#2563eb;margin-top:4px}
.dot{display:inline-block;width:10px;height:10px;border-radius:2px;margin-right:6px}
.note{background:#ecfdf5;border:1px solid #a7f3d0;color:#065f46;border-radius:8px;padding:8px 12px;margin-top:14px}
</style></head><body><main>
""");

        sb.Append($"<h1>Что занимает место: {H(root.FullPath)}</h1>");
        sb.Append($"<p class=meta>Отчёт от {DateTime.Now:dd.MM.yyyy HH:mm} · метод: {H(scan.Method)} · время скана: {H(Fmt.Duration(scan.Elapsed))}</p>");
        sb.Append("<div class=cards>");
        if (drive != null)
        {
            sb.Append(Card("Размер диска", Fmt.Size(drive.Total)));
            sb.Append(Card("Занято", Fmt.Size(drive.Total - drive.Free)));
            sb.Append(Card("Свободно", Fmt.Size(drive.Free)));
        }
        sb.Append(Card("Найдено файлов", $"{scan.Files:N0} ({Fmt.Size(root.Size)})"));
        long safe = recs.Where(r => r.Level == RecLevel.Safe).Sum(r => r.Size);
        long check = recs.Where(r => r.Level == RecLevel.Check).Sum(r => r.Size);
        sb.Append(Card("Можно освободить", Fmt.Size(safe)));
        sb.Append(Card("Стоит проверить", Fmt.Size(check)));
        sb.Append("</div>");
        sb.Append("<div class=note>Программа ничего не удаляла и не изменяла. Все действия ниже — рекомендации, которые вы выполняете вручную.</div>");

        // Рекомендации
        sb.Append("<h2>Рекомендации</h2>");
        foreach (var r in recs)
        {
            var (label, color) = r.Level switch
            {
                RecLevel.Safe => ("БЕЗОПАСНО", "#16a34a"),
                RecLevel.Check => ("ПРОВЕРЬ", "#d97706"),
                _ => ("НЕ ТРОГАЙ", "#dc2626"),
            };
            sb.Append($"<div class=rec style=\"--c:{color}\"><h3><span class=badge>{label}</span>{H(r.Title)}<span class=sz>{Fmt.Size(r.Size)}</span></h3>");
            sb.Append($"<div class=why>{H(r.Why)}</div>");
            sb.Append($"<div class=how>{H(r.HowTo)}</div>");
            var items = r.Items.OrderByDescending(i => i.Node.Size).Take(50).ToList();
            sb.Append($"<details><summary>Пути ({r.Items.Count:N0})</summary><table>");
            foreach (var i in items)
                sb.Append($"<tr><td class=path>{H(i.Node.FullPath)}{(i.Hint != null ? "<br><small>" + H(i.Hint) + "</small>" : "")}</td><td class=n>{Fmt.Size(i.Node.Size)}</td></tr>");
            if (r.Items.Count > items.Count) sb.Append($"<tr><td colspan=2>… и ещё {r.Items.Count - items.Count:N0}</td></tr>");
            sb.Append("</table></details></div>");
        }

        // Крупнейшие папки верхнего уровня
        sb.Append("<h2>Папки верхнего уровня</h2><table><tr><th>Папка</th><th>Размер</th><th>Доля</th><th>Файлов</th></tr>");
        foreach (var c in (root.Children ?? new List<FsNode>()).Take(40))
        {
            double pct = root.Size > 0 ? c.Size * 100.0 / root.Size : 0;
            sb.Append($"<tr><td class=path>{H(c.Name)}{(c.IsDir ? "\\" : "")}</td><td class=n>{Fmt.Size(c.Size)}</td>" +
                      $"<td><span class=bar style=\"width:{(pct * 2).ToString("0", CultureInfo.InvariantCulture)}px\"></span> {Fmt.Percent(pct)}</td><td class=n>{(c.IsDir ? c.FileCount.ToString("N0") : "")}</td></tr>");
        }
        sb.Append("</table>");

        // Крупнейшие папки (до 3 уровней)
        sb.Append("<h2>Крупнейшие папки (до 4 уровня вложенности)</h2><table><tr><th>Папка</th><th>Размер</th><th>Файлов</th></tr>");
        foreach (var d in Folders(root, 4).Where(d => !ReferenceEquals(d, root)).OrderByDescending(d => d.Size).Take(60))
            sb.Append($"<tr><td class=path>{H(d.FullPath)}</td><td class=n>{Fmt.Size(d.Size)}</td><td class=n>{d.FileCount:N0}</td></tr>");
        sb.Append("</table>");

        // Крупные файлы
        sb.Append("<h2>Крупнейшие файлы</h2><table><tr><th>Файл</th><th>Размер</th><th>Тип</th><th>Изменён</th></tr>");
        foreach (var f in a.TopFiles.Take(150))
            sb.Append($"<tr><td class=path>{H(f.FullPath)}</td><td class=n>{Fmt.Size(f.Size)}</td><td>{H(FileTypes.Categorize(f.Extension))}</td><td class=n>{Fmt.Date(f.LastWriteUtc)}</td></tr>");
        sb.Append("</table>");

        // Типы
        sb.Append("<h2>Типы файлов</h2><table><tr><th>Категория</th><th>Размер</th><th>Файлов</th><th>Доля</th></tr>");
        foreach (var t in a.Categories)
        {
            double pct = root.Size > 0 ? t.Size * 100.0 / root.Size : 0;
            string col = FileTypes.ColorHex(t.Category);
            sb.Append($"<tr><td><span class=dot style=\"background:{col}\"></span>{H(t.Name)}</td><td class=n>{Fmt.Size(t.Size)}</td><td class=n>{t.Count:N0}</td>" +
                      $"<td><span class=bar style=\"background:{col};width:{(pct * 3).ToString("0", CultureInfo.InvariantCulture)}px\"></span> {Fmt.Percent(pct)}</td></tr>");
        }
        sb.Append("</table>");

        if (dups is { Count: > 0 })
        {
            sb.Append($"<h2>Дубликаты (лишнее место: {Fmt.Size(dups.Sum(d => d.Wasted))})</h2><table><tr><th>Файлы</th><th>Размер</th><th>Лишнее</th></tr>");
            foreach (var g in dups.Take(100))
                sb.Append($"<tr><td class=path>{string.Join("<br>", g.Files.Select(f => H(f.FullPath)))}</td><td class=n>{Fmt.Size(g.Size)} × {g.Files.Count}</td><td class=n>{Fmt.Size(g.Wasted)}</td></tr>");
            sb.Append("</table>");
        }

        sb.Append("</main></body></html>");
        File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true));
    }

    private static string Card(string title, string value) => $"<div class=card>{H(title)}<b>{H(value)}</b></div>";

    private static IEnumerable<FsNode> Folders(FsNode root, int maxDepth)
    {
        var stack = new Stack<(FsNode n, int depth)>();
        stack.Push((root, 0));
        while (stack.Count > 0)
        {
            var (n, depth) = stack.Pop();
            if (!n.IsDir) continue;
            yield return n;
            if (depth >= maxDepth || n.Children == null) continue;
            foreach (var c in n.Children) if (c.IsDir) stack.Push((c, depth + 1));
        }
    }

    /// <summary>CSV для Excel (разделитель «;», UTF-8 с BOM): папки до 4 уровня и 2000 крупнейших файлов.</summary>
    public static void WriteCsv(string file, ScanResult scan, AnalysisResult a)
    {
        var root = scan.Root;
        var sb = new StringBuilder();
        sb.AppendLine("Тип;Путь;Размер (байт);Размер;Доля %;Файлов;Категория;Изменён");
        string Pct(long size) => root.Size > 0 ? (size * 100.0 / root.Size).ToString("0.00", CultureInfo.CurrentCulture) : "0";

        foreach (var d in Folders(root, 4).Where(d => d.Size >= 1L << 20).OrderByDescending(d => d.Size))
            sb.AppendLine(string.Join(';', "Папка", Q(d.FullPath), d.Size.ToString(CultureInfo.InvariantCulture), Q(Fmt.Size(d.Size)), Pct(d.Size), d.FileCount.ToString(CultureInfo.InvariantCulture), "", Fmt.Date(d.LastWriteUtc)));

        var top = new PriorityQueue<FsNode, long>();
        foreach (var f in a.AllFiles)
        {
            top.Enqueue(f, f.Size);
            if (top.Count > 2000) top.Dequeue();
        }
        var files = new List<FsNode>();
        while (top.Count > 0) files.Add(top.Dequeue());
        files.Reverse();
        foreach (var f in files)
            sb.AppendLine(string.Join(';', "Файл", Q(f.FullPath), f.Size.ToString(CultureInfo.InvariantCulture), Q(Fmt.Size(f.Size)), Pct(f.Size), "", Q(FileTypes.Categorize(f.Extension)), Fmt.Date(f.LastWriteUtc)));

        File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true));
    }

    private static string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
}
