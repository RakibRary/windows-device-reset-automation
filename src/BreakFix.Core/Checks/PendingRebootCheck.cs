using Microsoft.Win32;

namespace BreakFix.Core.Checks;

/// <summary>
/// Detects whether Windows is waiting on a reboot (from servicing, Windows Update, a
/// queued file rename, or a computer rename). A pending reboot can leave servicing
/// half-applied, so it's a go/no-go signal before wiping or imaging.
/// </summary>
public sealed class PendingRebootCheck : ICheck
{
    public string Id => "pending-reboot";
    public string Title => "Pending Reboot";

    public CheckResult Run(CheckContext context)
    {
        var result = new CheckResult { CheckId = Id, Title = Title };
        var reasons = new List<string>();

        if (SubKeyExists(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending"))
            reasons.Add("Component servicing");

        if (SubKeyExists(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired"))
            reasons.Add("Windows Update");

        using (var sm = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager"))
        {
            if (sm?.GetValue("PendingFileRenameOperations") is string[] { Length: > 0 })
                reasons.Add("Pending file renames");
        }

        if (ComputerRenamePending())
            reasons.Add("Computer rename");

        if (reasons.Count == 0)
        {
            result.Status = CheckStatus.Ok;
            result.Headline = "No reboot is pending.";
            return result;
        }

        foreach (var r in reasons) result.AddDetail("Source", r);
        result.Status = CheckStatus.Warning;
        result.Headline = $"A reboot is pending ({string.Join(", ", reasons)}).";
        result.Recommendation = "Reboot and re-scan so servicing finishes before wiping the device.";
        return result;
    }

    private static bool SubKeyExists(string path)
    {
        using var key = Registry.LocalMachine.OpenSubKey(path);
        return key is not null;
    }

    private static bool ComputerRenamePending()
    {
        using var active = Registry.LocalMachine.OpenSubKey(
            @"SYSTEM\CurrentControlSet\Control\ComputerName\ActiveComputerName");
        using var pending = Registry.LocalMachine.OpenSubKey(
            @"SYSTEM\CurrentControlSet\Control\ComputerName\ComputerName");

        return active?.GetValue("ComputerName") is string a &&
               pending?.GetValue("ComputerName") is string p &&
               !a.Equals(p, StringComparison.OrdinalIgnoreCase);
    }
}
