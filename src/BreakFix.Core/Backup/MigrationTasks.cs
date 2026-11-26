using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using BreakFix.Core.Checks;
using BreakFix.Core.Infrastructure;
using BreakFix.Core.Security;
using Microsoft.Win32;

namespace BreakFix.Core.Backup;

/// <summary>A short, card-ready result for one migration task: a status plus display text.</summary>
public sealed class MigrationTaskResult
{
    public required CheckStatus Status { get; init; }
    public required string Text { get; init; }
}

/// <summary>
/// One-shot "grab this before we wipe the box" helpers a technician fires from the
/// BACKUP / FIX screen. Each drops artifacts into a single backup folder and returns a
/// short result the UI renders as an output card. With the exception of <see cref="CreateZip"/>
/// (which returns the archive path so the caller can copy it), these never throw — any
/// failure comes back as an <see cref="CheckStatus.Error"/> result so one bad task can't
/// take down the screen.
/// </summary>
public sealed class MigrationTasks
{
    // ---------------- Outlook signatures + PST/OST ----------------

    public MigrationTaskResult BackupOutlookSignatures(ProfilePaths paths, string backupFolder)
    {
        try
        {
            var lines = new List<string> { "Outlook signatures + data files" };
            string outlookDest = Path.Combine(backupFolder, "Outlook");

            // Signatures (%APPDATA%\Microsoft\Signatures) — the thing techs lose constantly.
            string sigSource = Path.Combine(paths.RoamingAppData, "Microsoft", "Signatures");
            bool haveSignatures = Directory.Exists(sigSource) &&
                                  Directory.EnumerateFileSystemEntries(sigSource).Any();
            if (haveSignatures)
            {
                var (files, bytes) = CopyDirectory(sigSource, Path.Combine(outlookDest, "Signatures"));
                lines.Add($"  Signatures : {files} file(s), {Format.Bytes(bytes)}");
            }
            else
            {
                lines.Add(@"  Signatures : none found (%APPDATA%\Microsoft\Signatures is empty).");
            }

            // PST/OST data files, copied alongside if present.
            var dataFiles = FindOutlookDataFiles(paths).ToList();
            bool haveData = false;
            if (dataFiles.Count > 0)
            {
                string dataDest = Path.Combine(outlookDest, "DataFiles");
                Directory.CreateDirectory(dataDest);
                foreach (var file in dataFiles)
                {
                    string ext = Path.GetExtension(file).TrimStart('.').ToUpperInvariant();
                    try
                    {
                        string dest = Path.Combine(dataDest, Path.GetFileName(file));
                        CopyShared(file, dest);
                        long size = new FileInfo(dest).Length;
                        haveData = true;
                        lines.Add($"  {ext,-4}       : {Path.GetFileName(file)} ({Format.Bytes(size)})");
                    }
                    catch (IOException)
                    {
                        // Almost always a sharing lock — Outlook has the file open.
                        lines.Add($"  {ext,-4}       : {Path.GetFileName(file)} — LOCKED, close Outlook and retry.");
                    }
                }
                lines.Add("  NOTE: .ost is a re-downloadable cache; .pst holds local-only mail. Both can be large.");
            }
            else
            {
                lines.Add("  Data files : no .pst/.ost found in the usual locations.");
            }

            return new MigrationTaskResult
            {
                Status = haveSignatures || haveData ? CheckStatus.Ok : CheckStatus.Warning,
                Text = string.Join("\n", lines)
            };
        }
        catch (Exception ex)
        {
            return Error("Outlook signatures", ex);
        }
    }

    private static IEnumerable<string> FindOutlookDataFiles(ProfilePaths paths)
    {
        string[] dirs =
        {
            Path.Combine(paths.LocalAppData, "Microsoft", "Outlook"),   // default OST/PST store
            Path.Combine(paths.ProfileRoot, "Documents", "Outlook Files") // user-created PSTs
        };

        foreach (var dir in dirs)
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                string ext = Path.GetExtension(file);
                if (ext.Equals(".pst", StringComparison.OrdinalIgnoreCase) ||
                    ext.Equals(".ost", StringComparison.OrdinalIgnoreCase))
                    yield return file;
            }
        }
    }

    // ---------------- Sticky Notes ----------------

    public MigrationTaskResult BackupStickyNotes(ProfilePaths paths, string backupFolder)
    {
        try
        {
            string packages = Path.Combine(paths.LocalAppData, "Packages");
            string? stickyDir = Directory.Exists(packages)
                ? Directory.EnumerateDirectories(packages, "Microsoft.MicrosoftStickyNotes_*").FirstOrDefault()
                : null;

            if (stickyDir is null)
                return new MigrationTaskResult
                {
                    Status = CheckStatus.NotApplicable,
                    Text = "Sticky Notes\n  Not installed for this user (no package folder found)."
                };

            string localState = Path.Combine(stickyDir, "LocalState");
            if (!File.Exists(Path.Combine(localState, "plum.sqlite")))
                return new MigrationTaskResult
                {
                    Status = CheckStatus.Warning,
                    Text = "Sticky Notes\n  No plum.sqlite database — the user has no saved notes."
                };

            string dest = Path.Combine(backupFolder, "StickyNotes");
            Directory.CreateDirectory(dest);

            var lines = new List<string> { "Sticky Notes" };
            // Copy the DB plus its WAL/SHM sidecars so the snapshot is consistent.
            foreach (var name in new[] { "plum.sqlite", "plum.sqlite-wal", "plum.sqlite-shm" })
            {
                string src = Path.Combine(localState, name);
                if (!File.Exists(src)) continue;
                string d = Path.Combine(dest, name);
                CopyShared(src, d);
                lines.Add($"  {name} ({Format.Bytes(new FileInfo(d).Length)})");
            }
            lines.Add($"  Saved to {dest}");

            return new MigrationTaskResult { Status = CheckStatus.Ok, Text = string.Join("\n", lines) };
        }
        catch (Exception ex)
        {
            return Error("Sticky Notes", ex);
        }
    }

    // ---------------- Wi-Fi profiles ----------------

    /// <summary>
    /// Exports every wireless profile (with its key when elevated) and stores the XML files
    /// ONLY inside the password-protected secrets vault — never as plaintext in the backup
    /// folder or zip. netsh writes to a private temp folder that is deleted straight after.
    /// Any plaintext WiFi\*.xml left by an older version of the tool is removed.
    /// </summary>
    public MigrationTaskResult ExportWifiProfiles(string backupFolder, string vaultPassword)
    {
        string temp = Path.Combine(Path.GetTempPath(), "bft-wifi-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(temp);
            ProcessRunner.Run("netsh", $"wlan export profile key=clear folder=\"{temp}\"", 30_000);

            var files = Directory.EnumerateFiles(temp, "*.xml").ToList();
            if (files.Count == 0)
                return new MigrationTaskResult
                {
                    Status = CheckStatus.Info,
                    Text = "Wi-Fi profiles\n  No wireless profiles found on this machine."
                };

            var entries = files.Select(f =>
                new KeyValuePair<string, byte[]>("wifi/" + Path.GetFileName(f), File.ReadAllBytes(f))).ToList();
            string vault = SecretVault.PathIn(backupFolder);
            SecretVault.Write(vault, vaultPassword, entries, replacePrefix: "wifi/");

            int removedLegacy = RemoveLegacyWifiXml(backupFolder);

            var lines = new List<string>
            {
                "Wi-Fi profiles",
                $"  Saved {files.Count} profile(s) into the encrypted vault:",
                $"  {vault}",
                DeviceJoin.IsElevated()
                    ? "  Passwords included — protected with your vault password (AES-256)."
                    : "  NOTE: not running as admin — saved keys may be blank. Re-run elevated to capture passwords."
            };
            if (removedLegacy > 0)
                lines.Add($"  Removed {removedLegacy} old plaintext Wi-Fi file(s) from the backup folder.");

            return new MigrationTaskResult { Status = CheckStatus.Ok, Text = string.Join("\n", lines) };
        }
        catch (VaultPasswordException ex)
        {
            return new MigrationTaskResult { Status = CheckStatus.Error, Text = $"Wi-Fi profiles\n  {ex.Message}" };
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

    /// <summary>Deletes plaintext Wi-Fi XML exports written by older versions (WiFi\*.xml).</summary>
    internal static int RemoveLegacyWifiXml(string backupFolder)
    {
        string dir = Path.Combine(backupFolder, "WiFi");
        if (!Directory.Exists(dir)) return 0;
        int removed = 0;
        foreach (var f in Directory.EnumerateFiles(dir, "*.xml"))
            try { File.Delete(f); removed++; } catch { /* best effort */ }
        try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch { }
        return removed;
    }

    // ---------------- BitLocker recovery key ----------------

    /// <summary>
    /// Makes sure every encrypted volume's recovery key exists somewhere other than this disk:
    /// pushes it to Entra ID / Active Directory when the PC is joined, and (when a vault
    /// password is given) also saves the recovery password text into the encrypted vault so it
    /// travels with the backup. Needs administrator rights.
    /// </summary>
    public MigrationTaskResult BackupBitLockerKeys(string backupFolder, string? vaultPassword)
    {
        try
        {
            if (!DeviceJoin.IsElevated())
                return new MigrationTaskResult
                {
                    Status = CheckStatus.Warning,
                    Text = "BitLocker recovery key\n  Needs administrator rights — close the app and choose " +
                           "\"Run as administrator\", then try again."
                };

            var status = BitLockerKeys.ReadStatus();
            if (!status.Ok)
                return new MigrationTaskResult
                {
                    Status = CheckStatus.Warning,
                    Text = $"BitLocker recovery key\n  Could not read BitLocker status: {status.Error}"
                };

            var encrypted = status.Volumes.Where(v => v.IsEncrypted).ToList();
            if (encrypted.Count == 0)
                return new MigrationTaskResult
                {
                    Status = CheckStatus.Ok,
                    Text = "BitLocker recovery key\n  No encrypted volumes — nothing to back up."
                };

            var join = DeviceJoin.Detect();
            var lines = new List<string> { "BitLocker recovery key", $"  Device joined to: {DeviceJoin.Describe(join)}" };
            var vaultEntries = new List<KeyValuePair<string, byte[]>>();
            bool allSafe = true;

            foreach (var v in encrypted)
            {
                string raw = BitLockerKeys.GetRecoveryProtectorText(v.Drive);
                var ids = BitLockerKeys.ParseProtectorIds(raw);
                if (ids.Count == 0)
                {
                    allSafe = false;
                    lines.Add($"  {v.Drive} NO recovery password protector. Add one (as admin):");
                    lines.Add($"       manage-bde -protectors -add {v.Drive} -RecoveryPassword");
                    continue;
                }

                bool escrowed = false;
                if (join != JoinKind.Workgroup)
                {
                    foreach (var id in ids)
                    {
                        var (ok, message) = BitLockerKeys.EscrowToDirectory(v.Drive, id, join);
                        escrowed |= ok;
                        lines.Add($"  {v.Drive} {id}: {(ok ? "OK — " : "FAILED — ")}{message}");
                    }
                }

                if (vaultPassword is not null)
                {
                    string name = $"bitlocker/{Sanitize(Environment.MachineName)}_{v.Drive.TrimEnd(':')}_RecoveryKey.txt";
                    string body = $"BitLocker recovery key — {Environment.MachineName} {v.Drive}\r\n" +
                                  $"Saved {DateTime.Now:yyyy-MM-dd HH:mm} by PC Deployment Toolkit\r\n\r\n" + raw;
                    vaultEntries.Add(new(name, Encoding.UTF8.GetBytes(body)));
                    lines.Add($"  {v.Drive} recovery password saved into the encrypted vault.");
                }

                if (!escrowed && vaultPassword is null) allSafe = false;
            }

            if (vaultEntries.Count > 0)
                SecretVault.Write(SecretVault.PathIn(backupFolder), vaultPassword!, vaultEntries, replacePrefix: "bitlocker/");

            if (join == JoinKind.Workgroup)
                lines.Add("  Not joined to Entra/AD — also confirm it at https://aka.ms/myrecoverykey (user's Microsoft account).");
            lines.Add("  Re-run [ RUN SCAN ] to confirm the BitLocker module now shows the backup.");

            return new MigrationTaskResult
            {
                Status = allSafe ? CheckStatus.Ok : CheckStatus.Warning,
                Text = string.Join("\n", lines)
            };
        }
        catch (VaultPasswordException ex)
        {
            return new MigrationTaskResult { Status = CheckStatus.Error, Text = $"BitLocker recovery key\n  {ex.Message}" };
        }
        catch (Exception ex)
        {
            return Error("BitLocker recovery key", ex);
        }
    }

    private static string Sanitize(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name;
    }

    // ---------------- Mapped drives + reconnect script ----------------

    public MigrationTaskResult SaveMappedDrives(string backupFolder)
    {
        try
        {
            var drives = ReadMappedDrives();
            var lines = new List<string> { "Mapped network drives" };

            if (drives.Count == 0)
                return new MigrationTaskResult
                {
                    Status = CheckStatus.Info,
                    Text = "Mapped network drives\n  None found (HKCU\\Network is empty)."
                };

            var bat = new StringBuilder();
            bat.AppendLine("@echo off");
            bat.AppendLine("REM Reconnect mapped drives - generated by PC Deployment Toolkit");
            bat.AppendLine($"REM {DateTime.Now:yyyy-MM-dd HH:mm}");
            bat.AppendLine();
            foreach (var (letter, remote) in drives)
            {
                lines.Add($"  {letter}:  ->  {remote}");
                bat.AppendLine($"net use {letter}: \"{remote}\" /persistent:yes");
            }
            bat.AppendLine();
            bat.AppendLine("echo Done. Windows will prompt for credentials if a share needs them.");
            bat.AppendLine("pause");

            Directory.CreateDirectory(backupFolder);
            string script = Path.Combine(backupFolder, "Reconnect-Mapped-Drives.bat");
            File.WriteAllText(script, bat.ToString());

            lines.Add($"  Script: {script}");
            lines.Add("  Run it on the new machine (as the user) to remap these drives.");

            return new MigrationTaskResult { Status = CheckStatus.Ok, Text = string.Join("\n", lines) };
        }
        catch (Exception ex)
        {
            return Error("Mapped network drives", ex);
        }
    }

    /// <summary>Reads persistent mapped drives from HKCU\Network\&lt;letter&gt; (survives disconnects).</summary>
    private static List<(string Letter, string Remote)> ReadMappedDrives()
    {
        var list = new List<(string, string)>();
        using var network = Registry.CurrentUser.OpenSubKey("Network");
        if (network is null) return list;

        foreach (var letter in network.GetSubKeyNames())
        {
            using var key = network.OpenSubKey(letter);
            if (key?.GetValue("RemotePath") is string remote && !string.IsNullOrWhiteSpace(remote))
                list.Add((letter.ToUpperInvariant(), remote));
        }
        return list;
    }

    // ---------------- ZIP ----------------

    /// <summary>Zips <paramref name="folder"/> next to itself and returns the archive path.
    /// Throws if the folder is missing or empty (the caller shows the message).</summary>
    public string CreateZip(string folder)
    {
        if (!Directory.Exists(folder) || !Directory.EnumerateFileSystemEntries(folder).Any())
            throw new InvalidOperationException("The backup folder is empty — run some backup tasks first.");

        // Never ship plaintext Wi-Fi keys, and make sure the installed-apps list (saved by the
        // scan next to the backup folder) travels with it for the restore checklist.
        RemoveLegacyWifiXml(folder);
        IncludeAppList(folder);

        string zipPath = folder.TrimEnd('\\', '/') + ".zip";
        if (File.Exists(zipPath)) File.Delete(zipPath);
        ZipFile.CreateFromDirectory(folder, zipPath, CompressionLevel.Optimal, includeBaseDirectory: true);
        return zipPath;
    }

    /// <summary>
    /// Copies the newest InstalledApps_&lt;this PC&gt;_*.csv (written by the scan to the folder that
    /// holds the backup folder, normally the Desktop) into the backup folder, if it isn't there yet.
    /// </summary>
    public static void IncludeAppList(string backupFolder)
    {
        try
        {
            string? parent = Path.GetDirectoryName(backupFolder.TrimEnd('\\', '/'));
            if (parent is null || !Directory.Exists(parent)) return;
            var newest = new DirectoryInfo(parent)
                .EnumerateFiles($"InstalledApps_{Sanitize(Environment.MachineName)}_*.csv")
                .OrderByDescending(f => f.LastWriteTime)
                .FirstOrDefault();
            if (newest is null) return;
            string dest = Path.Combine(backupFolder, newest.Name);
            if (!File.Exists(dest)) newest.CopyTo(dest);
        }
        catch { /* best effort — the restore checklist also looks next to the folder */ }
    }

    // ---------------- Autopilot config ----------------

    /// <summary>Windows Autopilot (for existing devices) reads its config from here.</summary>
    public static string AutopilotFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Provisioning", "Autopilot");

    /// <summary>The exact file name Autopilot expects — the source is always renamed to this.</summary>
    public const string AutopilotFileName = "AutopilotConfigurationFile.json";

    /// <summary>
    /// Validates a JSON file and copies it into the Autopilot folder as
    /// AutopilotConfigurationFile.json. Because that folder lives under C:\Windows, a direct
    /// write needs admin — if it's denied, this retries through an elevated helper (UAC prompt)
    /// so the whole app doesn't have to run elevated.
    /// </summary>
    public MigrationTaskResult InsertAutopilotConfig(string sourceJsonPath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(sourceJsonPath) || !File.Exists(sourceJsonPath))
                return new MigrationTaskResult
                {
                    Status = CheckStatus.Warning,
                    Text = "Autopilot config\n  No file chosen, or it no longer exists."
                };

            // Reject anything that isn't valid JSON before touching the Windows folder.
            try
            {
                using var _ = JsonDocument.Parse(File.ReadAllText(sourceJsonPath));
            }
            catch (JsonException)
            {
                return new MigrationTaskResult
                {
                    Status = CheckStatus.Warning,
                    Text = "Autopilot config\n  That file is not valid JSON — pick the AutopilotConfigurationFile.json export."
                };
            }

            string dest = Path.Combine(AutopilotFolder, AutopilotFileName);

            try
            {
                Directory.CreateDirectory(AutopilotFolder);
                File.Copy(sourceJsonPath, dest, overwrite: true);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                // Needs admin to write under C:\Windows — do it via an elevated helper.
                // Note: we trust the helper's exit code, NOT File.Exists(dest) — a standard
                // user can't even read the Autopilot folder, so File.Exists would wrongly
                // report "missing" after a successful elevated copy.
                if (!ElevatedCopy(sourceJsonPath))
                    return new MigrationTaskResult
                    {
                        Status = CheckStatus.Error,
                        Text = $"Autopilot config\n  Not written to {AutopilotFolder}.\n" +
                               "  Approve the Windows administrator (UAC) prompt to save here."
                    };

                return new MigrationTaskResult
                {
                    Status = CheckStatus.Ok,
                    Text = $"Autopilot config inserted (elevated)\n  {dest}"
                };
            }

            return new MigrationTaskResult
            {
                Status = CheckStatus.Ok,
                Text = $"Autopilot config inserted\n  {dest}"
            };
        }
        catch (Exception ex)
        {
            return Error("Autopilot config", ex);
        }
    }

    /// <summary>
    /// Re-launches this same executable elevated (a UAC prompt) with a copy-only argument,
    /// so the privileged write runs as our own clean code rather than a shell command. The
    /// UI handles <c>--autopilot-copy &lt;source&gt;</c> and exits without showing a window.
    /// Returns false if the user declines the prompt or the copy fails.
    /// </summary>
    private static bool ElevatedCopy(string source)
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return false;

        var psi = new ProcessStartInfo(exe, $"--autopilot-copy \"{source}\"")
        {
            UseShellExecute = true, // required for the runas verb
            Verb = "runas"
        };
        try
        {
            using var p = Process.Start(psi);
            if (p is null) return false;
            if (!p.WaitForExit(60_000)) return false; // still running -> treat as failure
            return p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false; // user declined the UAC prompt
        }
    }

    // ---------------- browser passwords ----------------

    /// <summary>
    /// Opens each installed browser directly on its password-export page. We deliberately do
    /// NOT decrypt/dump saved passwords ourselves — that's the technique credential-stealing
    /// malware uses, it leaves plaintext passwords sitting in the backup, and modern Chrome/Edge
    /// app-bound encryption breaks it anyway. Instead the user runs the browser's own Export
    /// (gated by Windows Hello) and saves the CSV into the backup folder — the secure path.
    /// </summary>
    public MigrationTaskResult OpenBrowserPasswordManagers(string backupFolder)
    {
        var opened = new List<string>();
        TryOpenBrowser("chrome.exe", "chrome://password-manager/passwords", "Chrome", opened);
        TryOpenBrowser("msedge.exe", "edge://password-manager/passwords", "Edge", opened);
        TryOpenBrowser("firefox.exe", "about:logins", "Firefox", opened);

        if (opened.Count == 0)
            return new MigrationTaskResult
            {
                Status = CheckStatus.Info,
                Text = "Browser passwords\n  No supported browser found to open a password export page."
            };

        return new MigrationTaskResult
        {
            Status = CheckStatus.Info,
            Text = "Browser passwords — opened the password manager in " + string.Join(", ", opened) + ".\n" +
                   "  In each browser choose \"Export passwords\" (verify with Windows Hello), then save the\n" +
                   $"  CSV into your backup folder:\n  {backupFolder}\n" +
                   "  (Or sign into browser sync so passwords follow the account to the new machine.)"
        };
    }

    private static void TryOpenBrowser(string exeKey, string url, string name, List<string> opened)
    {
        string? exe = FindAppPath(exeKey);
        if (exe is null) return;
        try
        {
            Process.Start(new ProcessStartInfo(exe, url) { UseShellExecute = false });
            opened.Add(name);
        }
        catch
        {
            /* browser present but wouldn't launch — skip */
        }
    }

    /// <summary>Resolves a browser's exe via the Windows "App Paths" registry key.</summary>
    private static string? FindAppPath(string exe)
    {
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            using var key = hive.OpenSubKey(
                $@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exe}");
            if (key?.GetValue(null) is string path && File.Exists(path))
                return path;
        }
        return null;
    }

    // ---------------- shared helpers ----------------

    private static (int Files, long Bytes) CopyDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        int files = 0;
        long bytes = 0;
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string d = Path.Combine(dest, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(d)!);
            CopyShared(file, d);
            files++;
            bytes += new FileInfo(d).Length;
        }
        return (files, bytes);
    }

    /// <summary>Copies with shared read so it works while the source app has the file open.</summary>
    private static void CopyShared(string source, string dest)
    {
        using var input = new FileStream(
            source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var output = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None);
        input.CopyTo(output);
    }

    private static MigrationTaskResult Error(string title, Exception ex) =>
        new() { Status = CheckStatus.Error, Text = $"{title}\n  Failed: {ex.Message}" };
}
