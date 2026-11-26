using BreakFix.Core.Infrastructure;

namespace BreakFix.Core.Backup;

public sealed record BackupItem(string Description, string RelativePath, long SizeBytes);

/// <summary>The result of a backup collection run.</summary>
public sealed class BackupResult
{
    public required string FolderPath { get; init; }
    public List<BackupItem> Items { get; } = new();
    public List<string> Notes { get; } = new();
    public long TotalBytes => Items.Sum(i => i.SizeBytes);
}

/// <summary>
/// Collects the artifacts that are safe to move programmatically into a dated folder
/// on the destination (normally the Desktop):
///   • Chrome / Edge bookmarks — copied raw AND exported to an importable bookmarks.html
///   • Firefox places.sqlite (bookmarks + history)
///
/// Credential stores are deliberately NOT collected. See ChromiumBrowserCheck for why.
/// </summary>
public sealed class BackupCollector
{
    public BackupResult Collect(ProfilePaths paths, string destinationRoot, string userName, Action<string> log)
    {
        string stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmm");
        string folder = Path.Combine(destinationRoot, $"{Sanitize(userName)}_Migration_{stamp}");
        return CollectInto(paths, folder, log);
    }

    /// <summary>Collects browser data into an explicit folder (used by the auto-run flow so
    /// every backup step lands in the same folder).</summary>
    public BackupResult CollectInto(ProfilePaths paths, string folder, Action<string> log)
    {
        Directory.CreateDirectory(folder);

        var result = new BackupResult { FolderPath = folder };

        CollectChromium(result, "Chrome", paths.ChromeUserData, folder, log);
        CollectChromium(result, "Edge", paths.EdgeUserData, folder, log);
        CollectFirefox(result, paths, folder, log);

        result.Notes.Add(
            "Saved passwords are NOT included — they are protected by the browsers and can't be exported safely. " +
            "Use browser sync or the browser's own export before wiping.");

        return result;
    }

    private static void CollectChromium(
        BackupResult result, string browser, string userData, string backupFolder, Action<string> log)
    {
        var profiles = ChromiumData.EnumerateProfiles(userData).ToList();
        if (profiles.Count == 0) return;

        foreach (var profileDir in profiles)
        {
            string profileName = Path.GetFileName(profileDir);
            string dest = Path.Combine(backupFolder, "Browser", browser, profileName);
            Directory.CreateDirectory(dest);

            // Raw bookmarks file (round-trips perfectly if restoring the same browser).
            string rawSource = Path.Combine(profileDir, "Bookmarks");
            if (File.Exists(rawSource))
            {
                string rawDest = Path.Combine(dest, "Bookmarks");
                CopyShared(rawSource, rawDest);
                result.Items.Add(new BackupItem(
                    $"{browser} / {profileName} bookmarks (raw)",
                    Rel(backupFolder, rawDest), new FileInfo(rawDest).Length));
            }

            // Importable HTML export (works in any browser).
            string? html = ChromiumData.ExportBookmarksHtml(profileDir, $"{browser} — {profileName}");
            if (html is not null)
            {
                string htmlDest = Path.Combine(dest, "bookmarks.html");
                File.WriteAllText(htmlDest, html);
                result.Items.Add(new BackupItem(
                    $"{browser} / {profileName} bookmarks (importable HTML)",
                    Rel(backupFolder, htmlDest), new FileInfo(htmlDest).Length));
                log($"  Exported {browser} bookmarks ({profileName})");
            }
        }
    }

    private static void CollectFirefox(
        BackupResult result, ProfilePaths paths, string backupFolder, Action<string> log)
    {
        string profilesIni = Path.Combine(paths.FirefoxRoot, "profiles.ini");
        if (!File.Exists(profilesIni)) return;

        // Reuse the same simple resolution the check uses: any dir with places.sqlite.
        string profilesRoot = Path.Combine(paths.FirefoxRoot, "Profiles");
        if (!Directory.Exists(profilesRoot)) return;

        foreach (var profileDir in Directory.EnumerateDirectories(profilesRoot))
        {
            string places = Path.Combine(profileDir, "places.sqlite");
            if (!File.Exists(places)) continue;

            string profileName = Path.GetFileName(profileDir);
            string dest = Path.Combine(backupFolder, "Browser", "Firefox", profileName);
            Directory.CreateDirectory(dest);

            string placesDest = Path.Combine(dest, "places.sqlite");
            CopyShared(places, placesDest);
            result.Items.Add(new BackupItem(
                $"Firefox / {profileName} bookmarks+history DB",
                Rel(backupFolder, placesDest), new FileInfo(placesDest).Length));
            log($"  Copied Firefox places.sqlite ({profileName})");
        }
    }

    /// <summary>Copies a file using shared read so it works while the source app is open.</summary>
    private static void CopyShared(string source, string dest)
    {
        using var input = new FileStream(
            source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var output = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None);
        input.CopyTo(output);
    }

    private static string Rel(string root, string full) =>
        Path.GetRelativePath(root, full);

    private static string Sanitize(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name;
    }
}
