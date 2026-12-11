using System.Windows;

namespace DiskAudit;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        AppDomain.CurrentDomain.UnhandledException += (_, ex) => Report(ex.ExceptionObject as Exception, fatal: true);
        TaskScheduler.UnobservedTaskException += (_, ex) => { Report(ex.Exception, fatal: false); ex.SetObserved(); };
        DispatcherUnhandledException += (_, ex) =>
        {
            Report(ex.Exception, fatal: false);
            ex.Handled = true;
        };

        // --scan C:  (передаётся при перезапуске от имени администратора)
        string? scan = null;
        for (int i = 0; i < e.Args.Length - 1; i++)
        {
            if (e.Args[i] == "--scan")
            {
                var arg = e.Args[i + 1].Trim().TrimEnd('\\');
                if (arg.Length == 2 && char.IsLetter(arg[0]) && arg[1] == ':') scan = arg + "\\";
            }
        }

        try
        {
            new MainWindow(scan).Show();
        }
        catch (Exception ex)
        {
            Report(ex, fatal: true);
            Shutdown(1);
        }
    }

    /// <summary>Пишет ошибку в %TEMP%\DiskAudit-crash.log и показывает её. Это единственный файл, который программа пишет сама.</summary>
    public static void Report(Exception? ex, bool fatal)
    {
        string log = Path.Combine(Path.GetTempPath(), "DiskAudit-crash.log");
        try { File.AppendAllText(log, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\r\n\r\n"); } catch { }
        try
        {
            MessageBox.Show((ex?.GetBaseException().Message ?? "Неизвестная ошибка") + "\n\nПодробности записаны в файл:\n" + log,
                fatal ? "DiskAudit — критическая ошибка" : "DiskAudit — ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch { }
    }
}
