namespace BreakFix.Core.Infrastructure;

/// <summary>
/// Resolves well-known file locations for a given user profile root. The tool is
/// designed to run inside the target user's own session (a technician remotes in
/// and runs it as that user), so <see cref="ForCurrentUser"/> is the normal path.
/// </summary>
public sealed class ProfilePaths
{
    public string ProfileRoot { get; }

    public ProfilePaths(string profileRoot) => ProfileRoot = profileRoot;

    public static ProfilePaths ForCurrentUser() =>
        new(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    public string LocalAppData => Path.Combine(ProfileRoot, "AppData", "Local");
    public string RoamingAppData => Path.Combine(ProfileRoot, "AppData", "Roaming");

    public string ChromeUserData => Path.Combine(LocalAppData, "Google", "Chrome", "User Data");
    public string EdgeUserData => Path.Combine(LocalAppData, "Microsoft", "Edge", "User Data");
    public string FirefoxRoot => Path.Combine(RoamingAppData, "Mozilla", "Firefox");
}
