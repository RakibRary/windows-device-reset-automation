using BreakFix.Core.Infrastructure;

namespace BreakFix.Core.Checks;

/// <summary>
/// Reports BitLocker status for each volume AND whether its recovery key is actually backed
/// up somewhere off the machine (Entra ID, Active Directory or a Microsoft account).
///
/// A missing recovery key is what turns a motherboard swap, TPM reset or failed update into
/// permanent data loss, so an encrypted volume with no confirmed backup is a hard Warning.
/// Evidence comes from the BitLocker Management event log ("recovery information ... was
/// backed up successfully to ..."). That log rolls over, so "not found" means "not confirmed"
/// — the BACK UP BITLOCKER KEY task re-escrows the key and creates fresh evidence.
///
/// Reading status requires elevation; without it we say so plainly instead of failing.
/// </summary>
public sealed class BitLockerCheck : ICheck
{
    public string Id => "bitlocker";
    public string Title => "BitLocker encryption";

    public CheckResult Run(CheckContext context)
    {
        var result = new CheckResult { CheckId = Id, Title = Title };

        var status = BitLockerKeys.ReadStatus();
        if (!status.Ok)
        {
            result.Status = CheckStatus.Info;
            result.Headline = status.Error.Contains("denied", StringComparison.OrdinalIgnoreCase)
                ? "Run the tool as administrator to read BitLocker status and recovery-key backup."
                : "BitLocker status could not be read on this device.";
            if (!string.IsNullOrWhiteSpace(status.Error))
                result.AddDetail("Detail", status.Error.Trim());
            return result;
        }

        var volumes = status.Volumes;
        if (volumes.Count == 0)
        {
            result.Status = CheckStatus.Info;
            result.Headline = "No BitLocker-manageable volumes were reported.";
            return result;
        }

        var join = DeviceJoin.Detect();
        var escrowEvents = BitLockerKeys.ReadEscrowEvents();
        result.AddDetail("Device joined to", DeviceJoin.Describe(join));

        int encrypted = 0, unconfirmed = 0, noRecoveryKey = 0;
        foreach (var v in volumes)
        {
            string label = string.IsNullOrEmpty(v.Label) ? v.Drive : $"{v.Drive} ({v.Label})";
            result.AddDetail(label,
                $"{(v.ProtectionOn ? "Protected" : "Not protected")} · {v.Percentage} encrypted · {v.Conversion}");

            if (!v.IsEncrypted) continue;
            encrypted++;

            var ids = BitLockerKeys.GetRecoveryPasswordIds(v.Drive);
            if (ids.Count == 0)
            {
                noRecoveryKey++;
                result.AddDetail($"{v.Drive} recovery key", "NONE — no recovery password protector exists");
                continue;
            }

            result.AddDetail($"{v.Drive} key ID", string.Join(", ", ids));

            var escrow = BitLockerKeys.LatestEscrowFor(v.Drive, escrowEvents);
            if (escrow is not null)
            {
                string when = escrow.When == DateTime.MinValue ? "" : $" on {escrow.When:yyyy-MM-dd}";
                result.AddDetail($"{v.Drive} key backup", $"Backed up to {escrow.Target}{when}");
            }
            else
            {
                unconfirmed++;
                result.AddDetail($"{v.Drive} key backup", "NOT CONFIRMED — no backup found in the BitLocker event log");
            }
        }

        if (encrypted == 0)
        {
            result.Status = CheckStatus.Ok;
            result.Headline = "No volumes are encrypted — no recovery key needed.";
            return result;
        }

        if (unconfirmed == 0 && noRecoveryKey == 0)
        {
            result.Status = CheckStatus.Ok;
            result.Headline = $"{encrypted} encrypted volume(s); recovery key backup confirmed.";
            return result;
        }

        result.Status = CheckStatus.Warning;
        result.Headline = noRecoveryKey > 0
            ? $"RECOVERY KEY MISSING on {noRecoveryKey} encrypted volume(s) — data is at risk."
            : $"RECOVERY KEY BACKUP NOT CONFIRMED for {unconfirmed} encrypted volume(s).";

        result.Recommendation = join switch
        {
            JoinKind.Entra =>
                "Use BACKUP > BACK UP BITLOCKER KEY to push the key to Entra ID (or check Entra admin center > " +
                "Devices > this device > BitLocker keys) before servicing or wiping.",
            JoinKind.Domain =>
                "Use BACKUP > BACK UP BITLOCKER KEY to push the key to Active Directory (or check the computer " +
                "object's BitLocker Recovery tab) before servicing or wiping.",
            _ =>
                "This PC isn't joined to a directory. Check https://aka.ms/myrecoverykey signed in as the user's " +
                "Microsoft account, or use BACKUP > BACK UP BITLOCKER KEY to save it into the encrypted secrets vault."
        };
        if (noRecoveryKey > 0)
            result.Recommendation += " For a volume with no recovery key, add one first: " +
                                     "manage-bde -protectors -add C: -RecoveryPassword (as admin).";

        return result;
    }
}
