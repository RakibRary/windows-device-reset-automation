using System.Windows.Media;
using BreakFix.Core.Checks;

namespace BreakFix.Ui;

/// <summary>Shared Windows Command Prompt (Campbell) ANSI brushes and status mapping.</summary>
internal static class Theme
{
    public static readonly Brush Dim = Freeze("#767676");
    public static readonly Brush Ok = Freeze("#16C60C");
    public static readonly Brush Warn = Freeze("#F9F1A5");
    public static readonly Brush Info = Freeze("#61D6D6");
    public static readonly Brush Error = Freeze("#E74856");

    /// <summary>Left-stripe / glyph color for a result's status.</summary>
    public static Brush Accent(CheckStatus status) => status switch
    {
        CheckStatus.Ok => Ok,
        CheckStatus.Warning => Warn,
        CheckStatus.Info => Info,
        CheckStatus.Error => Error,
        _ => Dim
    };

    private static Brush Freeze(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
