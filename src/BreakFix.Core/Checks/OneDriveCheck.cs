using System.Diagnostics;
using Microsoft.Win32;

namespace BreakFix.Core.Checks;

/// <summary>
/// Checks OneDrive: is it installed, is an account signed in, is the process
/// running, and — most importantly for a migration — are Desktop/Documents/Pictures
/// redirected into OneDrive (Known Folder Move), which is what actually protects the
/// user's files through a wipe.
/// </summary>
public sealed class OneDriveCheck : ICheck
{
    public string Id => "onedrive";
    public string Title => "OneDrive";

    public CheckResult Run(CheckContext context)
    {
        var result = new CheckResult { CheckId = Id, Title = Title };

        // --- Installed? ---
        using var oneDriveKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive");
        string? version = oneDriveKey?.GetValue("Version") as string;
        bool installed = oneDriveKey is not null;

        if (!installed)
        {
            result.Status = CheckStatus.NotApplicable;
            result.Headline = "OneDrive is not installed for this user.";
            return result;
        }

        result.AddDetail("Installed", version is null ? "Yes" : $"Yes (v{version})");

        // --- Signed-in account(s)? ---
        var accounts = ReadAccounts();
        if (accounts.Count > 0)
            result.AddDetail("Signed-in account(s)", string.Join(", ", accounts));
        else
            result.AddDetail("Signed-in account(s)", "None detected");

        // --- Running? ---
        bool running = Process.GetProcessesByName("OneDrive").Length > 0;
        result.AddDetail("Sync process running", running ? "Yes" : "No");

        // --- Known Folder Move (Desktop/Documents/Pictures redirected)? ---
        string? oneDrivePath =
            Environment.GetEnvironmentVariable("OneDrive")
            ?? Environment.GetEnvironmentVariable("OneDriveConsumer")
            ?? Environment.GetEnvironmentVariable("OneDriveCommercial");

        var redirected = new List<string>();
        var notRedirected = new List<string>();
        void CheckKfm(string label, Environment.SpecialFolder folder)
        {
            string path = Environment.GetFolderPath(folder);
            if (!string.IsNullOrEmpty(oneDrivePath) &&
                path.StartsWith(oneDrivePath, StringComparison.OrdinalIgnoreCase))
                redirected.Add(label);
            else
                notRedirected.Add(label);
        }

        CheckKfm("Desktop", Environment.SpecialFolder.DesktopDirectory);
        CheckKfm("Documents", Environment.SpecialFolder.MyDocuments);
        CheckKfm("Pictures", Environment.SpecialFolder.MyPictures);

        result.AddDetail("Folders backed up to OneDrive",
            redirected.Count > 0 ? string.Join(", ", redirected) : "None");

        // --- Decide overall status ---
        if (accounts.Count == 0)
        {
            result.Status = CheckStatus.Warning;
            result.Headline = "OneDrive is installed but no account is signed in — nothing is being backed up.";
            result.Recommendation = "Sign the user into OneDrive and turn on folder backup before wiping.";
        }
        else if (!running)
        {
            result.Status = CheckStatus.Warning;
            result.Headline = "OneDrive is signed in but not running — sync may be paused or stopped.";
            result.Recommendation = "Start OneDrive and confirm it finishes syncing (green check) before wiping.";
        }
        else if (notRedirected.Count > 0)
        {
            result.Status = CheckStatus.Warning;
            result.Headline = $"These folders are NOT protected by OneDrive: {string.Join(", ", notRedirected)}.";
            result.Recommendation =
                "Turn on Known Folder Move for the missing folders, or back them up manually with this tool.";
        }
        else
        {
            result.Status = CheckStatus.Ok;
            result.Headline = "Signed in, running, and Desktop/Documents/Pictures are backed up to OneDrive.";
        }

        return result;
    }

    /// <summary>Reads signed-in account emails from HKCU\Software\Microsoft\OneDrive\Accounts\*.</summary>
    private static List<string> ReadAccounts()
    {
        var emails = new List<string>();
        using var accountsKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive\Accounts");
        if (accountsKey is null) return emails;

        foreach (var name in accountsKey.GetSubKeyNames())
        {
            using var account = accountsKey.OpenSubKey(name);
            if (account?.GetValue("UserEmail") is string email && !string.IsNullOrWhiteSpace(email))
                emails.Add(email);
        }
        return emails;
    }
}
