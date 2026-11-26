using System.IO;
using System.Windows;
using BreakFix.Core.Backup;

namespace BreakFix.Ui;

public partial class App : Application
{
    /// <summary>Argument used when the app re-launches itself elevated to write the
    /// Autopilot config into the protected C:\Windows folder.</summary>
    public const string AutopilotCopyArg = "--autopilot-copy";

    protected override void OnStartup(StartupEventArgs e)
    {
        // Elevated helper mode: launched by ourselves via "runas" to do the privileged
        // copy, then exit immediately without ever showing a window.
        if (e.Args.Length >= 2 && e.Args[0] == AutopilotCopyArg)
        {
            Shutdown(RunAutopilotCopy(e.Args[1]));
            return;
        }

        base.OnStartup(e);
        new MainWindow().Show();
    }

    private static int RunAutopilotCopy(string source)
    {
        try
        {
            if (!File.Exists(source)) return 2;
            Directory.CreateDirectory(MigrationTasks.AutopilotFolder);
            File.Copy(source, Path.Combine(MigrationTasks.AutopilotFolder, MigrationTasks.AutopilotFileName),
                overwrite: true);
            return 0;
        }
        catch
        {
            return 1;
        }
    }
}
