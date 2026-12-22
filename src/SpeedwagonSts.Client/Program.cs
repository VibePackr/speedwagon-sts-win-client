using SpeedwagonSts.Client.Resources;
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

        UiCulture.Apply(Core.AppSettings.PeekUiLanguage());
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }

    static void Report(Exception? ex, bool fatal)
    {
        Log(ex);
        MessageBox.Show(string.Format(Strings.ErrorDetails, ex?.Message, CrashLog), fatal ? Strings.FatalError : Strings.Error,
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
