using System.Globalization;
using System.Text.RegularExpressions;
using BreakFix.Core.Infrastructure;

namespace BreakFix.Core.Checks;

/// <summary>One volume as reported by <c>manage-bde -status</c>.</summary>
public sealed record BitLockerVolume(
    string Drive, string Label, string Protection, string Conversion, string Percentage)
{
    public bool ProtectionOn => Protection.Contains("On", StringComparison.OrdinalIgnoreCase);

    /// <summary>Encrypted (or encrypting) even if protection is suspended — the key still matters.</summary>
    public bool IsEncrypted =>
        !Conversion.Contains("Fully Decrypted", StringComparison.OrdinalIgnoreCase) &&
        !Conversion.Equals("Unknown", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A "recovery information was backed up" (or failed) entry from the BitLocker event log.</summary>
public sealed record EscrowEvent(DateTime When, string Volume, string Target, bool Success);

/// <summary>
/// BitLocker plumbing shared by the scan check and the "back up recovery key" task:
/// volume status, recovery-password protectors, and evidence that the recovery key was
/// escrowed to Entra ID / Active Directory / a Microsoft account. All parsing expects the
/// English output of manage-bde and the English event messages.
/// </summary>
public static class BitLockerKeys
{
    private const string ManagementLog = "Microsoft-Windows-BitLocker/BitLocker Management";

    // ---------------- volumes ----------------

    public sealed record StatusRead(bool Ok, List<BitLockerVolume> Volumes, string Error);

    public static StatusRead ReadStatus()
    {
        try
        {
            var o = ProcessRunner.Run("manage-bde.exe", "-status", 20_000);
            if (o.TimedOut) return new(false, new(), "manage-bde timed out.");
            if (IsAccessDenied(o.Combined))
                return new(false, new(), "Access is denied (administrator rights required).");
            if (o.ExitCode != 0 && string.IsNullOrWhiteSpace(o.StdOut))
                return new(false, new(), string.IsNullOrWhiteSpace(o.StdErr)
                    ? $"manage-bde exited with code {o.ExitCode}." : o.StdErr.Trim());
            return new(true, ParseVolumes(o.StdOut), "");
        }
        catch (Exception ex)
        {
            return new(false, new(), ex.Message);
        }
    }

    private static bool IsAccessDenied(string text) =>
        text.Contains("Access is denied", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("must be an administrator", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("requires elevation", StringComparison.OrdinalIgnoreCase);

    /// <summary>Parses the per-volume blocks of English <c>manage-bde -status</c> output.</summary>
    internal static List<BitLockerVolume> ParseVolumes(string output)
    {
        var list = new List<BitLockerVolume>();
        string? drive = null;
        string label = "", protection = "Unknown", conversion = "Unknown", percentage = "?";

        void Flush()
        {
            if (drive is not null)
                list.Add(new BitLockerVolume(drive, label, protection, conversion, percentage));
            drive = null;
            label = "";
            protection = "Unknown";
            conversion = "Unknown";
            percentage = "?";
        }

        foreach (var raw in output.Split('\n'))
        {
            string line = raw.Trim();

            if (line.StartsWith("Volume ", StringComparison.OrdinalIgnoreCase))
            {
                Flush();
                string rest = line["Volume ".Length..].Trim(); // e.g. "C: [OSDisk]"
                int sp = rest.IndexOf(' ');
                drive = sp > 0 ? rest[..sp] : rest;
                int lb = rest.IndexOf('[');
                int rb = rest.IndexOf(']');
                label = (lb >= 0 && rb > lb) ? rest[(lb + 1)..rb] : "";
            }
            else if (line.StartsWith("Protection Status:", StringComparison.OrdinalIgnoreCase))
                protection = After(line);
            else if (line.StartsWith("Conversion Status:", StringComparison.OrdinalIgnoreCase))
                conversion = After(line);
            else if (line.StartsWith("Percentage Encrypted:", StringComparison.OrdinalIgnoreCase))
                percentage = After(line);
        }
        Flush();
        return list;

        static string After(string line)
        {
            int i = line.IndexOf(':');
            return i >= 0 ? line[(i + 1)..].Trim() : line.Trim();
        }
    }

    // ---------------- recovery-password protectors ----------------

    private static readonly Regex IdLine = new(@"ID:\s*(\{[0-9A-Fa-f\-]{36}\})", RegexOptions.Compiled);

    /// <summary>
    /// The raw <c>manage-bde -protectors -get X: -Type RecoveryPassword</c> output, which
    /// includes the 48-digit recovery password(s). Sensitive — only ever stored in the vault.
    /// </summary>
    public static string GetRecoveryProtectorText(string drive)
    {
        var o = ProcessRunner.Run("manage-bde.exe", $"-protectors -get {drive} -Type RecoveryPassword", 20_000);
        return o.StdOut;
    }

    /// <summary>IDs of the volume's numerical-password (recovery key) protectors; empty if none.</summary>
    public static List<string> GetRecoveryPasswordIds(string drive) =>
        ParseProtectorIds(GetRecoveryProtectorText(drive));

    internal static List<string> ParseProtectorIds(string output) =>
        IdLine.Matches(output).Select(m => m.Groups[1].Value.ToUpperInvariant()).Distinct().ToList();

    // ---------------- escrow evidence (event log) ----------------

    private static readonly Regex SuccessMsg = new(
        @"recovery information for volume\s+(?<vol>[A-Za-z]:)?.*?was backed up successfully to\s+(?<target>.+?)\.?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex FailMsg = new(
        @"(failed to back up|could not be backed up|backup .*failed).*?(volume\s+(?<vol>[A-Za-z]:))?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Reads the BitLocker Management event log for "recovery information ... was backed up
    /// successfully to ..." entries (newest first). Empty if the log can't be read. Note the log
    /// rolls over, so an old escrow may no longer be listed.
    /// </summary>
    public static List<EscrowEvent> ReadEscrowEvents()
    {
        try
        {
            var o = ProcessRunner.Run("wevtutil.exe", $"qe \"{ManagementLog}\" /rd:true /f:text /c:500", 20_000);
            return o.TimedOut ? new() : ParseEscrowEvents(o.StdOut);
        }
        catch
        {
            return new();
        }
    }

    /// <summary>Parses <c>wevtutil qe /f:text</c> output into escrow events.</summary>
    internal static List<EscrowEvent> ParseEscrowEvents(string text)
    {
        var events = new List<EscrowEvent>();
        foreach (var block in Regex.Split(text, @"^Event\[\d+\]:", RegexOptions.Multiline))
        {
            if (string.IsNullOrWhiteSpace(block)) continue;

            DateTime when = DateTime.MinValue;
            var dateMatch = Regex.Match(block, @"^\s*Date:\s*(\S+)", RegexOptions.Multiline);
            if (dateMatch.Success)
                DateTime.TryParse(dateMatch.Groups[1].Value, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeLocal, out when);

            int d = block.IndexOf("Description:", StringComparison.OrdinalIgnoreCase);
            if (d < 0) continue;
            string description = Regex.Replace(block[(d + "Description:".Length)..], @"\s+", " ").Trim();

            var ok = SuccessMsg.Match(description);
            if (ok.Success)
            {
                events.Add(new EscrowEvent(when, ok.Groups["vol"].Value.ToUpperInvariant(),
                    FriendlyTarget(ok.Groups["target"].Value), Success: true));
                continue;
            }

            var fail = FailMsg.Match(description);
            if (fail.Success && description.Contains("recovery", StringComparison.OrdinalIgnoreCase))
                events.Add(new EscrowEvent(when, fail.Groups["vol"].Value.ToUpperInvariant(),
                    "", Success: false));
        }
        return events.OrderByDescending(e => e.When).ToList();
    }

    internal static string FriendlyTarget(string raw)
    {
        string t = raw.Trim().TrimEnd('.');
        if (t.StartsWith("your ", StringComparison.OrdinalIgnoreCase)) t = t[5..];
        if (t.Contains("Azure AD", StringComparison.OrdinalIgnoreCase) ||
            t.Contains("Azure Active Directory", StringComparison.OrdinalIgnoreCase) ||
            t.Contains("Entra", StringComparison.OrdinalIgnoreCase))
            return "Microsoft Entra ID";
        if (t.Contains("Active Directory", StringComparison.OrdinalIgnoreCase))
            return "Active Directory";
        if (t.Contains("Microsoft account", StringComparison.OrdinalIgnoreCase))
            return "Microsoft account";
        return t;
    }

    /// <summary>The newest successful escrow for a drive (an event without a drive letter counts for C:).</summary>
    public static EscrowEvent? LatestEscrowFor(string drive, IEnumerable<EscrowEvent> events) =>
        events.Where(e => e.Success &&
                          (e.Volume.Equals(drive, StringComparison.OrdinalIgnoreCase) ||
                           (e.Volume.Length == 0 && drive.Equals("C:", StringComparison.OrdinalIgnoreCase))))
              .OrderByDescending(e => e.When)
              .FirstOrDefault();

    // ---------------- escrow action ----------------

    /// <summary>Pushes one recovery-password protector to the directory this device is joined to.</summary>
    public static (bool Ok, string Message) EscrowToDirectory(string drive, string protectorId, JoinKind join)
    {
        ProcessRunner.Output o = join switch
        {
            JoinKind.Entra => ProcessRunner.Run("powershell.exe",
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command " +
                $"\"BackupToAAD-BitLockerKeyProtector -MountPoint '{drive}' -KeyProtectorId '{protectorId}' -ErrorAction Stop | Out-Null; 'OK'\"",
                60_000),
            JoinKind.Domain => ProcessRunner.Run("manage-bde.exe",
                $"-protectors -adbackup {drive} -id {protectorId}", 60_000),
            _ => throw new InvalidOperationException("Not joined to a directory.")
        };

        bool ok = o.Succeeded && !o.Combined.Contains("ERROR", StringComparison.OrdinalIgnoreCase);
        string firstLine = o.Combined.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(l => l.Contains("error", StringComparison.OrdinalIgnoreCase)) ?? o.Combined;
        return (ok, ok ? $"backed up to {DeviceJoin.Describe(join)}" : Trim(firstLine, 160));
    }

    private static string Trim(string s, int max) =>
        s.Length <= max ? s : s[..max] + "...";
}
