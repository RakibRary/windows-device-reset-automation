using BreakFix.Core.Infrastructure;

namespace BreakFix.Core.Checks;

/// <summary>
/// Everything a check needs to run: which profile to inspect, who the user is,
/// where the backup will be written (used for the disk-space check), and a logger.
/// </summary>
public sealed class CheckContext
{
    public required ProfilePaths Paths { get; init; }
    public required string UserName { get; init; }

    /// <summary>
    /// Root folder where the backup will be created (normally the Desktop). Used to
    /// pick which drive the disk-space check should measure.
    /// </summary>
    public required string DestinationRoot { get; init; }

    /// <summary>Simple progress logger. No-op by default.</summary>
    public Action<string> Log { get; init; } = _ => { };
}
