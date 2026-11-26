using System.Diagnostics;
using System.Runtime.InteropServices;
using BreakFix.Core;
using BreakFix.Core.Backup;
using BreakFix.Core.Checks;
using BreakFix.Core.Infrastructure;
using BreakFix.Core.Reporting;
using Microsoft.Win32;

// ---- Guard: Windows only ----
if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
{
    Console.WriteLine("PC Deployment Toolkit runs on Windows only.");
    return 1;
}

// ---- Args ----
bool reportOnly = args.Contains("--report-only");
bool noOpen = args.Contains("--no-open");
bool noPause = args.Contains("--no-pause");
string? outArg = GetOption(args, "--out");

string userName = Environment.UserName;
var paths = ProfilePaths.ForCurrentUser();
string destinationRoot = outArg ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

Banner();

// ---- Scan ----
var report = new ScanReport
{
    MachineName = Environment.MachineName,
    UserName = userName,
    WindowsVersion = GetWindowsVersion()
};

var context = new CheckContext
{
    Paths = paths,
    UserName = userName,
    DestinationRoot = destinationRoot,
    Log = Console.WriteLine
};

Console.WriteLine("Running checks...\n");
ScanEngine.CreateDefault().Run(context, report);

// ---- Backup ----
if (!reportOnly)
{
    Console.WriteLine("\nCollecting backup...");
    report.Backup = new BackupCollector().Collect(paths, destinationRoot, userName, Console.WriteLine);
    Console.WriteLine($"Backup folder: {report.Backup.FolderPath}");
}

// ---- Report ----
string reportPath = report.Backup is { } b
    ? Path.Combine(b.FolderPath, "Migration_Report.html")
    : Path.Combine(destinationRoot, $"Migration_Report_{DateTime.Now:yyyy-MM-dd_HHmm}.html");

File.WriteAllText(reportPath, HtmlReportGenerator.Generate(report));

// ---- Console summary ----
PrintSummary(report, reportPath);

if (!noOpen)
    TryOpen(reportPath);

if (!noPause && !Console.IsInputRedirected)
{
    Console.WriteLine("\nPress Enter to close...");
    Console.ReadLine();
}

return report.HasWarnings ? 2 : 0;


// ============================ helpers ============================

static void Banner()
{
    Console.WriteLine("=====================================================");
    Console.WriteLine("  PC Deployment Toolkit — Pre-Wipe Migration Check");
    Console.WriteLine("=====================================================\n");
}

static string? GetOption(string[] args, string name)
{
    int i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

static void TryOpen(string path)
{
    try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
    catch { /* opening is best-effort */ }
}

static string GetWindowsVersion()
{
    try
    {
        using var key = Registry.LocalMachine.OpenSubKey(
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        if (key is null) return RuntimeInformation.OSDescription;

        string product = key.GetValue("ProductName") as string ?? "Windows";
        string display = key.GetValue("DisplayVersion") as string ?? "";
        string build = key.GetValue("CurrentBuild") as string ?? "";

        // ProductName still says "Windows 10" on Windows 11; correct via build number.
        if (int.TryParse(build, out int b) && b >= 22000)
            product = product.Replace("Windows 10", "Windows 11");

        return $"{product} {display} (build {build})".Replace("  ", " ").Trim();
    }
    catch
    {
        return RuntimeInformation.OSDescription;
    }
}

static void PrintSummary(ScanReport report, string reportPath)
{
    Console.WriteLine("\n----------------- SUMMARY -----------------");
    foreach (var r in report.Results)
    {
        var (color, tag) = r.Status switch
        {
            CheckStatus.Ok => (ConsoleColor.Green, "OK  "),
            CheckStatus.Warning => (ConsoleColor.Yellow, "WARN"),
            CheckStatus.Info => (ConsoleColor.Cyan, "INFO"),
            CheckStatus.NotApplicable => (ConsoleColor.DarkGray, "n/a "),
            CheckStatus.Error => (ConsoleColor.Red, "ERR "),
            _ => (ConsoleColor.Gray, "    ")
        };
        Console.ForegroundColor = color;
        Console.Write($"[{tag}] ");
        Console.ResetColor();
        Console.WriteLine($"{r.Title}: {r.Headline}");
    }
    Console.WriteLine("-------------------------------------------");

    int warnings = report.Count(CheckStatus.Warning);
    if (warnings > 0)
    {
        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.WriteLine($"\n⚠  {warnings} item(s) need attention BEFORE wiping. See the report.");
        Console.ResetColor();
    }
    else
    {
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine("\n✓  No blockers found.");
        Console.ResetColor();
    }

    Console.WriteLine($"\nReport: {reportPath}");
}
