using BreakFix.Core.Backup;
using BreakFix.Core.Checks;

namespace BreakFix.Core;

/// <summary>The full output of a scan: machine context, every check result, and any backup that ran.</summary>
public sealed class ScanReport
{
    public DateTime GeneratedAt { get; init; } = DateTime.Now;
    public required string MachineName { get; init; }
    public required string UserName { get; init; }
    public required string WindowsVersion { get; init; }

    public List<CheckResult> Results { get; } = new();
    public BackupResult? Backup { get; set; }

    public int Count(CheckStatus status) => Results.Count(r => r.Status == status);
    public bool HasWarnings => Results.Any(r => r.Status is CheckStatus.Warning);
}
