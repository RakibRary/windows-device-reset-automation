using Microsoft.Win32;

namespace BreakFix.Core.Checks;

/// <summary>
/// Lists the user's persistent mapped network drives (read from HKCU\Network so that
/// disconnected mappings still show up). The data lives on the server and survives a
/// wipe, so this is informational — its value is recording the UNC paths so the drives
/// can be re-mapped after re-imaging.
/// </summary>
public sealed class NetworkDriveCheck : ICheck
{
    public string Id => "network-drives";
    public string Title => "Mapped network drives";

    public CheckResult Run(CheckContext context)
    {
        var result = new CheckResult { CheckId = Id, Title = Title };

        var mappings = new List<(string Letter, string Path)>();
        using (var network = Registry.CurrentUser.OpenSubKey("Network"))
        {
            if (network is not null)
            {
                foreach (var letter in network.GetSubKeyNames())
                {
                    using var sub = network.OpenSubKey(letter);
                    if (sub?.GetValue("RemotePath") is string remote && !string.IsNullOrWhiteSpace(remote))
                        mappings.Add((letter.ToUpperInvariant(), remote));
                }
            }
        }

        mappings.Sort((a, b) => string.CompareOrdinal(a.Letter, b.Letter));

        if (mappings.Count == 0)
        {
            result.Status = CheckStatus.Info;
            result.Headline = "No mapped network drives are configured for this user.";
            return result;
        }

        foreach (var (letter, path) in mappings)
            result.AddDetail($"{letter}:", path);

        result.Status = CheckStatus.Info;
        result.Headline = $"{mappings.Count} mapped network drive(s) configured.";
        result.Recommendation =
            "Record these UNC paths so the drives can be re-mapped after re-imaging. " +
            "Data on the server is unaffected by the wipe.";

        return result;
    }
}
