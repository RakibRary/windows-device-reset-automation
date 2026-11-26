using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using BreakFix.Core.Backup;
using BreakFix.Core.Checks;
using BreakFix.Core.Infrastructure;
using BreakFix.Core.Security;
using Microsoft.Win32;

namespace BreakFix.Core.Restore;

/// <summary>
/// The RESTORE side: puts a backup made by <see cref="MigrationTasks"/> back onto a new PC.
/// Like the backup tasks, each method never throws — failures come back as an Error result.
/// Run as the user who will use the PC (mapped drives, signatures and notes are per-user).
/// </summary>
public sealed class RestoreTasks
{
    // ---------------- Wi-Fi ----------------

    /// <summary>
    /// Imports Wi-Fi profiles from the encrypted vault (or plaintext XML from older backups).
    /// Decrypted XML only ever exists in a private temp folder that is deleted afterwards.
    /// </summary>
    public MigrationTaskResult ImportWifi(BackupContents backup, string? vaultPassword)
    {
        string temp = Path.Combine(Path.GetTempPath(), "bft-wifi-" + Guid.NewGuid().ToString("N"));
        try
        {
            var files = new List<string>();
            if (backup.HasVault)
            {
                if (vaultPassword is null)
                    return Result(CheckStatus.Warning, "Wi-Fi profiles", "The vault password is needed to import Wi-Fi profiles.");

                var wifi = SecretVault.Read(backup.VaultPath!, vaultPassword)
                    .Where(e => e.Key.StartsWith("wifi/", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                Directory.CreateDirectory(temp);
                foreach (var (name, data) in wifi)
                {
                    string f = Path.Combine(temp, Path.GetFileName(name));
                    File.WriteAllBytes(f, data);
                    files.Add(f);
                }
            }
            files.AddRange(backup.LegacyWifiXml);

            if (files.Count == 0)
                return Result(CheckStatus.NotApplicable, "Wi-Fi profiles", "This backup has no Wi-Fi profiles.");

            // All-users profiles need admin; otherwise import for the current user only.
            string scope = DeviceJoin.IsElevated() ? "all" : "current";
            var lines = new List<string> { "Wi-Fi profiles" };
            int ok = 0;
            foreach (var f in files)
            {
                string ssid = ProfileName(f);
                var o = ProcessRunner.Run("netsh", $"wlan add profile filename=\"{f}\" user={scope}", 20_000);
                string msg = FirstLine(o.Combined);
                bool added = o.Succeeded || msg.Contains("is added", StringComparison.OrdinalIgnoreCase);
                if (added) ok++;
                lines.Add($"  [{(added ? "OK" : "!!")}] {ssid}{(added ? "" : " — " + msg)}");
                if (msg.Contains("wlansvc", StringComparison.OrdinalIgnoreCase) ||
                    msg.Contains("AutoConfig", StringComparison.OrdinalIgnoreCase))
                {
                    lines.Add("  This PC has no Wi-Fi adapter / WLAN service — nothing more to import.");
                    break;
                }
            }
            lines.Add($"  Imported {ok} of {files.Count} profile(s) for {(scope == "all" ? "all users" : "this user")}.");
            if (backup.LegacyWifiXml.Count > 0)
                lines.Add("  This backup holds PLAINTEXT Wi-Fi keys — use CLEAN UP SECRETS when you're done.");

            return new MigrationTaskResult
            {
                Status = ok == files.Count ? CheckStatus.Ok : ok > 0 ? CheckStatus.Warning : CheckStatus.Error,
                Text = string.Join("\n", lines)
            };
        }
        catch (VaultPasswordException ex)
        {
            return Result(CheckStatus.Error, "Wi-Fi profiles", ex.Message);
        }
        catch (Exception ex)
        {
            return Error("Wi-Fi profiles", ex);
        }
        finally
        {
            try { if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true); } catch { /* best effort */ }
        }
    }

    private static string ProfileName(string xmlPath)
    {
        try
        {
            var doc = XDocument.Load(xmlPath);
            return doc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "name")?.Value
                   ?? Path.GetFileNameWithoutExtension(xmlPath);
        }
        catch
        {
            return Path.GetFileNameWithoutExtension(xmlPath);
        }
    }

    // ---------------- mapped drives ----------------

    private static readonly Regex NetUseLine = new(
        @"^\s*net\s+use\s+([A-Za-z]):\s+""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Re-maps every drive in Reconnect-Mapped-Drives.bat. A share that needs a password can't
    /// be answered from here — those are listed so the tech can run the .bat interactively.
    /// </summary>
    public MigrationTaskResult ReconnectDrives(BackupContents backup)
    {
        try
        {
            if (backup.DrivesScript is null)
                return Result(CheckStatus.NotApplicable, "Mapped network drives", "This backup has no mapped drives.");

            var drives = File.ReadLines(backup.DrivesScript)
                .Select(l => NetUseLine.Match(l))
                .Where(m => m.Success)
                .Select(m => (Letter: m.Groups[1].Value.ToUpperInvariant(), Remote: m.Groups[2].Value))
                .ToList();
            if (drives.Count == 0)
                return Result(CheckStatus.NotApplicable, "Mapped network drives", "The reconnect script lists no drives.");

            var lines = new List<string> { "Mapped network drives" };
            int ok = 0, needsLogin = 0;
            foreach (var (letter, remote) in drives)
            {
                string? existing = CurrentMapping(letter);
                if (existing is not null && existing.Equals(remote, StringComparison.OrdinalIgnoreCase))
                {
                    ok++;
                    lines.Add($"  [OK] {letter}: already mapped to {remote}");
                    continue;
                }
                if (existing is not null)
                {
                    lines.Add($"  [!!] {letter}: is in use ({existing}) — skipped {remote}");
                    continue;
                }

                var o = ProcessRunner.Run("net", $"use {letter}: \"{remote}\" /persistent:yes", 30_000);
                if (o.Succeeded)
                {
                    ok++;
                    lines.Add($"  [OK] {letter}: -> {remote}");
                }
                else
                {
                    string msg = FirstLine(o.Combined);
                    bool login = o.TimedOut || Regex.IsMatch(o.Combined,
                        @"password|credential|access is denied|logon failure|error 86|error 1326|error 5\b", RegexOptions.IgnoreCase);
                    if (login) needsLogin++;
                    lines.Add($"  [!!] {letter}: -> {remote} — {(login ? "needs the user's sign-in" : msg)}");
                }
            }

            if (needsLogin > 0)
                lines.Add($"  For shares that need a sign-in, double-click:\n  {backup.DrivesScript}");

            return new MigrationTaskResult
            {
                Status = ok == drives.Count ? CheckStatus.Ok : CheckStatus.Warning,
                Text = string.Join("\n", lines)
            };
        }
        catch (Exception ex)
        {
            return Error("Mapped network drives", ex);
        }
    }

    private static string? CurrentMapping(string letter)
    {
        using var key = Registry.CurrentUser.OpenSubKey($@"Network\{letter}");
        return key?.GetValue("RemotePath") as string;
    }

    // ---------------- Outlook ----------------

    /// <summary>
    /// Copies signatures into %APPDATA%\Microsoft\Signatures (existing ones are kept) and .pst
    /// files into Documents\Outlook Files. .ost files are skipped — Outlook rebuilds them.
    /// </summary>
    public MigrationTaskResult RestoreOutlook(BackupContents backup, ProfilePaths paths)
    {
        try
        {
            if (backup.SignaturesDir is null && backup.PstFiles.Count == 0)
                return Result(CheckStatus.NotApplicable, "Outlook", "This backup has no Outlook signatures or .pst files.");

            var lines = new List<string> { "Outlook" };

            if (backup.SignaturesDir is not null)
            {
                string dest = Path.Combine(paths.RoamingAppData, "Microsoft", "Signatures");
                var (copied, skipped) = CopyTree(backup.SignaturesDir, dest, overwrite: false);
                lines.Add($"  Signatures: {copied} file(s) restored to {dest}" +
                          (skipped > 0 ? $" ({skipped} already existed, kept)" : ""));
                lines.Add("  New Outlook / Outlook on the web store signatures in the cloud — " +
                          "classic Outlook picks these up under File > Options > Mail > Signatures.");
            }

            if (backup.PstFiles.Count > 0)
            {
                string dest = Path.Combine(paths.ProfileRoot, "Documents", "Outlook Files");
                Directory.CreateDirectory(dest);
                foreach (var pst in backup.PstFiles)
                {
                    string target = Path.Combine(dest, Path.GetFileName(pst));
                    if (File.Exists(target))
                    {
                        lines.Add($"  {Path.GetFileName(pst)} already in {dest} — kept the existing file.");
                        continue;
                    }
                    File.Copy(pst, target);
                    lines.Add($"  {Path.GetFileName(pst)} ({Format.Bytes(new FileInfo(target).Length)}) -> {dest}");
                }
                lines.Add("  Attach in classic Outlook: File > Open & Export > Open Outlook Data File.");
            }

            return new MigrationTaskResult { Status = CheckStatus.Ok, Text = string.Join("\n", lines) };
        }
        catch (Exception ex)
        {
            return Error("Outlook", ex);
        }
    }

    // ---------------- Sticky Notes ----------------

    public MigrationTaskResult RestoreStickyNotes(BackupContents backup, ProfilePaths paths)
    {
        try
        {
            if (backup.StickyNotesDir is null)
                return Result(CheckStatus.NotApplicable, "Sticky Notes", "This backup has no Sticky Notes.");

            if (Process.GetProcessesByName("Microsoft.Notes").Length > 0)
                return Result(CheckStatus.Warning, "Sticky Notes", "Sticky Notes is open — close it completely, then try again.");

            string packages = Path.Combine(paths.LocalAppData, "Packages");
            string? pkg = Directory.Exists(packages)
                ? Directory.EnumerateDirectories(packages, "Microsoft.MicrosoftStickyNotes_*").FirstOrDefault()
                : null;
            if (pkg is null)
                return Result(CheckStatus.Warning, "Sticky Notes",
                    "Sticky Notes isn't set up for this user yet. Install/open it once from the Start menu, " +
                    "close it, then try again.");

            string localState = Path.Combine(pkg, "LocalState");
            Directory.CreateDirectory(localState);

            var lines = new List<string> { "Sticky Notes" };
            string current = Path.Combine(localState, "plum.sqlite");
            if (File.Exists(current))
            {
                string keep = current + $".before-restore-{DateTime.Now:yyyyMMdd-HHmm}";
                File.Copy(current, keep, overwrite: true);
                lines.Add($"  Kept this PC's notes as {Path.GetFileName(keep)}");
            }

            // Remove stale WAL/SHM so SQLite doesn't replay this PC's journal over the restored DB.
            foreach (var side in new[] { "plum.sqlite-wal", "plum.sqlite-shm" })
            {
                string p = Path.Combine(localState, side);
                if (File.Exists(p)) File.Delete(p);
            }

            foreach (var name in new[] { "plum.sqlite", "plum.sqlite-wal", "plum.sqlite-shm" })
            {
                string src = Path.Combine(backup.StickyNotesDir, name);
                if (!File.Exists(src)) continue;
                File.Copy(src, Path.Combine(localState, name), overwrite: true);
                lines.Add($"  Restored {name}");
            }
            lines.Add("  Open Sticky Notes to check. (Signed-in users also get notes back from the cloud.)");

            return new MigrationTaskResult { Status = CheckStatus.Ok, Text = string.Join("\n", lines) };
        }
        catch (Exception ex)
        {
            return Error("Sticky Notes", ex);
        }
    }

    // ---------------- secrets clean-up ----------------

    /// <summary>
    /// Deletes the encrypted vault and any plaintext Wi-Fi XML from the backup folder once
    /// everything is restored — and the matching .zip next to it is reported so the tech can
    /// decide about that too (we don't delete the user's archive on our own).
    /// </summary>
    public MigrationTaskResult CleanUpSecrets(BackupContents backup)
    {
        try
        {
            var lines = new List<string> { "Clean up secrets" };
            if (backup.VaultPath is not null && File.Exists(backup.VaultPath))
            {
                File.Delete(backup.VaultPath);
                lines.Add($"  Deleted {Path.GetFileName(backup.VaultPath)} (Wi-Fi keys + BitLocker key copy).");
            }
            int legacy = MigrationTasks.RemoveLegacyWifiXml(backup.Folder);
            if (legacy > 0) lines.Add($"  Deleted {legacy} plaintext Wi-Fi file(s).");

            if (lines.Count == 1)
                return Result(CheckStatus.Info, "Clean up secrets", "No secrets left in this backup folder.");

            string zip = backup.Folder.TrimEnd('\\', '/') + ".zip";
            if (File.Exists(zip))
                lines.Add($"  The archive {Path.GetFileName(zip)} still contains the encrypted vault — delete it when no longer needed.");

            return new MigrationTaskResult { Status = CheckStatus.Ok, Text = string.Join("\n", lines) };
        }
        catch (Exception ex)
        {
            return Error("Clean up secrets", ex);
        }
    }

    // ---------------- helpers ----------------

    private static (int Copied, int Skipped) CopyTree(string source, string dest, bool overwrite)
    {
        int copied = 0, skipped = 0;
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string d = Path.Combine(dest, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(d)!);
            if (!overwrite && File.Exists(d)) { skipped++; continue; }
            File.Copy(file, d, overwrite);
            copied++;
        }
        return (copied, skipped);
    }

    private static string FirstLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";

    private static MigrationTaskResult Result(CheckStatus status, string title, string message) =>
        new() { Status = status, Text = $"{title}\n  {message}" };

    private static MigrationTaskResult Error(string title, Exception ex) =>
        new() { Status = CheckStatus.Error, Text = $"{title}\n  Failed: {ex.Message}" };
}
