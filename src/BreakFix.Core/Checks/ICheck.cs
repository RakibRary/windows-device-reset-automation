namespace BreakFix.Core.Checks;

/// <summary>
/// A single pre-wipe check. Implementations should never throw — the engine
/// catches exceptions and converts them to an <see cref="CheckStatus.Error"/>
/// result — but they should be defensive and return a meaningful result even
/// when data is missing.
///
/// To add a new check: implement this interface and register it in
/// <see cref="ScanEngine.CreateDefault"/>.
/// </summary>
public interface ICheck
{
    /// <summary>Stable, kebab-case identifier (e.g. "onedrive").</summary>
    string Id { get; }

    /// <summary>Human-readable title shown in the report.</summary>
    string Title { get; }

    CheckResult Run(CheckContext context);
}
