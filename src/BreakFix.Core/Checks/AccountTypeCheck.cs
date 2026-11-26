using Microsoft.Win32;

namespace BreakFix.Core.Checks;

/// <summary>
/// Best-effort detection of how the machine/account is joined, which changes the
/// migration approach (e.g. an Entra-joined device may re-provision automatically).
/// Detection is heuristic and reported as informational.
/// </summary>
public sealed class AccountTypeCheck : ICheck
{
    public string Id => "account-type";
    public string Title => "Windows account / join type";

    public CheckResult Run(CheckContext context)
    {
        var result = new CheckResult { CheckId = Id, Title = Title };

        string machine = Environment.MachineName;
        string domain = Environment.UserDomainName;

        // Entra (Azure AD) joined devices have a JoinInfo key under CloudDomainJoin.
        bool entraJoined = false;
        using (var joinInfo = Registry.LocalMachine.OpenSubKey(
                   @"SYSTEM\CurrentControlSet\Control\CloudDomainJoin\JoinInfo"))
        {
            entraJoined = joinInfo is not null && joinInfo.GetSubKeyNames().Length > 0;
        }

        bool domainJoined = !domain.Equals(machine, StringComparison.OrdinalIgnoreCase);

        string joinType = (entraJoined, domainJoined) switch
        {
            (true, _) => "Microsoft Entra (Azure AD) joined",
            (false, true) => $"On-premises domain joined ({domain})",
            _ => "Workgroup — local or Microsoft account"
        };

        result.AddDetail("Machine name", machine)
              .AddDetail("User", $@"{domain}\{context.UserName}")
              .AddDetail("Join type", joinType);

        result.Status = CheckStatus.Info;
        result.Headline = joinType;

        if (!entraJoined && !domainJoined)
            result.Headline += " (local vs Microsoft account can't be told apart reliably — confirm in Settings).";

        return result;
    }
}
