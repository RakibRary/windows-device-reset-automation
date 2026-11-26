using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BreakFix.Core;
using BreakFix.Core.Backup;
using BreakFix.Core.Checks;
using BreakFix.Core.Infrastructure;
using BreakFix.Core.Reporting;
using BreakFix.Core.Restore;
using BreakFix.Core.Security;
using Microsoft.Win32;

namespace BreakFix.Ui;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<ModuleItem> _modules = new();
    private readonly ObservableCollection<OutputEntry> _output = new();
    private readonly ProfilePaths _paths = ProfilePaths.ForCurrentUser();
    private readonly MigrationTasks _tasks = new();
    private readonly string _destination =
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    private ScanReport? _report;
    private string? _backupFolder;

    // Secrets-vault password for the current backup folder (memory only, never saved).
    private string? _vaultPassword;
    private string? _vaultPasswordFolder;

    // Restore mode state.
    private readonly RestoreTasks _restoreTasks = new();
    private BackupContents? _restore;
    private string? _restoreVaultPassword;

    // Segmented progress bar.
    private const int SegmentCount = 20;
    private readonly List<Border> _segments = new();
    private int _litSegments = -1;
    private static readonly Brush SegDim = Freeze("#1E1E1E");

    private const string CatHealth = "DEVICE HEALTH  —  go / no-go";
    private const string CatData = "DATA & MIGRATION";

    // Device-health check ids — the go/no-go group that drives the READY TO WIPE banner.
    private static readonly HashSet<string> HealthIds =
        new() { "disk-health", "battery", "pending-reboot", "disk-space" };

    // Must mirror ScanEngine.CreateDefault() order / ids.
    private static readonly (string Id, string Name, string Category)[] KnownModules =
    {
        ("disk-health",    "Disk Health (SMART)", CatHealth),
        ("battery",        "Battery / Power",     CatHealth),
        ("pending-reboot", "Pending Reboot",      CatHealth),
        ("disk-space",     "Disk space",          CatHealth),
        ("account-type",   "Account / Join",      CatData),
        ("bitlocker",      "BitLocker",           CatData),
        ("onedrive",       "OneDrive",            CatData),
        ("google-chrome",  "Google Chrome",       CatData),
        ("microsoft-edge", "Microsoft Edge",      CatData),
        ("firefox",        "Firefox",             CatData),
        ("outlook-pst",    "Outlook Data",        CatData),
        ("network-drives", "Network Drives",      CatData),
        ("printers",       "Printers",            CatData),
        ("installed-apps", "Installed Apps",      CatData),
    };

    public MainWindow()
    {
        InitializeComponent();

        foreach (var (id, name, category) in KnownModules)
            _modules.Add(new ModuleItem(id, name, category));

        var grouped = new CollectionViewSource { Source = _modules };
        grouped.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ModuleItem.Category)));
        ModuleList.ItemsSource = grouped.View;
        OutputList.ItemsSource = _output;
        OutputListBackup.ItemsSource = _output;
        OutputListRestore.ItemsSource = _output;
        BuildSegments();
        StartBatteryMonitor();

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            AddCard("This tool runs on Windows only.", Theme.Error);
            RunBtn.IsEnabled = false;
        }

        Loaded += (_, _) => RunBootSequence();
    }

    // ---------------- window chrome ----------------

    // Windows 11 draws a light border (and, when visible, caption) around top-level windows
    // via DWM even for WindowStyle=None. Paint them black so nothing white frames the window.
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int Black = 0x00000000;    // COLORREF 0x00BBGGRR
    private const int BorderGrey = 0x00767676; // grey outline matching FgDim panels

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        int on = 1;
        int black = Black;
        int grey = BorderGrey;
        // Ignore failures on Windows 10 builds that predate these attributes.
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
        DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref grey, sizeof(int));
        DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref black, sizeof(int));
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && WindowState == WindowState.Normal)
            DragMove();
    }

    private void Min_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void Max_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // ---------------- boot animation ----------------

    private void RunBootSequence()
    {
        string[] stages = { "scanning device", "reading users", "checking cloud", "preparing report" };
        int tick = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
        timer.Tick += (_, _) =>
        {
            tick++;
            int pct = Math.Min(100, tick * 2);
            SetProgress(pct);
            BootSub.Text = "> " + stages[Math.Min(stages.Length - 1, tick / 13)];
            if (pct >= 100)
            {
                timer.Stop();
                BootText.Text = "PC Deployment Toolkit ready.";
                BootSub.Text = "> press [ RUN SCAN ] to begin";
                SetStatus("READY");
            }
        };
        timer.Start();
    }

    // ---------------- actions ----------------

    private async void RunScan_Click(object sender, RoutedEventArgs e)
    {
        ShowScanView();
        SetBusy(true);
        _output.Clear();
        SetProgress(0);
        foreach (var m in _modules) m.SetPending();

        _report = new ScanReport
        {
            MachineName = Environment.MachineName,
            UserName = Environment.UserName,
            WindowsVersion = GetWindowsVersion()
        };

        AddCard(
            $"Device : {_report.MachineName}\n" +
            $"User   : {_report.UserName}\n" +
            $"Windows: {_report.WindowsVersion}",
            Theme.Dim);

        BootText.Text = "Scanning...";
        SetStatus("SCANNING");

        var context = new CheckContext
        {
            Paths = _paths,
            UserName = Environment.UserName,
            DestinationRoot = _destination,
            Log = _ => { } // per-line engine logging is noisy; we log per result instead
        };

        int total = KnownModules.Length;
        int done = 0;

        await Task.Run(() =>
        {
            ScanEngine.CreateDefault().Run(context, _report!,
                onResult: result =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        done++;
                        SetProgress(done * 100.0 / total);
                        UpdateModule(result);
                        AddCard(FormatLine(result), Theme.Accent(result.Status));
                    });
                },
                onCheckStarting: id =>
                {
                    Dispatcher.Invoke(() => MarkScanning(id));
                    // A short dwell so the "scanning" highlight is visible as it steps tab to tab.
                    Thread.Sleep(120);
                });
        });

        // The BitLocker recovery key is the one data warning that can mean permanent loss —
        // repeat it in red at the end so it can't scroll past unnoticed.
        if (_report.Results.FirstOrDefault(r => r.CheckId == "bitlocker") is { Status: CheckStatus.Warning } bl)
            AddCard($"[!!] BITLOCKER: {bl.Headline}\n{bl.Recommendation}", Theme.Error);

        int warnings = _report.Count(CheckStatus.Warning);
        AddCard(warnings > 0
            ? $"[!] {warnings} item(s) need attention before wiping."
            : "[OK] No blockers found.",
            warnings > 0 ? Theme.Warn : Theme.Ok);

        UpdateReadiness();
        BootText.Text = "Scan complete.";
        SetStatus(warnings > 0 ? $"DONE - {warnings} WARNING(S)" : "DONE - OK");
        SetBusy(false);
    }

    /// <summary>BACKUP now opens the in-window task screen instead of running a collection directly.</summary>
    private void Backup_Click(object sender, RoutedEventArgs e)
    {
        ShowBackupView();
        SetStatus("BACKUP / FIX TASKS");
    }

    // ---------------- backup / fix tasks ----------------

    private void TaskDecryptBitLocker_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("control", "/name Microsoft.BitLockerDriveEncryption")
            { UseShellExecute = true });
            AddCard("Opened BitLocker Drive Encryption. Turn off / decrypt the drive there, " +
                    "then re-check with [ RUN SCAN ]. Decryption can take a while to finish.", Theme.Info);
            SetStatus("OPENED BITLOCKER MANAGER");
        }
        catch (Exception ex)
        {
            AddCard("Could not open BitLocker manager: " + ex.Message, Theme.Error);
        }
    }

    private async void TaskBitLockerKey_Click(object sender, RoutedEventArgs e)
    {
        string folder = EnsureBackupFolder();
        var join = DeviceJoin.Detect();
        string? password = GetBackupVaultPassword(folder,
            join == JoinKind.Workgroup
                ? "This PC isn't joined to Entra ID or AD, so the recovery key will be saved into this " +
                  "backup's encrypted secrets vault. Choose the vault password."
                : $"The key will be pushed to {DeviceJoin.Describe(join)}. A copy can also go into this " +
                  "backup's encrypted secrets vault — choose a password, or Cancel to skip the copy.");

        if (password is null && join == JoinKind.Workgroup)
        {
            AddCard("BitLocker key backup cancelled — without a directory, the vault is the only place to keep it.",
                Theme.Warn);
            return;
        }

        SetBusy(true);
        SetStatus("BACKING UP BITLOCKER KEY");
        var result = await Task.Run(() => _tasks.BackupBitLockerKeys(folder, password));
        AddCard(result.Text, Theme.Accent(result.Status));
        SetStatus(result.Status == CheckStatus.Ok ? "BITLOCKER KEY BACKED UP" : "BITLOCKER KEY - REVIEW");
        SetBusy(false);
    }

    private void TaskOneDriveLogin_Click(object sender, RoutedEventArgs e)
    {
        string exe = Path.Combine(_paths.LocalAppData, "Microsoft", "OneDrive", "OneDrive.exe");
        try
        {
            if (File.Exists(exe))
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo("odopen://") { UseShellExecute = true });

            AddCard("Launched OneDrive. Sign the user in, then turn on Known Folder Move " +
                    "(Desktop / Documents / Pictures) so those folders are protected.", Theme.Info);
            SetStatus("LAUNCHED ONEDRIVE");
        }
        catch (Exception ex)
        {
            AddCard("Could not start OneDrive: " + ex.Message, Theme.Error);
        }
    }

    private void TaskCreateBackupFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string folder = Path.Combine(_destination, "Computer Backup");
            Directory.CreateDirectory(folder);
            AddCard($"Created backup folder:\n{folder}", Theme.Ok);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
            SetStatus("CREATED BACKUP FOLDER");
        }
        catch (Exception ex)
        {
            AddCard("Could not create backup folder: " + ex.Message, Theme.Error);
        }
    }

    private async void TaskExportBrowsers_Click(object sender, RoutedEventArgs e)
    {
        if (_report is null)
        {
            AddCard("Run a scan first so the export knows which profiles to collect.", Theme.Warn);
            return;
        }

        SetBusy(true);
        SetStatus("EXPORTING");

        var progressCard = AddCard("Collecting bookmarks & profile data...", Theme.Info);

        var backup = await Task.Run(() =>
            new BackupCollector().Collect(
                _paths, _destination, Environment.UserName,
                line => Dispatcher.Invoke(() =>
                {
                    progressCard.AppendLine(line);
                    ScrollOutputsToEnd();
                })));

        _report.Backup = backup;

        var summary = new System.Text.StringBuilder();
        summary.AppendLine($"Backup folder: {backup.FolderPath}");
        summary.Append($"Items: {backup.Items.Count}  Size: {Format.Bytes(backup.TotalBytes)}");
        foreach (var note in backup.Notes) summary.Append($"\nNOTE: {note}");
        AddCard(summary.ToString(), Theme.Ok);

        // Passwords: open the browsers' own export pages (secure, Windows Hello–gated) rather
        // than dumping plaintext ourselves.
        var pw = _tasks.OpenBrowserPasswordManagers(backup.FolderPath);
        AddCard(pw.Text, Theme.Accent(pw.Status));

        SetStatus("EXPORT COMPLETE");
        SetBusy(false);
    }

    private void TaskExportJson_Click(object sender, RoutedEventArgs e)
    {
        if (_report is null)
        {
            AddCard("Run a scan first — there is nothing to export yet.", Theme.Warn);
            return;
        }

        try
        {
            string dir = _report.Backup?.FolderPath ?? _destination;
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, $"BreakFix_Scan_{DateTime.Now:yyyy-MM-dd_HHmm}.json");

            var options = new JsonSerializerOptions
            {
                WriteIndented = true,
                Converters = { new JsonStringEnumConverter() }
            };
            File.WriteAllText(path, JsonSerializer.Serialize(_report, options));

            AddCard($"Scan exported as JSON:\n{path}", Theme.Info);
            SetStatus("JSON EXPORTED");
        }
        catch (Exception ex)
        {
            AddCard("Could not export JSON: " + ex.Message, Theme.Error);
        }
    }

    private void TaskOpenBackupFolder_Click(object sender, RoutedEventArgs e)
    {
        string folder = _report?.Backup?.FolderPath ?? _destination;
        try
        {
            if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
            SetStatus("OPENED BACKUP FOLDER");
        }
        catch (Exception ex)
        {
            AddCard("Could not open folder: " + ex.Message, Theme.Error);
        }
    }

    private async void TaskOutlookSignatures_Click(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        SetStatus("BACKING UP OUTLOOK");
        string folder = EnsureBackupFolder();
        var result = await Task.Run(() => _tasks.BackupOutlookSignatures(_paths, folder));
        AddCard(result.Text, Theme.Accent(result.Status));
        SetStatus("OUTLOOK BACKUP DONE");
        SetBusy(false);
    }

    private async void TaskStickyNotes_Click(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        SetStatus("BACKING UP STICKY NOTES");
        string folder = EnsureBackupFolder();
        var result = await Task.Run(() => _tasks.BackupStickyNotes(_paths, folder));
        AddCard(result.Text, Theme.Accent(result.Status));
        SetStatus("STICKY NOTES DONE");
        SetBusy(false);
    }

    private async void TaskWifiProfiles_Click(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        SetStatus("EXPORTING WI-FI PROFILES");
        string folder = EnsureBackupFolder();
        string? password = GetBackupVaultPassword(folder);
        if (password is null)
        {
            AddCard("Wi-Fi export cancelled — a vault password is required so Wi-Fi keys are never " +
                    "saved in plaintext.", Theme.Warn);
            SetStatus("WI-FI EXPORT CANCELLED");
            SetBusy(false);
            return;
        }
        var result = await Task.Run(() => _tasks.ExportWifiProfiles(folder, password));
        AddCard(result.Text, Theme.Accent(result.Status));
        SetStatus("WI-FI EXPORT DONE");
        SetBusy(false);
    }

    private async void TaskMappedDrives_Click(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        SetStatus("SAVING MAPPED DRIVES");
        string folder = EnsureBackupFolder();
        var result = await Task.Run(() => _tasks.SaveMappedDrives(folder));
        AddCard(result.Text, Theme.Accent(result.Status));
        SetStatus("MAPPED DRIVES DONE");
        SetBusy(false);
    }

    private void TaskOneDriveSync_Click(object sender, RoutedEventArgs e)
    {
        string exe = Path.Combine(_paths.LocalAppData, "Microsoft", "OneDrive", "OneDrive.exe");
        try
        {
            if (!File.Exists(exe))
            {
                AddCard("OneDrive.exe not found for this user. Use LOG IN TO ONEDRIVE to install / sign in first.",
                    Theme.Warn);
                return;
            }

            Process.Start(new ProcessStartInfo(exe, "/sync") { UseShellExecute = false });
            AddCard(
                "Requested an immediate OneDrive sync (OneDrive.exe /sync).\n" +
                "To turn on Known Folder Move: OneDrive icon > Settings > Sync and back up >\n" +
                "Manage backup > enable Desktop, Documents and Pictures.\n" +
                "Wait for the green check before wiping.",
                Theme.Info);
            SetStatus("ONEDRIVE SYNC REQUESTED");
        }
        catch (Exception ex)
        {
            AddCard("Could not start OneDrive sync: " + ex.Message, Theme.Error);
        }
    }

    private async void TaskZipAndCopy_Click(object sender, RoutedEventArgs e)
    {
        string folder = EnsureBackupFolder();

        SetBusy(true);
        SetStatus("ZIPPING BACKUP");
        var zipCard = AddCard($"Zipping {folder} ...", Theme.Info);

        string zipPath;
        try
        {
            zipPath = await Task.Run(() => _tasks.CreateZip(folder));
        }
        catch (Exception ex)
        {
            zipCard.AppendLine("FAILED: " + ex.Message);
            SetStatus("ZIP FAILED");
            SetBusy(false);
            return;
        }

        zipCard.AppendLine($"Created {Path.GetFileName(zipPath)} ({Format.Bytes(new FileInfo(zipPath).Length)})");
        SetBusy(false);

        // Offer to copy the archive to an external / network drive.
        var picker = new OpenFolderDialog
        {
            Title = "Copy backup ZIP to external / network drive (Cancel to skip)"
        };
        if (picker.ShowDialog(this) != true)
        {
            SetStatus("ZIP READY");
            return;
        }

        string destZip = Path.Combine(picker.FolderName, Path.GetFileName(zipPath));
        SetBusy(true);
        SetStatus("COPYING TO DRIVE");
        var copyCard = AddCard($"Copying to {destZip} ...", Theme.Info);
        try
        {
            await Task.Run(() => File.Copy(zipPath, destZip, overwrite: true));
            copyCard.AppendLine("Done.");
            SetStatus("COPY COMPLETE");
        }
        catch (Exception ex)
        {
            copyCard.AppendLine("FAILED: " + ex.Message);
            SetStatus("COPY FAILED");
        }
        SetBusy(false);
    }

    /// <summary>GENERATE REPORT opens the in-window report screen (preview + actions).</summary>
    /// <summary>Opens the Auto Backup window and runs the unattended backup steps in sequence.</summary>
    private void TaskAutoRun_Click(object sender, RoutedEventArgs e)
    {
        string folder = EnsureBackupFolder();
        // Ask for the vault password up front so the Wi-Fi step doesn't stop the run halfway.
        string? password = GetBackupVaultPassword(folder,
            "Auto backup includes Wi-Fi profiles. Choose a password for this backup's encrypted " +
            "secrets vault (Cancel to skip the Wi-Fi step).");
        var win = new AutoRunWindow(_paths, folder, _report, password) { Owner = this };
        win.ShowDialog();

        ReportBtn.IsEnabled = _report is not null;
        AddCard($"Auto backup finished. Folder:\n{folder}", Theme.Info);
        SetStatus("AUTO BACKUP DONE");
    }

    /// <summary>Opens the Autopilot drop window; logs whatever it inserted to the activity feed.</summary>
    private void TaskAutopilot_Click(object sender, RoutedEventArgs e)
    {
        var win = new AutopilotWindow { Owner = this };
        win.ShowDialog();
        if (win.Result is { } r)
        {
            AddCard(r.Text, Theme.Accent(r.Status));
            SetStatus("AUTOPILOT CONFIG");
        }
    }

    /// <summary>GENERATE REPORT opens the in-window report screen (preview + actions).</summary>
    private void GenerateReport_Click(object sender, RoutedEventArgs e)
    {
        if (_report is null) return;

        ReportPreview.Text = TextReportGenerator.Generate(_report);
        ReportStatus.Foreground = Theme.Dim;
        ReportStatus.Text = "> preview ready — choose an action";
        ShowReportView();
        SetStatus("REPORT");
    }

    private void ReportHtml_Click(object sender, RoutedEventArgs e)
    {
        if (_report is null) return;

        string path = _report.Backup is { } b
            ? Path.Combine(b.FolderPath, "Migration_Report.html")
            : Path.Combine(_destination, $"Migration_Report_{DateTime.Now:yyyy-MM-dd_HHmm}.html");

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, HtmlReportGenerator.Generate(_report));
            ReportDone($"HTML report written:\n{path}", Theme.Info);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ReportDone("ERROR writing HTML report: " + ex.Message, Theme.Error, "REPORT FAILED");
        }
    }

    private void ReportText_Click(object sender, RoutedEventArgs e)
    {
        if (_report is null) return;

        string dir = _report.Backup?.FolderPath ?? _destination;
        string path = Path.Combine(dir, _report.Backup is null
            ? $"Migration_Report_{DateTime.Now:yyyy-MM-dd_HHmm}.txt"
            : "Migration_Report.txt");

        try
        {
            Directory.CreateDirectory(dir);
            // BOM so Notepad renders the box-drawing frame correctly.
            File.WriteAllText(path, ReportPreview.Text, new UTF8Encoding(true));
            ReportDone($"Text report written:\n{path}", Theme.Ok);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ReportDone("ERROR writing text report: " + ex.Message, Theme.Error, "REPORT FAILED");
        }
    }

    private void ReportCopy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(ReportPreview.Text);
            ReportDone("Report summary copied to the clipboard.", Theme.Ok, "COPIED TO CLIPBOARD");
        }
        catch (Exception ex)
        {
            ReportDone("Could not copy to clipboard: " + ex.Message, Theme.Error);
        }
    }

    private void ReportOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        string folder = _report?.Backup?.FolderPath ?? _destination;
        try
        {
            if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
            SetStatus("OPENED REPORT FOLDER");
        }
        catch (Exception ex)
        {
            ReportDone("Could not open folder: " + ex.Message, Theme.Error);
        }
    }

    private void ShowReportView() => ShowView(ReportView);

    /// <summary>Reports the outcome of a report action inline (in the actions panel) and to
    /// the shared activity log, and updates the status bar.</summary>
    private void ReportDone(string message, Brush accent, string? status = null)
    {
        ReportStatus.Foreground = accent;
        ReportStatus.Text = "> " + message.Replace("\n", "  ");
        AddCard(message, accent);
        SetStatus(status ?? "REPORT GENERATED");
    }

    // ---------------- restore (new PC) ----------------

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        ShowView(RestoreView);
        SetStatus(_restore is null ? "RESTORE - LOAD A BACKUP" : "RESTORE");
    }

    private void RestoreLoadFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Select the backup folder (e.g. jane_Migration_2026-11-26_1400)",
            InitialDirectory = _destination
        };
        if (dlg.ShowDialog(this) == true)
            LoadBackup(dlg.FolderName);
    }

    private async void RestoreLoadZip_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select the backup .zip",
            Filter = "Backup archive (*.zip)|*.zip",
            InitialDirectory = _destination
        };
        if (dlg.ShowDialog(this) == true)
            await LoadBackupZip(dlg.FileName);
    }

    private void Restore_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Restore_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } paths) return;
        string path = paths[0];
        if (Directory.Exists(path))
            LoadBackup(path);
        else if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            await LoadBackupZip(path);
        else
            AddCard("Drop a backup folder or its .zip archive.", Theme.Warn);
    }

    private async Task LoadBackupZip(string zipPath)
    {
        SetBusy(true);
        SetStatus("EXTRACTING BACKUP");
        var card = AddCard($"Extracting {Path.GetFileName(zipPath)} ...", Theme.Info);
        try
        {
            string folder = await Task.Run(() => BackupContents.ExtractZip(zipPath));
            card.AppendLine($"Extracted to {folder}");
            LoadBackup(folder);
        }
        catch (Exception ex)
        {
            card.AppendLine("FAILED: " + ex.Message);
            SetStatus("EXTRACT FAILED");
        }
        SetBusy(false);
    }

    private void LoadBackup(string folder)
    {
        try
        {
            _restore = BackupContents.Inspect(folder);
            _restoreVaultPassword = null;
            RestoreSource.Text = "> " + _restore.Folder;
            RestoreSource.ToolTip = _restore.Folder;
            AddCard(_restore.Summary(), Theme.Info);
            SetStatus("BACKUP LOADED");
        }
        catch (Exception ex)
        {
            AddCard("Could not load backup: " + ex.Message, Theme.Error);
        }
    }

    private BackupContents? RequireBackup()
    {
        if (_restore is null)
            AddCard("Load a backup first: [ LOAD BACKUP FOLDER ] or [ LOAD BACKUP .ZIP ] (or drop one here).",
                Theme.Warn);
        return _restore;
    }

    /// <summary>Runs one restore task off the UI thread and logs its result card.</summary>
    private async Task RunRestore(string status, Func<BackupContents, MigrationTaskResult> work)
    {
        var backup = RequireBackup();
        if (backup is null) return;

        SetBusy(true);
        SetStatus(status);
        var result = await Task.Run(() => work(backup));
        AddCard(result.Text, Theme.Accent(result.Status));
        SetStatus(result.Status is CheckStatus.Ok ? "RESTORE STEP DONE" : "RESTORE STEP - REVIEW");
        SetBusy(false);
    }

    private string? GetRestoreVaultPassword(BackupContents backup)
    {
        if (_restoreVaultPassword is not null) return _restoreVaultPassword;
        string vault = backup.VaultPath!;
        _restoreVaultPassword = PasswordWindow.AskExisting(this, "Unlock secrets vault",
            "Enter the password chosen when this backup was made on the old PC.",
            pw => SecretVault.CheckPassword(vault, pw) ? null : "Wrong password for this vault.");
        return _restoreVaultPassword;
    }

    private async void RestoreWifi_Click(object sender, RoutedEventArgs e)
    {
        var backup = RequireBackup();
        if (backup is null) return;

        string? password = null;
        if (backup.HasVault)
        {
            password = GetRestoreVaultPassword(backup);
            if (password is null)
            {
                AddCard("Wi-Fi import cancelled — the vault password is needed.", Theme.Warn);
                return;
            }
        }
        await RunRestore("IMPORTING WI-FI", b => _restoreTasks.ImportWifi(b, password));
    }

    private async void RestoreDrives_Click(object sender, RoutedEventArgs e) =>
        await RunRestore("RECONNECTING DRIVES", b => _restoreTasks.ReconnectDrives(b));

    private async void RestoreOutlook_Click(object sender, RoutedEventArgs e) =>
        await RunRestore("RESTORING OUTLOOK", b => _restoreTasks.RestoreOutlook(b, _paths));

    private async void RestoreSticky_Click(object sender, RoutedEventArgs e) =>
        await RunRestore("RESTORING STICKY NOTES", b => _restoreTasks.RestoreStickyNotes(b, _paths));

    private void RestoreBookmarks_Click(object sender, RoutedEventArgs e)
    {
        var backup = RequireBackup();
        if (backup is null) return;

        if (backup.Bookmarks.Count == 0 && backup.FirefoxPlaces.Count == 0)
        {
            AddCard("Bookmarks\n  This backup has no browser bookmarks.", Theme.Dim);
            return;
        }

        var sb = new StringBuilder("Bookmarks\n");
        foreach (var b in backup.Bookmarks)
            sb.AppendLine($"  {b.Browser} / {b.Profile}: {b.Path}");
        sb.AppendLine("  Import the bookmarks.html file:");
        sb.AppendLine("    Chrome : Bookmarks > Import bookmarks and settings > Bookmarks HTML File");
        sb.AppendLine("    Edge   : Settings > Profiles > Import browser data > Favorites or bookmarks HTML file");
        sb.AppendLine("    Firefox: Bookmarks > Manage bookmarks > Import and Backup > Import Bookmarks from HTML");
        if (backup.FirefoxPlaces.Count > 0)
            sb.AppendLine("  Firefox history: close Firefox, then copy places.sqlite over the new profile's copy.");
        sb.Append("  (If the user signs into browser sync, bookmarks come back on their own.)");
        AddCard(sb.ToString(), Theme.Info);

        string first = backup.Bookmarks.Count > 0 ? backup.Bookmarks[0].Path : backup.FirefoxPlaces[0];
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{first}\"") { UseShellExecute = true });
        }
        catch { /* best effort */ }
        SetStatus("BOOKMARKS - IMPORT IN BROWSER");
    }

    private void RestoreChecklist_Click(object sender, RoutedEventArgs e)
    {
        var backup = RequireBackup();
        if (backup is null) return;

        if (backup.AppListCsv is null)
        {
            AddCard("Reinstall checklist\n  No InstalledApps_*.csv in or next to this backup. On the old PC, " +
                    "[ RUN SCAN ] saves the list — then redo the backup so it's included.", Theme.Warn);
            return;
        }

        List<AppChecklistItem> items;
        try
        {
            items = AppChecklist.Build(backup.AppListCsv);
        }
        catch (Exception ex)
        {
            AddCard("Could not read the app list: " + ex.Message, Theme.Error);
            return;
        }

        var win = new AppChecklistWindow(items, backup.Folder) { Owner = this };
        win.ShowDialog();

        var apps = items.Where(i => !i.IsRuntime).ToList();
        int missing = apps.Count(i => !i.InstalledHere && !i.Done);
        AddCard($"Reinstall checklist\n  {apps.Count} apps from the old PC · {missing} still to install" +
                (win.SavedPath is null ? "" : $"\n  Saved: {win.SavedPath}"),
            missing == 0 ? Theme.Ok : Theme.Warn);
        SetStatus(missing == 0 ? "ALL APPS REINSTALLED" : $"{missing} APP(S) TO INSTALL");
    }

    private async void RestoreCleanup_Click(object sender, RoutedEventArgs e)
    {
        var backup = RequireBackup();
        if (backup is null) return;

        if (!backup.HasWifi && !File.Exists(SecretVault.PathIn(backup.Folder)))
        {
            AddCard("Clean up secrets\n  No secrets left in this backup folder.", Theme.Dim);
            return;
        }

        var answer = MessageBox.Show(this,
            "Delete the secrets vault (Wi-Fi passwords + BitLocker key copy) from this backup folder?\n\n" +
            "Only do this once Wi-Fi is restored and the recovery key is safe in Entra ID / AD / " +
            "the user's Microsoft account.",
            "Clean up secrets", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        await RunRestore("CLEANING UP SECRETS", b => _restoreTasks.CleanUpSecrets(b));
        LoadBackup(backup.Folder); // refresh what's left
        _restoreVaultPassword = null;
    }

    private void RestoreOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var backup = RequireBackup();
        if (backup is null) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{backup.Folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AddCard("Could not open folder: " + ex.Message, Theme.Error);
        }
    }

    // ---------------- helpers ----------------

    private void SetBusy(bool busy)
    {
        RunBtn.IsEnabled = !busy;
        BackupBtn.IsEnabled = !busy;
        RestoreBtn.IsEnabled = !busy;
        ReportBtn.IsEnabled = !busy && _report is not null;
        Cursor = busy ? Cursors.Wait : Cursors.Arrow;
    }

    /// <summary>Show exactly one of the three content views (scan / backup / report), fading it in.</summary>
    private void ShowView(UIElement view)
    {
        ScanView.Visibility = ReferenceEquals(view, ScanView) ? Visibility.Visible : Visibility.Collapsed;
        BackupView.Visibility = ReferenceEquals(view, BackupView) ? Visibility.Visible : Visibility.Collapsed;
        ReportView.Visibility = ReferenceEquals(view, ReportView) ? Visibility.Visible : Visibility.Collapsed;
        RestoreView.Visibility = ReferenceEquals(view, RestoreView) ? Visibility.Visible : Visibility.Collapsed;

        view.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(200)));
    }

    private void ShowScanView() => ShowView(ScanView);

    /// <summary>The single folder every backup task drops into. Prefers the folder a browser
    /// export already created; otherwise a dated folder on the Desktop, reused for the session.</summary>
    private string EnsureBackupFolder()
    {
        string user = string.Concat(Environment.UserName.Split(Path.GetInvalidFileNameChars()));
        string folder = _report?.Backup?.FolderPath
            ?? _backupFolder
            ?? Path.Combine(_destination, $"{user}_Migration_{DateTime.Now:yyyy-MM-dd_HHmm}");
        Directory.CreateDirectory(folder);
        _backupFolder = folder;
        MigrationTasks.IncludeAppList(folder); // so the restore checklist travels with the backup
        return folder;
    }

    private void ShowBackupView() => ShowView(BackupView);

    /// <summary>
    /// The secrets-vault password for a backup folder: asks to create one the first time, or to
    /// unlock the existing vault, then remembers it (in memory) for the rest of the session.
    /// Returns null if the user cancels.
    /// </summary>
    private string? GetBackupVaultPassword(string folder, string? why = null)
    {
        if (_vaultPassword is not null && _vaultPasswordFolder == folder) return _vaultPassword;

        string vault = SecretVault.PathIn(folder);
        string? password = File.Exists(vault)
            ? PasswordWindow.AskExisting(this, "Unlock secrets vault",
                (why is null ? "" : why + "\n\n") +
                "This backup already has a secrets vault. Enter its password to add to it.",
                pw => SecretVault.CheckPassword(vault, pw) ? null : "Wrong password for this vault.")
            : PasswordWindow.AskNew(this, "Protect Wi-Fi & BitLocker secrets",
                why ?? "Wi-Fi passwords will be stored in an encrypted vault inside the backup instead of as " +
                       "plaintext. Choose a password — you'll need it on the new PC to restore Wi-Fi networks.");

        if (password is not null)
        {
            _vaultPassword = password;
            _vaultPasswordFolder = folder;
        }
        return password;
    }

    private void UpdateModule(CheckResult result)
    {
        foreach (var m in _modules)
            if (m.Id == result.CheckId)
            {
                m.Apply(result);
                return;
            }
    }

    /// <summary>Sets the READY TO WIPE banner from the go/no-go device-health group,
    /// and the DATA badge from the data &amp; migration warnings.</summary>
    private void UpdateReadiness()
    {
        if (_report is null) return;

        int healthIssues = _report.Results
            .Where(r => HealthIds.Contains(r.CheckId))
            .Count(r => r.Status is CheckStatus.Warning or CheckStatus.Error);

        int dataWarnings = _report.Results
            .Where(r => !HealthIds.Contains(r.CheckId))
            .Count(r => r.Status is CheckStatus.Warning or CheckStatus.Error);

        if (healthIssues == 0)
        {
            ReadyShield.Fill = Theme.Ok;
            ReadyTitle.Foreground = Theme.Ok;
            ReadyBar.BorderBrush = Theme.Ok;
            ReadyTitle.Text = "READY TO WIPE";
            ReadySub.Text = "device health checks passed";
        }
        else
        {
            ReadyShield.Fill = Theme.Error;
            ReadyTitle.Foreground = Theme.Error;
            ReadyBar.BorderBrush = Theme.Error;
            ReadyTitle.Text = "NOT READY TO WIPE";
            ReadySub.Text = $"{healthIssues} device health issue(s) — review before wiping";
        }

        if (dataWarnings == 0)
        {
            DataBadgeText.Text = "DATA: OK";
            DataBadgeText.Foreground = Theme.Ok;
            DataBadge.BorderBrush = Theme.Ok;
        }
        else
        {
            DataBadgeText.Text = $"DATA: {dataWarnings} WARNING{(dataWarnings == 1 ? "" : "S")}";
            DataBadgeText.Foreground = Theme.Warn;
            DataBadge.BorderBrush = Theme.Warn;
        }
    }

    /// <summary>Highlight the module currently being scanned and scroll it into view.</summary>
    private void MarkScanning(string checkId)
    {
        foreach (var m in _modules)
            if (m.Id == checkId)
            {
                m.SetScanning();
                if (ModuleList.ItemContainerGenerator.ContainerFromItem(m) is FrameworkElement fe)
                    fe.BringIntoView();
                return;
            }
    }

    // ---------------- segmented progress bar ----------------

    private void BuildSegments()
    {
        for (int i = 0; i < SegmentCount; i++)
        {
            var seg = new Border { Background = SegDim, Margin = new Thickness(0, 0, 2, 0) };
            _segments.Add(seg);
            SegmentHost.Children.Add(seg);
        }
    }

    /// <summary>Light the first N segments to represent <paramref name="pct"/> (0–100).</summary>
    private void SetProgress(double pct)
    {
        pct = Math.Clamp(pct, 0, 100);
        PercentText.Text = $"{pct:0}%";

        int lit = (int)Math.Round(pct / 100.0 * SegmentCount);
        if (lit == _litSegments) return;

        for (int i = 0; i < _segments.Count; i++)
            _segments[i].Background = i < lit ? Theme.Ok : SegDim;

        // Fade in only the segments that just turned on.
        for (int i = Math.Max(0, _litSegments); i < lit; i++)
            _segments[i].BeginAnimation(OpacityProperty,
                new DoubleAnimation(0.2, 1.0, TimeSpan.FromMilliseconds(200)));

        _litSegments = lit;
    }

    private static Brush Freeze(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    // ---------------- battery indicator ----------------

    private const double BatteryInnerWidth = 24.0; // fill width at 100% (see the battery Border in XAML)
    private DispatcherTimer? _batteryTimer;

    private void StartBatteryMonitor()
    {
        UpdateBattery();
        UpdateUpdatesIndicator();
        _batteryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _batteryTimer.Tick += (_, _) =>
        {
            UpdateBattery();
            UpdateUpdatesIndicator();
        };
        _batteryTimer.Start();

        // React immediately when the charger is plugged in / pulled out.
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        Closed += (_, _) =>
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            _batteryTimer.Stop();
        };
    }

    private static readonly Brush UpdatePending = Freeze("#F2A63C"); // amber

    /// <summary>The sync arrows stay blue; the corner badge shows a green check when no Windows
    /// update/reboot is pending, or an amber "!" when one is — read live from the servicing /
    /// Windows Update registry keys.</summary>
    private void UpdateUpdatesIndicator()
    {
        bool pending = IsUpdatePending();

        BadgeCircle.Fill = pending ? UpdatePending : Theme.Ok;
        BadgeSymbol.Data = pending ? RetroIcons.Exclaim : RetroIcons.Check;

        UpdateGroup.ToolTip = pending
            ? "A Windows update or reboot is pending"
            : "Windows is up to date — no pending updates";
    }

    private static bool IsUpdatePending()
    {
        if (SubKeyExists(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired"))
            return true;
        if (SubKeyExists(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending"))
            return true;

        using var sm = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager");
        return sm?.GetValue("PendingFileRenameOperations") is string[] { Length: > 0 };
    }

    private static bool SubKeyExists(string path)
    {
        using var key = Registry.LocalMachine.OpenSubKey(path);
        return key is not null;
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e) =>
        Dispatcher.Invoke(UpdateBattery);

    private void UpdateBattery()
    {
        if (!GetSystemPowerStatus(out var status))
            return;

        bool noBattery = (status.BatteryFlag & 128) != 0; // desktop / no battery present
        bool onBattery = status.ACLineStatus == 0;         // 0 = unplugged, 1 = on AC
        int percent = status.BatteryLifePercent <= 100 ? status.BatteryLifePercent : 100;
        int shown = noBattery ? 100 : percent;

        BatteryFill.Width = BatteryInnerWidth * shown / 100.0;
        BatteryFill.Fill = (onBattery && !noBattery && shown <= 20) ? Theme.Error : Theme.Ok;
        BatteryText.Text = noBattery ? "AC" : $"{shown}%";

        // Hazard triangle whenever the machine is running on battery (not plugged in).
        HazardIcon.Visibility = onBattery && !noBattery ? Visibility.Visible : Visibility.Collapsed;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    /// <summary>Clicking a module row prints its detail block to the output, console-style.</summary>
    private void Module_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ModuleItem m) return;
        var accent = m.Result is null ? Theme.Dim : Theme.Accent(m.Result.Status);
        AddCard(m.DetailText(), accent);
    }

    private static string FormatLine(CheckResult r)
    {
        string tag = r.Status switch
        {
            CheckStatus.Ok => "OK  ",
            CheckStatus.Warning => "WARN",
            CheckStatus.Info => "INFO",
            CheckStatus.NotApplicable => "n/a ",
            CheckStatus.Error => "ERR ",
            _ => "    "
        };
        return $"[{tag}] {r.Title}: {r.Headline}";
    }

    /// <summary>Adds a block to the OUTPUT / ACTIVITY panels and returns it (so callers can stream into it).</summary>
    private OutputEntry AddCard(string text, Brush accent)
    {
        var entry = new OutputEntry(text, accent);
        _output.Add(entry);
        Dispatcher.BeginInvoke(new Action(ScrollOutputsToEnd), DispatcherPriority.Loaded);
        return entry;
    }

    /// <summary>Both the scan-view OUTPUT and the backup-view ACTIVITY share the same cards.</summary>
    private void ScrollOutputsToEnd()
    {
        OutputScroll.ScrollToEnd();
        OutputScrollBackup.ScrollToEnd();
        OutputScrollRestore.ScrollToEnd();
    }

    private void SetStatus(string state) =>
        StatusText.Text = $"{DateTime.Now:HH:mm} > status: {state}";

    private static string GetWindowsVersion()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            if (key is null) return RuntimeInformation.OSDescription;

            string product = key.GetValue("ProductName") as string ?? "Windows";
            string display = key.GetValue("DisplayVersion") as string ?? "";
            string build = key.GetValue("CurrentBuild") as string ?? "";

            if (int.TryParse(build, out int b) && b >= 22000)
                product = product.Replace("Windows 10", "Windows 11");

            return $"{product} {display} (build {build})".Replace("  ", " ").Trim();
        }
        catch
        {
            return RuntimeInformation.OSDescription;
        }
    }
}
