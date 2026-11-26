using BreakFix.Core.Infrastructure;

namespace BreakFix.Core.Checks;

/// <summary>
/// Check for a Chromium-family browser (Chrome or Edge). Reports, per profile:
/// signed-in account, bookmark count, and whether a saved-password store exists.
///
/// Passwords are intentionally only *detected*, never decrypted or exported —
/// browsers protect saved credentials with app-bound encryption, and a tool that
/// silently dumped them would behave like an infostealer. The safe migration path
/// is browser sync or the browser's own export UI, which this check flags.
/// </summary>
public sealed class ChromiumBrowserCheck : ICheck
{
    private readonly string _displayName;
    private readonly Func<ProfilePaths, string> _userDataSelector;

    public ChromiumBrowserCheck(string displayName, Func<ProfilePaths, string> userDataSelector)
    {
        _displayName = displayName;
        _userDataSelector = userDataSelector;
    }

    public string Id => _displayName.Replace(" ", "-").ToLowerInvariant();
    public string Title => _displayName;

    public CheckResult Run(CheckContext context)
    {
        var result = new CheckResult { CheckId = Id, Title = Title };

        string userData = _userDataSelector(context.Paths);
        var profiles = ChromiumData.EnumerateProfiles(userData).ToList();

        if (profiles.Count == 0)
        {
            result.Status = CheckStatus.NotApplicable;
            result.Headline = $"{_displayName} is not installed for this user.";
            return result;
        }

        int totalBookmarks = 0;
        int signedInProfiles = 0;
        int profilesWithPasswords = 0;

        foreach (var profileDir in profiles)
        {
            string profileName = Path.GetFileName(profileDir);
            string? email = ChromiumData.GetSignedInEmail(profileDir);
            int bookmarks = ChromiumData.CountBookmarks(profileDir);
            bool hasPasswordStore = File.Exists(Path.Combine(profileDir, "Login Data"));

            if (email is not null) signedInProfiles++;
            if (hasPasswordStore) profilesWithPasswords++;
            totalBookmarks += bookmarks;

            var parts = new List<string>
            {
                email is null ? "not signed in" : $"signed in as {email}",
                $"{Format.Count(bookmarks)} bookmarks"
            };
            if (hasPasswordStore) parts.Add("saved-password store present");

            result.AddDetail($"Profile: {profileName}", string.Join(" · ", parts));
        }

        // Decide overall status.
        if (signedInProfiles == 0 && totalBookmarks > 0)
        {
            result.Status = CheckStatus.Warning;
            result.Headline =
                $"{Format.Count(totalBookmarks)} bookmarks found but no profile is signed in — data will be lost on wipe.";
            result.Recommendation =
                "Sign in and enable sync, or let this tool export the bookmarks to an importable file before wiping.";
        }
        else if (signedInProfiles > 0)
        {
            result.Status = CheckStatus.Ok;
            result.Headline =
                $"{signedInProfiles} profile(s) signed in, {Format.Count(totalBookmarks)} bookmarks.";
        }
        else
        {
            result.Status = CheckStatus.Info;
            result.Headline = $"{_displayName} present with no bookmarks and no signed-in profile.";
        }

        if (profilesWithPasswords > 0)
        {
            result.Recommendation ??=
                "Saved passwords cannot be exported programmatically — confirm the user has browser sign-in/sync on, " +
                "or export them from the browser's password manager, before wiping.";
        }

        return result;
    }
}
