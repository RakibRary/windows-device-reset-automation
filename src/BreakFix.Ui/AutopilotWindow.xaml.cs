using System.IO;
using System.Windows;
using System.Windows.Input;
using BreakFix.Core.Backup;
using Microsoft.Win32;

namespace BreakFix.Ui;

/// <summary>
/// Modal drop window for a Windows Autopilot config. Accepts a drag-and-dropped or browsed
/// .json file and copies it into C:\Windows\Provisioning\Autopilot. The outcome is exposed
/// via <see cref="Result"/> so the owner can log it after the dialog closes.
/// </summary>
public partial class AutopilotWindow : Window
{
    private readonly MigrationTasks _tasks = new();

    /// <summary>The result of the most recent insert, or null if nothing was dropped.</summary>
    public MigrationTaskResult? Result { get; private set; }

    public AutopilotWindow()
    {
        InitializeComponent();
        TargetPath.Text = Path.Combine(MigrationTasks.AutopilotFolder, MigrationTasks.AutopilotFileName);
    }

    private void Title_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Drop_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void Drop_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
            Insert(files[0]);
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select Autopilot configuration JSON",
            Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true)
            Insert(dlg.FileName);
    }

    private void Insert(string path)
    {
        var result = _tasks.InsertAutopilotConfig(path);
        Result = result;

        var accent = Theme.Accent(result.Status);
        StatusLine.Foreground = accent;
        StatusLine.Text = "> " + result.Text.Replace("\n", "  ").Trim();
        DropZone.BorderBrush = accent;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
