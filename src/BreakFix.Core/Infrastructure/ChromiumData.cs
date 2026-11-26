using System.Net;
using System.Text;
using System.Text.Json;

namespace BreakFix.Core.Infrastructure;

/// <summary>
/// Helpers for reading Chromium-family browser data (Chrome, Edge). All reads use
/// shared file access so they work even while the browser is open, and read only
/// the plain-JSON files (Preferences, Bookmarks) — never the encrypted credential
/// stores.
/// </summary>
public static class ChromiumData
{
    /// <summary>Reads a text file even if another process holds it open.</summary>
    public static string ReadSharedText(string path)
    {
        using var fs = new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs);
        return reader.ReadToEnd();
    }

    /// <summary>Profile subfolders under a "User Data" root (Default, Profile 1, ...), skipping system/guest.</summary>
    public static IEnumerable<string> EnumerateProfiles(string userDataRoot)
    {
        if (!Directory.Exists(userDataRoot)) yield break;

        foreach (var dir in Directory.EnumerateDirectories(userDataRoot))
        {
            string name = Path.GetFileName(dir);
            if (name.Equals("System Profile", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Guest Profile", StringComparison.OrdinalIgnoreCase))
                continue;

            if (File.Exists(Path.Combine(dir, "Preferences")))
                yield return dir;
        }
    }

    /// <summary>Signed-in account email from a profile's Preferences file, or null.</summary>
    public static string? GetSignedInEmail(string profileDir)
    {
        string prefs = Path.Combine(profileDir, "Preferences");
        if (!File.Exists(prefs)) return null;

        try
        {
            using var doc = JsonDocument.Parse(ReadSharedText(prefs));
            if (doc.RootElement.TryGetProperty("account_info", out var accounts) &&
                accounts.ValueKind == JsonValueKind.Array)
            {
                foreach (var acc in accounts.EnumerateArray())
                    if (acc.TryGetProperty("email", out var email) &&
                        email.GetString() is { Length: > 0 } e)
                        return e;
            }
        }
        catch (JsonException) { /* corrupt/locked prefs — treat as not signed in */ }

        return null;
    }

    /// <summary>Counts saved bookmarks (URL entries) in a profile, or 0 if none.</summary>
    public static int CountBookmarks(string profileDir)
    {
        string path = Path.Combine(profileDir, "Bookmarks");
        if (!File.Exists(path)) return 0;

        try
        {
            using var doc = JsonDocument.Parse(ReadSharedText(path));
            if (!doc.RootElement.TryGetProperty("roots", out var roots)) return 0;

            int count = 0;
            foreach (var root in roots.EnumerateObject())
                count += CountUrls(root.Value);
            return count;
        }
        catch (JsonException)
        {
            return 0;
        }
    }

    private static int CountUrls(JsonElement node)
    {
        if (node.ValueKind != JsonValueKind.Object) return 0;

        int count = 0;
        if (node.TryGetProperty("type", out var type) && type.GetString() == "url")
            count++;

        if (node.TryGetProperty("children", out var children) &&
            children.ValueKind == JsonValueKind.Array)
            foreach (var child in children.EnumerateArray())
                count += CountUrls(child);

        return count;
    }

    /// <summary>
    /// Converts a profile's Bookmarks file into a standard Netscape bookmarks.html
    /// that can be imported into any browser. Returns null if there are no bookmarks.
    /// </summary>
    public static string? ExportBookmarksHtml(string profileDir, string heading)
    {
        string path = Path.Combine(profileDir, "Bookmarks");
        if (!File.Exists(path)) return null;

        JsonDocument doc;
        try { doc = JsonDocument.Parse(ReadSharedText(path)); }
        catch (JsonException) { return null; }

        using (doc)
        {
            if (!doc.RootElement.TryGetProperty("roots", out var roots)) return null;

            var sb = new StringBuilder();
            sb.AppendLine("<!DOCTYPE NETSCAPE-Bookmark-file-1>");
            sb.AppendLine("<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">");
            sb.AppendLine($"<TITLE>Bookmarks - {WebUtility.HtmlEncode(heading)}</TITLE>");
            sb.AppendLine($"<H1>Bookmarks - {WebUtility.HtmlEncode(heading)}</H1>");
            sb.AppendLine("<DL><p>");

            foreach (var root in roots.EnumerateObject())
                WriteNode(sb, root.Value, 1);

            sb.AppendLine("</DL><p>");
            return sb.ToString();
        }
    }

    private static void WriteNode(StringBuilder sb, JsonElement node, int depth)
    {
        if (node.ValueKind != JsonValueKind.Object) return;
        string indent = new string(' ', depth * 4);
        string? type = node.TryGetProperty("type", out var t) ? t.GetString() : null;
        string name = node.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";

        if (type == "url")
        {
            string url = node.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
            sb.AppendLine($"{indent}<DT><A HREF=\"{WebUtility.HtmlEncode(url)}\">{WebUtility.HtmlEncode(name)}</A>");
        }
        else if (type == "folder")
        {
            sb.AppendLine($"{indent}<DT><H3>{WebUtility.HtmlEncode(name)}</H3>");
            sb.AppendLine($"{indent}<DL><p>");
            if (node.TryGetProperty("children", out var children) &&
                children.ValueKind == JsonValueKind.Array)
                foreach (var child in children.EnumerateArray())
                    WriteNode(sb, child, depth + 1);
            sb.AppendLine($"{indent}</DL><p>");
        }
    }
}
