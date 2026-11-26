using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using BreakFix.Core.Restore;

namespace BreakFix.Ui;

/// <summary>
/// Shows the old PC's installed apps as a tick-list, flagged MISSING when they aren't on this
/// PC yet. Runtimes/drivers and already-installed apps are hidden by default so the list is
/// just "what do I still need to install".
/// </summary>
public partial class AppChecklistWindow : Window
{
    private readonly List<AppChecklistItem> _items;
    private readonly string _saveFolder;
    private readonly ICollectionView _view;

    /// <summary>Path of the saved checklist CSV, if the user saved one.</summary>
    public string? SavedPath { get; private set; }

    public AppChecklistWindow(List<AppChecklistItem> items, string saveFolder)
    {
        InitializeComponent();
        _items = items;
        _saveFolder = saveFolder;

        _view = CollectionViewSource.GetDefaultView(_items);
        _view.Filter = o => o is AppChecklistItem i &&
                            (ShowInstalled.IsChecked == true || !i.InstalledHere) &&
                            (ShowRuntimes.IsChecked == true || !i.IsRuntime);
        AppList.ItemsSource = _view;
        UpdateSummary();
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        // Fires during InitializeComponent before the view exists.
        if (_view is null) return;
        _view.Refresh();
        UpdateSummary();
    }

    private void Tick_Click(object sender, RoutedEventArgs e) => UpdateSummary();

    private void UpdateSummary()
    {
        if (SummaryText is null || _items is null) return;
        var apps = _items.Where(i => !i.IsRuntime).ToList();
        int missing = apps.Count(i => !i.InstalledHere);
        int done = apps.Count(i => i.Done);
        int shown = _view?.Cast<object>().Count() ?? 0;
        SummaryText.Text = $"{apps.Count} apps on the old PC · {missing} missing here · {done} ticked · showing {shown}";
    }

    private void Find_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not AppChecklistItem item) return;
        string q = Uri.EscapeDataString($"{item.Name} {item.Publisher} download");
        try
        {
            Process.Start(new ProcessStartInfo($"https://www.bing.com/search?q={q}") { UseShellExecute = true });
        }
        catch { /* no default browser — ignore */ }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SavedPath = AppChecklist.Save(_items, _saveFolder);
            MessageBox.Show(this, $"Checklist saved:\n{SavedPath}", "Reinstall checklist",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not save the checklist: " + ex.Message, "Reinstall checklist",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void CopyMissing_Click(object sender, RoutedEventArgs e)
    {
        var missing = _items.Where(i => !i.InstalledHere && !i.Done && !i.IsRuntime)
                            .Select(i => string.IsNullOrEmpty(i.Version) ? i.Name : $"{i.Name} ({i.Version})");
        try
        {
            Clipboard.SetText(string.Join(Environment.NewLine, missing));
        }
        catch { /* clipboard busy — ignore */ }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Title_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }
}
