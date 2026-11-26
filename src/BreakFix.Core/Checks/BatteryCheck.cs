using System.Runtime.InteropServices;

namespace BreakFix.Core.Checks;

/// <summary>
/// Reports the machine's power source and battery charge via the Win32
/// <c>GetSystemPowerStatus</c> API. A laptop that's low and unplugged is a go/no-go
/// concern before a long wipe/image, since losing power mid-operation can brick a device.
/// Desktops (no battery) simply report as running on AC.
/// </summary>
public sealed class BatteryCheck : ICheck
{
    public string Id => "battery";
    public string Title => "Battery / Power";

    public CheckResult Run(CheckContext context)
    {
        var result = new CheckResult { CheckId = Id, Title = Title };

        if (!GetSystemPowerStatus(out var s))
        {
            result.Status = CheckStatus.Info;
            result.Headline = "Power status could not be read on this device.";
            return result;
        }

        bool noBattery = (s.BatteryFlag & 128) != 0;
        bool onAc = s.ACLineStatus == 1;
        int pct = s.BatteryLifePercent <= 100 ? s.BatteryLifePercent : -1;

        result.AddDetail("Power source", onAc ? "AC power" : "Battery");

        if (noBattery)
        {
            result.AddDetail("Battery", "None (desktop)");
            result.Status = CheckStatus.Ok;
            result.Headline = "On AC power, no battery (desktop).";
            return result;
        }

        bool charging = (s.BatteryFlag & 8) != 0;
        if (pct >= 0) result.AddDetail("Charge", $"{pct}%");
        result.AddDetail("State", charging ? "Charging" : onAc ? "Full / not charging" : "Discharging");

        if (!onAc && pct >= 0 && pct < 40)
        {
            result.Status = CheckStatus.Warning;
            result.Headline = $"On battery at {pct}% — plug in before a long wipe.";
            result.Recommendation = "Connect the charger so the device can't lose power mid-operation.";
        }
        else if (onAc)
        {
            result.Status = CheckStatus.Ok;
            result.Headline = pct >= 0 ? $"{pct}% charge, on AC power." : "On AC power.";
        }
        else
        {
            result.Status = CheckStatus.Ok;
            result.Headline = $"{pct}% charge, on battery.";
        }

        return result;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }
}
