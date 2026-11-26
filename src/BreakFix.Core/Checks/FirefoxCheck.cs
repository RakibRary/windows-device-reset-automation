using System.Text.Json;
using BreakFix.Core.Infrastructure;

namespace BreakFix.Core.Checks;

/// <summary>
/// Detects Firefox profiles and the data worth preserving. Bookmarks live in
/// places.sqlite (a locked SQLite DB), so we report its presence/size rather than a
/// count to stay dependency-free; saved-login *count* is read from logins.json,
/// which is plain JSON (the values are still encrypted and are not read).
///
/// As you noted, Firefox Sync status can't be verified reliably from the profile,
/// so this check errs toward a warning whenever there's data present.
/// </summary>
public sealed class FirefoxCheck : ICheck
{
    public string Id => "firefox";
    public string Title => "Firefox";

    public CheckResult Run(CheckContext context)
    {
        var result = new CheckResult { CheckId = Id, Title = Title };

        string root = context.Paths.FirefoxRoot;
        string profilesIni = Path.Combine(root, "profiles.ini");

        if (!File.Exists(profilesIni))
        {
            result.Status = CheckStatus.NotApplicable;
            result.Headline = "Firefox is not installed for this user.";
            return result;
        }

        var profiles = ReadProfilePaths(profilesIni, root);
        if (profiles.Count == 0)
        {
            result.Status = CheckStatus.Info;
            result.Headline = "Firefox is installed but no profiles were found.";
            return result;
        }

        bool anyData = false;
        int totalLogins = 0;

        foreach (var profileDir in profiles)
        {
            string profileName = Path.GetFileName(profileDir);
            var facts = new List<string>();

            string places = Path.Combine(profileDir, "places.sqlite");
            if (File.Exists(places))
            {
                anyData = true;
                facts.Add($"bookmarks/history DB {Format.Bytes(new FileInfo(places).Length)}");
            }

            int logins = CountFirefoxLogins(Path.Combine(profileDir, "logins.json"));
            if (logins > 0)
            {
                totalLogins += logins;
                facts.Add($"{Format.Count(logins)} saved logins");
            }

            result.AddDetail($"Profile: {profileName}",
                facts.Count > 0 ? string.Join(" · ", facts) : "no notable data");
        }

        if (anyData)
        {
            result.Status = CheckStatus.Warning;
            result.Headline = "Firefox data present — sync status can't be verified from the profile.";
            result.Recommendation =
                "Confirm the user is signed into a Firefox Account with sync on, or back up the profile folder, before wiping." +
                (totalLogins > 0
                    ? " Saved passwords cannot be exported programmatically — use Firefox sync or its export UI."
                    : "");
        }
        else
        {
            result.Status = CheckStatus.Info;
            result.Headline = "Firefox profile(s) present with no notable data.";
        }

        return result;
    }

    /// <summary>Minimal profiles.ini parser: returns resolved profile directory paths.</summary>
    private static List<string> ReadProfilePaths(string profilesIni, string firefoxRoot)
    {
        var result = new List<string>();
        string? path = null;
        bool isRelative = true;

        void Flush()
        {
            if (path is null) return;
            string full = isRelative
                ? Path.Combine(firefoxRoot, path.Replace('/', Path.DirectorySeparatorChar))
                : path;
            if (Directory.Exists(full)) result.Add(full);
            path = null;
            isRelative = true;
        }

        foreach (var raw in File.ReadLines(profilesIni))
        {
            string line = raw.Trim();
            if (line.StartsWith('['))
            {
                Flush(); // section boundary
                continue;
            }

            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = line[..eq].Trim();
            string value = line[(eq + 1)..].Trim();

            if (key.Equals("Path", StringComparison.OrdinalIgnoreCase)) path = value;
            else if (key.Equals("IsRelative", StringComparison.OrdinalIgnoreCase)) isRelative = value == "1";
        }
        Flush();

        return result;
    }

    /// <summary>Counts entries in logins.json (encrypted values are not read).</summary>
    private static int CountFirefoxLogins(string loginsJson)
    {
        if (!File.Exists(loginsJson)) return 0;
        try
        {
            using var doc = JsonDocument.Parse(ChromiumData.ReadSharedText(loginsJson));
            return doc.RootElement.TryGetProperty("logins", out var logins) &&
                   logins.ValueKind == JsonValueKind.Array
                ? logins.GetArrayLength()
                : 0;
        }
        catch (JsonException)
        {
            return 0;
        }
    }
}
