using System.Text;
using System.Text.RegularExpressions;
using BreakFix.Core.Checks;

namespace BreakFix.Core.Restore;

/// <summary>One app from the old PC, compared against what's installed on this PC.</summary>
public sealed class AppChecklistItem
{
    public required string Name { get; init; }
    public string Version { get; init; } = "";
    public string Publisher { get; init; } = "";

    /// <summary>Something with the same (version-less) name is installed on this PC right now.</summary>
    public bool InstalledHere { get; init; }

    /// <summary>Runtimes, redistributables, drivers and SDKs — normally come back on their own.</summary>
    public bool IsRuntime { get; init; }

    /// <summary>The technician's tick. Starts ticked for apps already installed here.</summary>
    public bool Done { get; set; }

    public string StatusText => InstalledHere ? "installed" : "MISSING";
}

/// <summary>Builds the reinstall checklist from the old PC's InstalledApps CSV.</summary>
public static class AppChecklist
{
    private static readonly Regex RuntimePattern = new(
        @"redistributable|runtime|\.net\b|driver|\bsdk\b|webview2|update for|hotfix|" +
        @"vcredist|visual c\+\+|directx|\bdriver\b|chipset|firmware|bonjour|framework",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static List<AppChecklistItem> Build(string csvPath)
    {
        var installedNow = new HashSet<string>(
            InstalledAppsCheck.ReadInstalledApps().Select(a => Normalize(a.Name)));

        var items = new List<AppChecklistItem>();
        var seen = new HashSet<string>();
        foreach (var row in ReadCsv(csvPath).Skip(1)) // header: Name,Version,Publisher,Install Date,Scope
        {
            if (row.Count == 0 || string.IsNullOrWhiteSpace(row[0])) continue;
            string name = row[0].Trim();
            string key = Normalize(name);
            if (!seen.Add(key)) continue;

            bool here = installedNow.Contains(key);
            items.Add(new AppChecklistItem
            {
                Name = name,
                Version = row.Count > 1 ? row[1] : "",
                Publisher = row.Count > 2 ? row[2] : "",
                InstalledHere = here,
                IsRuntime = RuntimePattern.IsMatch(name),
                Done = here
            });
        }

        // Missing apps first, then alphabetical.
        return items.OrderBy(i => i.InstalledHere).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Saves the checklist (with the Done ticks) as a CSV next to the backup.</summary>
    public static string Save(IEnumerable<AppChecklistItem> items, string folder)
    {
        string path = Path.Combine(folder, $"Reinstall_Checklist_{Environment.MachineName}_{DateTime.Now:yyyy-MM-dd_HHmm}.csv");
        var sb = new StringBuilder();
        sb.AppendLine("Done,Name,Version,Publisher,Status on new PC");
        foreach (var i in items)
            sb.AppendLine(string.Join(",", i.Done ? "yes" : "", Csv(i.Name), Csv(i.Version), Csv(i.Publisher), i.StatusText));
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        return path;
    }

    /// <summary>
    /// Version-insensitive key so "7-Zip 23.01 (x64)" on the old PC matches "7-Zip 24.08 (x64)" here.
    /// Drops parenthesised parts and version-looking tokens.
    /// </summary>
    internal static string Normalize(string name)
    {
        string s = name.ToLowerInvariant();
        s = Regex.Replace(s, @"\([^)]*\)", " ");
        s = Regex.Replace(s, @"\bv?\d+(\.\d+)+[a-z0-9\-]*\b", " ");
        s = Regex.Replace(s, @"[^a-z0-9+#]+", " ");
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    /// <summary>Minimal RFC 4180 reader (quoted fields, doubled quotes, commas inside quotes).</summary>
    internal static IEnumerable<List<string>> ReadCsv(string path)
    {
        foreach (var line in File.ReadLines(path, Encoding.UTF8))
        {
            var fields = new List<string>();
            var cur = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (quoted)
                {
                    if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { cur.Append('"'); i++; }
                    else if (c == '"') quoted = false;
                    else cur.Append(c);
                }
                else if (c == '"') quoted = true;
                else if (c == ',') { fields.Add(cur.ToString()); cur.Clear(); }
                else cur.Append(c);
            }
            fields.Add(cur.ToString());
            yield return fields;
        }
    }

    private static string Csv(string value) =>
        value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0 ? value : "\"" + value.Replace("\"", "\"\"") + "\"";
}
