using System.IO.Compression;
using System.Text;
using BreakFix.Core.Infrastructure;
using BreakFix.Core.Security;

namespace BreakFix.Core.Restore;

/// <summary>A browser profile's importable bookmarks file found in a backup.</summary>
public sealed record BookmarkFile(string Browser, string Profile, string Path);

/// <summary>
/// What a backup folder (made by the BACKUP screen) contains, so the RESTORE screen can show
/// what's available and each restore task knows where to look.
/// </summary>
public sealed class BackupContents
{
    public required string Folder { get; init; }

    public string? VaultPath { get; init; }
    public List<string> LegacyWifiXml { get; init; } = new();
    public string? DrivesScript { get; init; }
    public string? SignaturesDir { get; init; }
    public List<string> PstFiles { get; init; } = new();
    public string? StickyNotesDir { get; init; }
    public string? AppListCsv { get; init; }
    public List<BookmarkFile> Bookmarks { get; init; } = new();
    public List<string> FirefoxPlaces { get; init; } = new();

    public bool HasVault => VaultPath is not null;
    public bool HasWifi => HasVault || LegacyWifiXml.Count > 0;

    /// <summary>Looks through a backup folder (and, for the app list, the folder it sits in).</summary>
    public static BackupContents Inspect(string folder)
    {
        folder = Path.GetFullPath(folder);
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException($"Backup folder not found: {folder}");

        string vault = SecretVault.PathIn(folder);
        string wifiDir = Path.Combine(folder, "WiFi");
        string drives = Path.Combine(folder, "Reconnect-Mapped-Drives.bat");
        string sigs = Path.Combine(folder, "Outlook", "Signatures");
        string pstDir = Path.Combine(folder, "Outlook", "DataFiles");
        string sticky = Path.Combine(folder, "StickyNotes");
        string browserRoot = Path.Combine(folder, "Browser");

        var bookmarks = new List<BookmarkFile>();
        var firefox = new List<string>();
        if (Directory.Exists(browserRoot))
        {
            foreach (var f in Directory.EnumerateFiles(browserRoot, "bookmarks.html", SearchOption.AllDirectories))
            {
                var profileDir = new DirectoryInfo(Path.GetDirectoryName(f)!);
                bookmarks.Add(new BookmarkFile(profileDir.Parent?.Name ?? "Browser", profileDir.Name, f));
            }
            firefox.AddRange(Directory.EnumerateFiles(browserRoot, "places.sqlite", SearchOption.AllDirectories));
        }

        return new BackupContents
        {
            Folder = folder,
            VaultPath = File.Exists(vault) ? vault : null,
            LegacyWifiXml = Directory.Exists(wifiDir) ? Directory.EnumerateFiles(wifiDir, "*.xml").ToList() : new(),
            DrivesScript = File.Exists(drives) ? drives : null,
            SignaturesDir = Directory.Exists(sigs) && Directory.EnumerateFileSystemEntries(sigs).Any() ? sigs : null,
            PstFiles = Directory.Exists(pstDir)
                ? Directory.EnumerateFiles(pstDir, "*.pst").ToList()
                : new(),
            StickyNotesDir = File.Exists(Path.Combine(sticky, "plum.sqlite")) ? sticky : null,
            AppListCsv = FindAppList(folder),
            Bookmarks = bookmarks,
            FirefoxPlaces = firefox,
        };
    }

    /// <summary>Newest InstalledApps_*.csv inside the backup, else next to it.</summary>
    private static string? FindAppList(string folder)
    {
        IEnumerable<FileInfo> Candidates(string dir) =>
            Directory.Exists(dir) ? new DirectoryInfo(dir).EnumerateFiles("InstalledApps_*.csv") : Enumerable.Empty<FileInfo>();

        var inside = Candidates(folder).OrderByDescending(f => f.LastWriteTime).FirstOrDefault();
        if (inside is not null) return inside.FullName;

        string? parent = Path.GetDirectoryName(folder);
        return parent is null ? null
            : Candidates(parent).OrderByDescending(f => f.LastWriteTime).FirstOrDefault()?.FullName;
    }

    /// <summary>Human-readable inventory for the activity log.</summary>
    public string Summary()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Backup loaded");
        sb.AppendLine($"  {Folder}");
        Line(sb, "Wi-Fi profiles", HasVault ? "in encrypted vault" : LegacyWifiXml.Count > 0 ? $"{LegacyWifiXml.Count} plaintext file(s)" : null);
        Line(sb, "Mapped drives", DrivesScript is null ? null : "reconnect script");
        Line(sb, "Outlook signatures", SignaturesDir is null ? null : "yes");
        Line(sb, "Outlook .pst files", PstFiles.Count > 0 ? $"{PstFiles.Count}" : null);
        Line(sb, "Sticky Notes", StickyNotesDir is null ? null : "yes");
        Line(sb, "Bookmarks", Bookmarks.Count + FirefoxPlaces.Count > 0
            ? string.Join(", ", Bookmarks.Select(b => $"{b.Browser}/{b.Profile}").Concat(FirefoxPlaces.Select(_ => "Firefox")))
            : null);
        Line(sb, "Installed-apps list", AppListCsv is null ? null : Path.GetFileName(AppListCsv));
        return sb.ToString().TrimEnd();

        static void Line(StringBuilder sb, string what, string? value) =>
            sb.AppendLine($"  [{(value is null ? "--" : "OK")}] {what,-20} {value ?? "not in this backup"}");
    }

    /// <summary>
    /// Extracts a backup .zip next to itself (or reuses an earlier extraction) and returns the
    /// backup folder inside it.
    /// </summary>
    public static string ExtractZip(string zipPath)
    {
        string target = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(zipPath))!,
            Path.GetFileNameWithoutExtension(zipPath) + "_restore");

        if (!Directory.Exists(target) || !Directory.EnumerateFileSystemEntries(target).Any())
        {
            Directory.CreateDirectory(target);
            ZipFile.ExtractToDirectory(zipPath, target, overwriteFiles: true);
        }

        // Zips made by the tool contain the backup folder itself as the single top-level entry.
        var dirs = Directory.GetDirectories(target);
        bool hasFiles = Directory.EnumerateFiles(target).Any();
        return dirs.Length == 1 && !hasFiles ? dirs[0] : target;
    }
}
