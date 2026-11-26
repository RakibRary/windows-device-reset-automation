using Microsoft.Win32;

namespace BreakFix.Core.Checks;

/// <summary>
/// Lists printers installed for the machine and network printer connections for the
/// current user, plus the default printer. Informational — printers are re-added
/// after a wipe, but techs want the list so nothing is forgotten.
/// </summary>
public sealed class PrinterInfoCheck : ICheck
{
    public string Id => "printers";
    public string Title => "Printers";

    public CheckResult Run(CheckContext context)
    {
        var result = new CheckResult { CheckId = Id, Title = Title };

        var local = ReadLocalPrinters();
        var network = ReadNetworkConnections();
        string? def = ReadDefaultPrinter();

        foreach (var p in local)
            result.AddDetail("Printer", p);
        foreach (var p in network)
            result.AddDetail("Network printer", p);
        if (def is not null)
            result.AddDetail("Default", def);

        int total = local.Count + network.Count;
        result.Status = CheckStatus.Info;
        result.Headline = total == 0
            ? "No printers are installed for this user."
            : $"{total} printer(s) installed{(network.Count > 0 ? $", {network.Count} networked" : "")}.";

        return result;
    }

    /// <summary>Installed printers (readable by standard users).</summary>
    private static List<string> ReadLocalPrinters()
    {
        var names = new List<string>();
        using var key = Registry.LocalMachine.OpenSubKey(
            @"SYSTEM\CurrentControlSet\Control\Print\Printers");
        if (key is null) return names;

        names.AddRange(key.GetSubKeyNames());
        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names;
    }

    /// <summary>Per-user network printer connections, stored as ",,server,printer".</summary>
    private static List<string> ReadNetworkConnections()
    {
        var names = new List<string>();
        using var key = Registry.CurrentUser.OpenSubKey(@"Printers\Connections");
        if (key is null) return names;

        foreach (var name in key.GetSubKeyNames())
            names.Add(name.Replace(',', '\\'));
        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names;
    }

    /// <summary>Default printer name from HKCU (value is "name,driver,port").</summary>
    private static string? ReadDefaultPrinter()
    {
        using var key = Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows NT\CurrentVersion\Windows");
        if (key?.GetValue("Device") is not string device) return null;

        int comma = device.IndexOf(',');
        return comma > 0 ? device[..comma] : device;
    }
}
