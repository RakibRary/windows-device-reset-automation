using BreakFix.Core.Infrastructure;

namespace BreakFix.Core.Checks;

/// <summary>
/// Finds Outlook data files in the standard locations. PST files hold local-only
/// mail (archives, personal folders) that is lost on a wipe, so their presence is a
/// warning. OST files are just a cached copy of a server mailbox and re-download
/// automatically, so they are reported for information only.
/// </summary>
public sealed class OutlookPstCheck : ICheck
{
    public string Id => "outlook-pst";
    public string Title => "Outlook data files";

    public CheckResult Run(CheckContext context)
    {
        var result = new CheckResult { CheckId = Id, Title = Title };

        var searchDirs = new[]
        {
            Path.Combine(context.Paths.LocalAppData, "Microsoft", "Outlook"),
            Path.Combine(context.Paths.RoamingAppData, "Microsoft", "Outlook"),
            Path.Combine(context.Paths.ProfileRoot, "Documents", "Outlook Files"),
        };

        var pst = new List<FileInfo>();
        var ost = new List<FileInfo>();

        foreach (var dir in searchDirs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var file in SafeEnumerate(dir))
            {
                if (file.Extension.Equals(".pst", StringComparison.OrdinalIgnoreCase)) pst.Add(file);
                else if (file.Extension.Equals(".ost", StringComparison.OrdinalIgnoreCase)) ost.Add(file);
            }
        }

        if (pst.Count == 0 && ost.Count == 0)
        {
            result.Status = CheckStatus.NotApplicable;
            result.Headline = "No Outlook .pst/.ost data files were found.";
            return result;
        }

        foreach (var f in pst.OrderByDescending(f => f.Length))
            result.AddDetail("PST (local)", $"{f.FullName}  ({Format.Bytes(f.Length)})");
        foreach (var f in ost.OrderByDescending(f => f.Length))
            result.AddDetail("OST (cached)", $"{f.FullName}  ({Format.Bytes(f.Length)})");

        if (pst.Count > 0)
        {
            long pstBytes = pst.Sum(f => f.Length);
            result.Status = CheckStatus.Warning;
            result.Headline =
                $"{pst.Count} local PST file(s) found ({Format.Bytes(pstBytes)}) — not stored in the cloud.";
            result.Recommendation =
                "Back up the .pst file(s) with this tool or copy them off the device before wiping — PST data is " +
                "local only and cannot be recovered afterwards. OST files are cached mailbox copies and can be ignored.";
        }
        else
        {
            result.Status = CheckStatus.Info;
            result.Headline =
                $"{ost.Count} OST cache file(s) found — these re-download from the mailbox, no backup needed.";
        }

        return result;
    }

    private static IEnumerable<FileInfo> SafeEnumerate(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return Enumerable.Empty<FileInfo>();
            return new DirectoryInfo(dir)
                .EnumerateFiles("*", SearchOption.TopDirectoryOnly)
                .ToList();
        }
        catch
        {
            return Enumerable.Empty<FileInfo>();
        }
    }
}
