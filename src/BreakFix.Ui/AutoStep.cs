using System.ComponentModel;
using System.Windows;
using System.Windows.Media;

namespace BreakFix.Ui;

/// <summary>One row in the AUTO BACKUP window: an icon, a name, a live status glyph, and a
/// short result line filled in once the step finishes.</summary>
public sealed class AutoStep : INotifyPropertyChanged
{
    public AutoStep(Geometry icon, Brush iconBrush, string name)
    {
        Icon = icon;
        IconBrush = iconBrush;
        Name = name;
    }

    public Geometry Icon { get; }
    public Brush IconBrush { get; }
    public string Name { get; }

    private string _glyph = "[..]";
    public string Glyph { get => _glyph; private set { _glyph = value; Raise(nameof(Glyph)); } }

    private Brush _glyphBrush = Theme.Dim;
    public Brush GlyphBrush { get => _glyphBrush; private set { _glyphBrush = value; Raise(nameof(GlyphBrush)); } }

    private string _detail = "";
    public string Detail
    {
        get => _detail;
        set
        {
            _detail = value;
            Raise(nameof(Detail));
            Raise(nameof(DetailVisibility));
        }
    }

    public Visibility DetailVisibility =>
        string.IsNullOrEmpty(_detail) ? Visibility.Collapsed : Visibility.Visible;

    public void SetRunning() { Glyph = "[>>]"; GlyphBrush = Theme.Info; }
    public void SetOk() { Glyph = "[OK]"; GlyphBrush = Theme.Ok; }
    public void SetWarn() { Glyph = "[!!]"; GlyphBrush = Theme.Warn; }
    public void SetSkipped() { Glyph = "[--]"; GlyphBrush = Theme.Dim; }
    public void SetFailed() { Glyph = "[XX]"; GlyphBrush = Theme.Error; }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
