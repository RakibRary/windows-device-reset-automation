using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Media;
using BreakFix.Core.Checks;

namespace BreakFix.Ui;

/// <summary>
/// List entry for the MODULES panel. Holds the check result so clicking the row can
/// show its detail, and drives the round status badge shown once the scan completes.
/// </summary>
public sealed class ModuleItem : INotifyPropertyChanged
{
    private static readonly Brush RowIdle = Freeze("#161616");
    private static readonly Brush RowScanning = Freeze("#12251A");
    private static readonly Brush Scanning = Freeze("#16C60C");

    public ModuleItem(string id, string name, string category)
    {
        Id = id;
        Name = name;
        Category = category;
        Icon = RetroIcons.ForModule(id);
        Glyph = "[--]";
        StatusBrush = Theme.Dim;
        RowBrush = RowIdle;
        BadgeVisibility = Visibility.Collapsed;
        BadgeBrush = Theme.Dim;
        BadgeGlyph = "";
    }

    public string Id { get; }
    public string Name { get; }

    /// <summary>Group header this module sits under (drives the MODULES list grouping).</summary>
    public string Category { get; }

    /// <summary>Retro pixel icon for this module (tinted with <see cref="StatusBrush"/>).</summary>
    public Geometry Icon { get; }

    public string Glyph { get; private set; }
    public Brush StatusBrush { get; private set; }

    /// <summary>Row background — highlighted while this module is being scanned.</summary>
    public Brush RowBrush { get; private set; }

    // Round pass/fail badge shown after the scan finishes.
    public Visibility BadgeVisibility { get; private set; }
    public Brush BadgeBrush { get; private set; }
    public string BadgeGlyph { get; private set; }

    public CheckResult? Result { get; private set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Reset to the idle "queued" state and hide any previous badge.</summary>
    public void SetPending()
    {
        Result = null;
        Glyph = "[..]";
        StatusBrush = Theme.Dim;
        RowBrush = RowIdle;
        BadgeVisibility = Visibility.Collapsed;
        RaiseAll();
    }

    /// <summary>Mark this module as the one currently being scanned (highlighted row + arrow).</summary>
    public void SetScanning()
    {
        Result = null;
        Glyph = "[>>]";
        StatusBrush = Scanning;
        RowBrush = RowScanning;
        BadgeVisibility = Visibility.Collapsed;
        RaiseAll();
    }

    /// <summary>Apply a finished result: left glyph + the round pass/fail badge.</summary>
    public void Apply(CheckResult result)
    {
        Result = result;
        RowBrush = RowIdle;

        Glyph = result.Status switch
        {
            CheckStatus.Ok => "[OK]",
            CheckStatus.Warning => "[!!]",
            CheckStatus.Info => "[i ]",
            CheckStatus.Error => "[XX]",
            _ => "[--]"
        };
        StatusBrush = Theme.Accent(result.Status);

        // A warning or error "needs attention" -> red circle with an X; everything
        // else gets a green circle with a check.
        bool needsAttention = result.Status is CheckStatus.Warning or CheckStatus.Error;
        BadgeBrush = needsAttention ? Theme.Error : Theme.Ok;
        BadgeGlyph = needsAttention ? "✕" : "✓"; // ✕ / ✓
        BadgeVisibility = Visibility.Visible;

        RaiseAll();
    }

    /// <summary>Formatted, console-style detail block shown when the row is clicked.</summary>
    public string DetailText()
    {
        if (Result is null)
            return $"> {Name}: not scanned yet — press [ RUN SCAN ] first.";

        var r = Result;
        var sb = new StringBuilder();
        sb.AppendLine($"> details: {r.Title}");
        sb.AppendLine($"  status  : {r.Status.ToString().ToUpperInvariant()}");
        sb.AppendLine($"  summary : {r.Headline}");

        if (r.Details.Count > 0)
        {
            sb.AppendLine("  " + new string('-', 40));
            int width = r.Details.Max(d => d.Label.Length);
            foreach (var d in r.Details)
                sb.AppendLine($"  {d.Label.PadRight(width)} : {d.Value}");
        }

        if (!string.IsNullOrWhiteSpace(r.Recommendation))
        {
            sb.AppendLine("  " + new string('-', 40));
            sb.AppendLine($"  [!] {r.Recommendation}");
        }

        return sb.ToString().TrimEnd();
    }

    private void RaiseAll()
    {
        Raise(nameof(Glyph));
        Raise(nameof(StatusBrush));
        Raise(nameof(RowBrush));
        Raise(nameof(BadgeVisibility));
        Raise(nameof(BadgeBrush));
        Raise(nameof(BadgeGlyph));
    }

    private void Raise(string name) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private static Brush Freeze(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
