using System.Security.Principal;
using Microsoft.Win32;

namespace BreakFix.Core.Infrastructure;

/// <summary>How this device is joined — decides where a BitLocker recovery key can be escrowed.</summary>
public enum JoinKind { Workgroup, Domain, Entra }

public static class DeviceJoin
{
    public static JoinKind Detect()
    {
        try
        {
            using var joinInfo = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\CloudDomainJoin\JoinInfo");
            if (joinInfo is not null && joinInfo.GetSubKeyNames().Length > 0)
                return JoinKind.Entra;
        }
        catch { /* fall through */ }

        return Environment.UserDomainName.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)
            ? JoinKind.Workgroup
            : JoinKind.Domain;
    }

    public static string Describe(JoinKind kind) => kind switch
    {
        JoinKind.Entra => "Microsoft Entra ID",
        JoinKind.Domain => "Active Directory",
        _ => "workgroup (no directory)"
    };

    public static bool IsElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }
}
