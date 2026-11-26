namespace BreakFix.Core.Checks;

/// <summary>
/// Outcome of a single check. Ordered roughly by how much a technician needs to
/// act on it before wiping the machine.
/// </summary>
public enum CheckStatus
{
    /// <summary>Verified and healthy. Nothing to do before wiping.</summary>
    Ok,

    /// <summary>Informational only (sizes, counts, detected items). Not a blocker.</summary>
    Info,

    /// <summary>
    /// A technician should resolve this before wiping — e.g. sync is off, an account
    /// is not signed in, data is not protected. This is the state that saves data loss.
    /// </summary>
    Warning,

    /// <summary>The item was not found or does not apply to this machine.</summary>
    NotApplicable,

    /// <summary>The check itself failed to run (permissions, unexpected layout, etc.).</summary>
    Error
}
