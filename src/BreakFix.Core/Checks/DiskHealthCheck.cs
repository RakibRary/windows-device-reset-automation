using System.Diagnostics;
using System.Text.Json;

namespace BreakFix.Core.Checks;

/// <summary>
/// Reports physical-disk SMART health (and SSD wear where available) via PowerShell's
/// <c>Get-PhysicalDisk</c> / <c>Get-StorageReliabilityCounter</c>. A failing drive is the
/// clearest go/no-go signal there is — you don't want to wipe onto (or trust data from)
/// a dying disk.
/// </summary>
public sealed class DiskHealthCheck : ICheck
{
    public string Id => "disk-health";
    public string Title => "Disk Health";

    public CheckResult Run(CheckContext context)
    {
        var result = new CheckResult { CheckId = Id, Title = Title };

        var disks = QueryDisks();
        if (disks is null)
        {
            result.Status = CheckStatus.Info;
            result.Headline = "SMART / disk health could not be read on this device.";
            return result;
        }
        if (disks.Count == 0)
        {
            result.Status = CheckStatus.Info;
            result.Headline = "No physical disks were reported.";
            return result;
        }

        int unhealthy = 0;
        int maxWear = 0;
        foreach (var d in disks)
        {
            if (!d.Health.Equals("Healthy", StringComparison.OrdinalIgnoreCase)) unhealthy++;
            if (d.Wear > maxWear) maxWear = d.Wear;
            string wear = d.Wear >= 0 ? $" · {d.Wear}% wear" : "";
            result.AddDetail(d.Name, $"{d.Media}, {d.Health}{wear}");
        }

        if (unhealthy > 0)
        {
            result.Status = CheckStatus.Warning;
            result.Headline = $"{unhealthy} disk(s) report a health warning — check SMART before trusting this device.";
            result.Recommendation = "Back up immediately; a failing drive can lose data during or after a wipe.";
        }
        else
        {
            result.Status = CheckStatus.Ok;
            result.Headline = maxWear > 0
                ? $"SMART status Healthy, {maxWear}% SSD wear."
                : "SMART status Healthy on all disks.";
        }

        return result;
    }

    private sealed record DiskInfo(string Name, string Media, string Health, int Wear);

    private static List<DiskInfo>? QueryDisks()
    {
        const string script =
            "$ErrorActionPreference='SilentlyContinue';" +
            "Get-PhysicalDisk | ForEach-Object {" +
            "  $rc = $_ | Get-StorageReliabilityCounter;" +
            "  [pscustomobject]@{ Name=[string]$_.FriendlyName; Media=[string]$_.MediaType;" +
            "                     Health=[string]$_.HealthStatus; Wear=$rc.Wear }" +
            "} | ConvertTo-Json -Compress";

        try
        {
            var psi = new ProcessStartInfo("powershell.exe",
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"" + script + "\"")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var p = Process.Start(psi);
            if (p is null) return null;

            string json = p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            if (!p.WaitForExit(15000))
            {
                try { p.Kill(true); } catch { /* best effort */ }
                return null;
            }

            return ParseDisks(json);
        }
        catch
        {
            return null;
        }
    }

    private static List<DiskInfo>? ParseDisks(string json)
    {
        json = json.Trim();
        if (json.Length == 0) return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var list = new List<DiskInfo>();

            void Add(JsonElement e)
            {
                string name = Str(e, "Name", "Disk");
                string media = Str(e, "Media", "Disk");
                string health = Str(e, "Health", "Unknown");
                int wear = e.TryGetProperty("Wear", out var w) && w.ValueKind == JsonValueKind.Number
                    ? w.GetInt32() : -1;
                list.Add(new DiskInfo(name, media, health, wear));
            }

            if (doc.RootElement.ValueKind == JsonValueKind.Array)
                foreach (var e in doc.RootElement.EnumerateArray()) Add(e);
            else
                Add(doc.RootElement);

            return list;
        }
        catch
        {
            return null;
        }
    }

    private static string Str(JsonElement e, string prop, string fallback) =>
        e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(v.GetString())
            ? v.GetString()!
            : fallback;
}
