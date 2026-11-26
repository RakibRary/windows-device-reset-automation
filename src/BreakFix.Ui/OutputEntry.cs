using System.ComponentModel;
using System.Windows.Media;

namespace BreakFix.Ui;

/// <summary>One block in the OUTPUT panel: some text with a status-colored left stripe.</summary>
public sealed class OutputEntry : INotifyPropertyChanged
{
    private string _text;

    public OutputEntry(string text, Brush accent)
    {
        _text = text;
        Accent = accent;
    }

    public Brush Accent { get; }

    public string Text
    {
        get => _text;
        private set
        {
            _text = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
        }
    }

    /// <summary>Append a line to this block (used while a backup streams progress).</summary>
    public void AppendLine(string line) =>
        Text = _text.Length == 0 ? line : _text + "\n" + line;

    public event PropertyChangedEventHandler? PropertyChanged;
}
