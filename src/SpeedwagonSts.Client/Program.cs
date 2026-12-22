using SpeedwagonSts.Client.UI;

namespace SpeedwagonSts.Client;

static class Program
{
    static readonly string CrashLog = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpeedwagonSts", "error.log");

    /// <summary>Window icon for every form (the same file as the exe icon).</summary>
    public static Icon? AppIcon { get; } = LoadIcon();

    static Icon? LoadIcon()
    {
        using var s = typeof(Program).Assembly.GetManifestResourceStream("app.ico");
        return s == null ? null : new Icon(s);
    }

    [STAThread]
    static void Main()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Report(e.Exception, fatal: false);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Report(e.ExceptionObject as Exception, fatal: true);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log(e.Exception); e.SetObserved(); };

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }

    static void Report(Exception? ex, bool fatal)
    {
        Log(ex);
        MessageBox.Show($"{ex?.Message}\n\n자세한 내용: {CrashLog}", fatal ? "치명적 오류" : "오류",
            MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    static void Log(Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CrashLog)!);
            File.AppendAllText(CrashLog, $"[{DateTime.Now:O}] {ex}\n\n");
        }
        catch { }
    }
}
