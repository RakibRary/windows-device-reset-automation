using BreakFix.Core.Infrastructure;

namespace BreakFix.Core.Checks;

/// <summary>
/// Reports free/total space on the drive that will hold the backup, and warns if
/// it is running low. A future version can compare free space against the measured
/// size of the folders selected for backup.
/// </summary>
public sealed class DiskSpaceCheck : ICheck
{
    // Warn if the destination drive has less than this much free space.
    private const long WarnThresholdBytes = 10L * 1024 * 1024 * 1024; // 10 GB

    public string Id => "disk-space";
    public string Title => "Available disk space";

    public CheckResult Run(CheckContext context)
    {
        var result = new CheckResult { CheckId = Id, Title = Title };

        var root = Path.GetPathRoot(context.DestinationRoot);
        if (string.IsNullOrEmpty(root))
        {
            result.Status = CheckStatus.Error;
            result.Headline = "Could not determine the destination drive.";
            return result;
        }

        var drive = new DriveInfo(root);
        if (!drive.IsReady)
        {
            result.Status = CheckStatus.Error;
            result.Headline = $"Drive {drive.Name} is not ready.";
            return result;
        }

        long free = drive.AvailableFreeSpace;
        long total = drive.TotalSize;
        long used = total - free;

        result.AddDetail("Destination drive", drive.Name)
              .AddDetail("Total size", Format.Bytes(total))
              .AddDetail("Used", Format.Bytes(used))
              .AddDetail("Free", Format.Bytes(free))
              .AddDetail("File system", drive.DriveFormat);

        if (free < WarnThresholdBytes)
        {
            result.Status = CheckStatus.Warning;
            result.Headline = $"Only {Format.Bytes(free)} free on {drive.Name} — may not fit a full backup.";
            result.Recommendation =
                "Free up space or point the backup at an external / network drive before running the collection.";
        }
        else
        {
            result.Status = CheckStatus.Ok;
            result.Headline = $"{Format.Bytes(free)} free on {drive.Name}.";
        }

        return result;
    }
}
