using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using DiskAudit.Models;

namespace DiskAudit.UI;

public static class Fmt
{
    private static readonly string[] Units = { "Б", "КБ", "МБ", "ГБ", "ТБ", "ПБ" };

    public static string Size(long bytes)
    {
        if (bytes < 1024) return bytes + " Б";
        double v = bytes;
        int i = 0;
        while (v >= 1024 && i < Units.Length - 1) { v /= 1024; i++; }
        string fmt = v >= 100 ? "0" : v >= 10 ? "0.0" : "0.00";
        return v.ToString(fmt) + " " + Units[i];
    }

    public static string Date(DateTime utc) =>
        utc == DateTime.MinValue ? "" : utc.ToLocalTime().ToString("dd.MM.yyyy");

    public static string Percent(double p) => p.ToString(p >= 10 ? "0" : "0.0") + "%";

    public static string Duration(TimeSpan t) =>
        t.TotalSeconds < 60 ? t.TotalSeconds.ToString("0.0") + " с" : $"{(int)t.TotalMinutes} мин {t.Seconds} с";
}

public static class SysShell
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO
    {
        public uint cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBinW(string? pszRootPath, ref SHQUERYRBINFO info);

    /// <summary>Размер Корзины на диске (только запрос, ничего не очищает).</summary>
    public static (long size, long items)? QueryRecycleBin(string? root)
    {
        try
        {
            var info = new SHQUERYRBINFO { cbSize = (uint)Marshal.SizeOf<SHQUERYRBINFO>() };
            return SHQueryRecycleBinW(root, ref info) == 0 ? (info.i64Size, info.i64NumItems) : null;
        }
        catch { return null; }
    }

    public static bool IsAdmin()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    /// <summary>Запускает explorer.exe с одним аргументом (без shell и без склейки командной строки).</summary>
    private static void StartExplorer(string argument)
    {
        var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        psi.ArgumentList.Add(argument);
        Process.Start(psi);
    }

    /// <summary>Открывает проводник и выделяет файл/папку. Ничего не меняет.</summary>
    public static string? OpenInExplorer(FsNode node)
    {
        string path = node.FullPath;
        try
        {
            if (!node.IsDir && File.Exists(path))
            {
                StartExplorer("/select," + path);
                return null;
            }
            if (node.IsDir && Directory.Exists(path))
            {
                StartExplorer(path);
                return null;
            }
            // Файла уже нет: открываем ближайшую существующую папку.
            for (var p = node.Parent; p != null; p = p.Parent)
            {
                string pp = p.FullPath;
                if (Directory.Exists(pp))
                {
                    StartExplorer(pp);
                    break;
                }
            }
            return "Объект больше не существует (удалён после сканирования): " + path;
        }
        catch (Exception ex)
        {
            return "Не удалось открыть проводник: " + ex.Message;
        }
    }
}
