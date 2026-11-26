namespace BreakFix.Core.Checks;

/// <summary>A single labelled fact shown in the report (e.g. "Signed-in account" -> "jane@contoso.com").</summary>
public sealed record CheckDetail(string Label, string Value);

/// <summary>
/// The result of running one <see cref="ICheck"/>. Built up by the check and then
/// rendered by the report generator and printed to the console.
/// </summary>
public sealed class CheckResult
{
    public required string CheckId { get; init; }
    public required string Title { get; init; }

    /// <summary>Overall status. Defaults to <see cref="CheckStatus.Info"/> until the check sets it.</summary>
    public CheckStatus Status { get; set; } = CheckStatus.Info;

    /// <summary>One-line headline shown next to the status badge.</summary>
    public string Headline { get; set; } = string.Empty;

    /// <summary>Ordered supporting facts shown as a small table.</summary>
    public List<CheckDetail> Details { get; } = new();

    /// <summary>Optional call-to-action shown prominently when the status is a Warning.</summary>
    public string? Recommendation { get; set; }

    /// <summary>Fluent helper for adding a detail row.</summary>
    public CheckResult AddDetail(string label, string value)
    {
        Details.Add(new CheckDetail(label, value));
        return this;
    }
}
