using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BreakFix.Core;
using BreakFix.Core.Backup;
using BreakFix.Core.Checks;
using BreakFix.Core.Infrastructure;

namespace BreakFix.Ui;

/// <summary>
/// Runs the unattended backup tasks in sequence, showing each with its icon, a live status
/// glyph, and an overall segmented progress bar. Interactive tasks (BitLocker manager,
/// OneDrive sign-in, folder pickers, the Autopilot drop) are intentionally left out — they
/// need a human — so this covers the "collect everything to the backup folder" steps.
/// </summary>
public partial class AutoRunWindow : Window
{
    private enum Outcome { Ok, Warn, Skip, Fail }

    private readonly ProfilePaths _paths;
    private readonly string _backupFolder;
    private readonly ScanReport? _report;
    private readonly string? _vaultPassword;
    private readonly MigrationTasks _tasks = new();
    private readonly ObservableCollection<AutoStep> _steps = new();

    // Segmented progress bar (mirrors the main window's).
    private const int SegmentCount = 20;
    private readonly List<Border> _segments = new();
    private int _litSegments = -1;
    private static readonly Brush SegDim = Freeze("#1E1E1E");

    /// <param name="vaultPassword">Password for the backup's secrets vault; null skips the Wi-Fi
    /// step (Wi-Fi keys are never written in plaintext).</param>
    public AutoRunWindow(ProfilePaths paths, string backupFolder, ScanReport? report, string? vaultPassword = null)
    {
        InitializeComponent();
        _paths = paths;
        _backupFolder = backupFolder;
        _report = report;
        _vaultPassword = vaultPassword;

        TargetPath.Text = backupFolder;
        BuildSteps();
        StepList.ItemsSource = _steps;
        BuildSegments();

        Loaded += async (_, _) =>
        {
            await Task.Delay(450); // let the window paint before the first step
            await RunAll();
        };
    }

    // ---------------- steps ----------------

    private void BuildSteps()
    {
        _steps.Add(new AutoStep(RetroIcons.Folder, Ico("IcoYellow"), "Create backup folder"));
        _steps.Add(new AutoStep(RetroIcons.Star, Ico("IcoPink"), "Export bookmarks"));
        _steps.Add(new AutoStep(RetroIcons.Envelope, Ico("IcoOrange"), "Back up Outlook"));
        _steps.Add(new AutoStep(RetroIcons.Note, Ico("IcoPurple"), "Back up Sticky Notes"));
        _steps.Add(new AutoStep(RetroIcons.Wifi, Ico("IcoGreen"), "Export Wi-Fi profiles (encrypted)"));
        _steps.Add(new AutoStep(RetroIcons.Server, Ico("IcoTeal"), "Save mapped drives"));
        _steps.Add(new AutoStep(RetroIcons.File, Ico("IcoCyan"), "Export scan JSON"));
        _steps.Add(new AutoStep(RetroIcons.Box, Ico("IcoOrange"), "Zip backup folder"));
    }

    private async Task RunAll()
    {
        CloseBtn.IsEnabled = false;

        var ops = new Func<Task<(Outcome, string)>>[]
        {
            CreateFolderStep,
            ExportBrowsersStep,
            OutlookStep,
            StickyStep,
            WifiStep,
            MappedDrivesStep,
            JsonStep,
            ZipStep,
        };

        int failures = 0;
        for (int i = 0; i < ops.Length; i++)
        {
            var step = _steps[i];
            step.SetRunning();
            StatusLine.Text = $"> {step.Name}...";

            (Outcome outcome, string message) result;
            try
            {
                result = await ops[i]();
            }
            catch (Exception ex)
            {
                result = (Outcome.Fail, ex.Message);
            }

            switch (result.outcome)
            {
                case Outcome.Ok: step.SetOk(); break;
                case Outcome.Warn: step.SetWarn(); break;
                case Outcome.Skip: step.SetSkipped(); break;
                default: step.SetFailed(); failures++; break;
            }
            step.Detail = result.message;

            SetProgress((i + 1) * 100.0 / ops.Length);
            await Task.Delay(180); // brief beat so the run is watchable
        }

        StatusLine.Text = failures == 0
            ? "> auto backup complete — all steps finished."
            : $"> auto backup finished with {failures} issue(s) — review above.";
        OpenFolderBtn.IsEnabled = true;
        CloseBtn.IsEnabled = true;
        CloseBtn.Content = "[ DONE ]";
    }

    private async Task<(Outcome, string)> CreateFolderStep()
    {
        await Task.Run(() => Directory.CreateDirectory(_backupFolder));
        return (Outcome.Ok, _backupFolder);
    }

    private async Task<(Outcome, string)> ExportBrowsersStep()
    {
        var backup = await Task.Run(() =>
            new BackupCollector().CollectInto(_paths, _backupFolder, _ => { }));
        if (_report is not null) _report.Backup = backup;
        return (Outcome.Ok, $"{backup.Items.Count} item(s), {Format.Bytes(backup.TotalBytes)}");
    }

    private async Task<(Outcome, string)> OutlookStep() =>
        Map(await Task.Run(() => _tasks.BackupOutlookSignatures(_paths, _backupFolder)));

    private async Task<(Outcome, string)> StickyStep() =>
        Map(await Task.Run(() => _tasks.BackupStickyNotes(_paths, _backupFolder)));

    private async Task<(Outcome, string)> WifiStep()
    {
        if (_vaultPassword is null)
            return (Outcome.Skip, "skipped — no vault password chosen");
        string password = _vaultPassword;
        return Map(await Task.Run(() => _tasks.ExportWifiProfiles(_backupFolder, password)));
    }

    private async Task<(Outcome, string)> MappedDrivesStep() =>
        Map(await Task.Run(() => _tasks.SaveMappedDrives(_backupFolder)));

    private async Task<(Outcome, string)> JsonStep()
    {
        if (_report is null)
            return (Outcome.Skip, "no scan results to export — run a scan first");

        string path = Path.Combine(_backupFolder, $"BreakFix_Scan_{DateTime.Now:yyyy-MM-dd_HHmm}.json");
        await Task.Run(() =>
        {
            var options = new JsonSerializerOptions
            {
                WriteIndented = true,
                Converters = { new JsonStringEnumConverter() }
            };
            File.WriteAllText(path, JsonSerializer.Serialize(_report, options));
        });
        return (Outcome.Ok, Path.GetFileName(path));
    }

    private async Task<(Outcome, string)> ZipStep()
    {
        try
        {
            string zip = await Task.Run(() => _tasks.CreateZip(_backupFolder));
            return (Outcome.Ok, $"{Path.GetFileName(zip)} ({Format.Bytes(new FileInfo(zip).Length)})");
        }
        catch (Exception ex)
        {
            return (Outcome.Fail, ex.Message);
        }
    }

    /// <summary>Maps a Core task result to a step outcome + one-line message.</summary>
    private static (Outcome, string) Map(MigrationTaskResult r)
    {
        var outcome = r.Status switch
        {
            CheckStatus.Ok => Outcome.Ok,
            CheckStatus.Warning => Outcome.Warn,
            CheckStatus.Error => Outcome.Fail,
            CheckStatus.NotApplicable => Outcome.Skip,
            _ => Outcome.Ok
        };
        // The result text is a small block; collapse it to a single line for the row.
        string[] lines = r.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        string message = lines.Length > 1 ? lines[1].Trim() : lines.Length == 1 ? lines[0].Trim() : "";
        return (outcome, message);
    }

    // ---------------- segmented bar ----------------

    private void BuildSegments()
    {
        for (int i = 0; i < SegmentCount; i++)
        {
            var seg = new Border { Background = SegDim, Margin = new Thickness(0, 0, 2, 0) };
            _segments.Add(seg);
            SegmentHost.Children.Add(seg);
        }
    }

    private void SetProgress(double pct)
    {
        pct = Math.Clamp(pct, 0, 100);
        PercentText.Text = $"{pct:0}%";

        int lit = (int)Math.Round(pct / 100.0 * SegmentCount);
        if (lit == _litSegments) return;

        for (int i = 0; i < _segments.Count; i++)
            _segments[i].Background = i < lit ? Theme.Ok : SegDim;

        _litSegments = lit;
    }

    // ---------------- chrome ----------------

    private void Title_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!Directory.Exists(_backupFolder)) Directory.CreateDirectory(_backupFolder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_backupFolder}\"") { UseShellExecute = true });
        }
        catch { /* best effort */ }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private static Brush Ico(string key) => (Brush)Application.Current.Resources[key];

    private static Brush Freeze(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
