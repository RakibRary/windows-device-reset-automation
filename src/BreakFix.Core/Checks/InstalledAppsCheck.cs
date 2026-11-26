using System.Globalization;
using System.Text;
using Microsoft.Win32;

namespace BreakFix.Core.Checks;

/// <summary>
/// Enumerates the applications installed on this machine (the same set Windows shows in
/// "Apps &amp; features" / "Programs and Features") and writes the full list to a CSV on the
/// destination — normally the Desktop — so the technician can reinstall the same software on
/// the rebuilt machine. Informational: installed apps aren't a blocker to wiping, but the
/// list is easy to lose once the box is gone.
/// </summary>
public sealed class InstalledAppsCheck : ICheck
{
    public string Id => "installed-apps";
    public string Title => "Installed Apps";

    private const string UninstallPath =
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    /// <summary>How many apps to list inline in the report; the full set lives in the CSV.</summary>
    private const int PreviewCount = 15;

    internal sealed record InstalledApp(
        string Name, string Version, string Publisher, string InstallDate, string Scope);

    public CheckResult Run(CheckContext context)
    {
        var result = new CheckResult { CheckId = Id, Title = Title, Status = CheckStatus.Info };

        var apps = ReadInstalledApps();
        if (apps.Count == 0)
        {
            result.Headline = "No installed applications were found in the registry.";
            return result;
        }

        result.Headline = $"{apps.Count} application(s) installed.";

        // Save the full list next to the other migration artifacts. Saving the file is the
        // point of this check, so a failure is a Warning — otherwise the module shows a green
        // badge and the tech assumes the list was captured when it wasn't.
        try
        {
            string savedPath = SaveCsv(apps, context.DestinationRoot);
            result.AddDetail("Saved list", savedPath);
            context.Log($"  Saved {apps.Count} installed app(s) to {savedPath}");
        }
        catch (Exception ex)
        {
            result.Status = CheckStatus.Warning;
            result.AddDetail("Save failed", ex.Message);
            result.Recommendation =
                "The installed-apps list could not be written to disk — check permissions and " +
                "free space, then re-scan so the list is saved before wiping.";
        }

        foreach (var app in apps.Take(PreviewCount))
            result.AddDetail(app.Name, string.IsNullOrEmpty(app.Version) ? "(no version)" : app.Version);

        if (apps.Count > PreviewCount)
            result.AddDetail("...", $"and {apps.Count - PreviewCount} more — see the saved CSV.");

        return result;
    }

    /// <summary>
    /// Reads uninstall entries from every place Windows records them: the 64-bit and 32-bit
    /// machine views (32-bit apps live under WOW6432Node) plus the current user's hive, then
    /// de-dupes across them by name + version.
    /// </summary>
    internal static List<InstalledApp> ReadInstalledApps()
    {
        var apps = new List<InstalledApp>();
        // Keyed on (lower-cased name, version) so the same product isn't listed once per
        // registry view / hive. A value tuple compares its parts separately, so there is no
        // separator character that two different apps could accidentally share.
        var seen = new HashSet<(string Name, string Version)>();

        ReadFrom(RegistryHive.LocalMachine, RegistryView.Registry64, "Machine (64-bit)", apps, seen);
        ReadFrom(RegistryHive.LocalMachine, RegistryView.Registry32, "Machine (32-bit)", apps, seen);
        ReadFrom(RegistryHive.CurrentUser, RegistryView.Registry64, "Current user", apps, seen);

        apps.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return apps;
    }

    private static void ReadFrom(RegistryHive hive, RegistryView view, string scope,
        List<InstalledApp> apps, HashSet<(string Name, string Version)> seen)
    {
        using var baseKey = RegistryKey.OpenBaseKey(hive, view);
        using var uninstall = baseKey.OpenSubKey(UninstallPath);
        if (uninstall is null) return;

        foreach (var subName in uninstall.GetSubKeyNames())
        {
            InstalledApp? app;
            try
            {
                using var entry = uninstall.OpenSubKey(subName);
                app = ReadEntry(entry, scope);
            }
            catch
            {
                continue; // one unreadable entry shouldn't abort the whole enumeration
            }

            if (app is null) continue;

            if (seen.Add((app.Name.ToLowerInvariant(), app.Version)))
                apps.Add(app);
        }
    }

    private static InstalledApp? ReadEntry(RegistryKey? entry, string scope)
    {
        if (entry is null) return null;

        // Real, user-facing apps have a DisplayName. Anything without one is an installer
        // fragment, not something a tech would reinstall.
        if (entry.GetValue("DisplayName") is not string name || string.IsNullOrWhiteSpace(name))
            return null;

        // Skip OS/driver components and updates — they come back with Windows, not the app list.
        if (entry.GetValue("SystemComponent") is int sys && sys == 1) return null;
        if (entry.GetValue("ParentKeyName") is string parent && !string.IsNullOrEmpty(parent)) return null;
        if (entry.GetValue("ReleaseType") is string rt &&
            (rt.Contains("Update", StringComparison.OrdinalIgnoreCase) ||
             rt.Contains("Hotfix", StringComparison.OrdinalIgnoreCase)))
            return null;

        string version = (entry.GetValue("DisplayVersion") as string ?? "").Trim();
        string publisher = (entry.GetValue("Publisher") as string ?? "").Trim();
        string installDate = FormatInstallDate(entry.GetValue("InstallDate") as string);

        return new InstalledApp(name.Trim(), version, publisher, installDate, scope);
    }

    /// <summary>InstallDate is usually stored as "yyyyMMdd"; normalise it, else pass it through.</summary>
    private static string FormatInstallDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        if (raw.Length == 8 && DateTime.TryParseExact(
                raw, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return date.ToString("yyyy-MM-dd");
        return raw;
    }

    private static string SaveCsv(List<InstalledApp> apps, string destinationRoot)
    {
        Directory.CreateDirectory(destinationRoot);
        string path = Path.Combine(destinationRoot,
            $"InstalledApps_{Sanitize(Environment.MachineName)}_{DateTime.Now:yyyy-MM-dd_HHmm}.csv");

        var sb = new StringBuilder();
        sb.AppendLine("Name,Version,Publisher,Install Date,Scope");
        foreach (var a in apps)
            sb.AppendLine(string.Join(",",
                Csv(a.Name), Csv(a.Version), Csv(a.Publisher), Csv(a.InstallDate), Csv(a.Scope)));

        // BOM so Excel opens the UTF-8 file with the correct encoding.
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        return path;
    }

    /// <summary>Quotes and escapes a CSV field per RFC 4180 when it contains a special char.</summary>
    private static string Csv(string value) =>
        value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0
            ? value
            : "\"" + value.Replace("\"", "\"\"") + "\"";

    private static string Sanitize(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name;
    }
}
