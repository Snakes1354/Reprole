using System.Collections.Specialized;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Reprole.Services;

namespace Reprole.Views;

public partial class ActivityWindow : Window
{
    private readonly ListCollectionView _view;

    public ActivityWindow()
    {
        InitializeComponent();

        // A view of our own, so filtering here doesn't affect anything else that uses the log.
        _view = new ListCollectionView(ActivityLog.Entries) { Filter = Matches };
        List.ItemsSource = _view;

        ActivityLog.Entries.CollectionChanged += OnEntriesChanged;
        Closed += (_, _) => ActivityLog.Entries.CollectionChanged -= OnEntriesChanged;
        UpdateCount();
    }

    private void OnEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateCount();

    private void OnFilterChanged(object sender, RoutedEventArgs e)
    {
        // Fires while InitializeComponent is still building the window.
        if (_view == null) return;
        _view.Refresh();
        UpdateCount();
    }

    private string SelectedKind => (KindBox?.SelectedItem as ComboBoxItem)?.Tag as string ?? "All";

    private bool Matches(object item)
    {
        if (item is not ActivityEntry entry) return true;

        var kind = SelectedKind;
        if (kind == "Problems")
        {
            if (entry.Kind is not (ActivityType.Crash or ActivityType.Disconnect
                or ActivityType.LoginExpired or ActivityType.Banned or ActivityType.Error))
                return false;
        }
        else if (kind != "All" && entry.Kind.ToString() != kind)
        {
            return false;
        }

        var q = SearchBox?.Text.Trim();
        if (string.IsNullOrEmpty(q)) return true;
        return entry.Message.Contains(q, StringComparison.OrdinalIgnoreCase)
            || (entry.Account?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
            || entry.KindText.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateCount()
    {
        if (CountText == null || _view == null) return;
        var total = ActivityLog.Entries.Count;
        var shown = _view.Count;
        var noun = total == 1 ? "event" : "events";
        CountText.Text = shown == total ? $"{total} {noun}" : $"{shown} of {total} {noun}";
    }

    private void OnOpenFileClick(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(ActivityLog.FilePath))
        {
            MessageBox.Show(this, "Nothing has been logged yet.", "Activity log");
            return;
        }
        Process.Start(new ProcessStartInfo(ActivityLog.FilePath) { UseShellExecute = true });
    }

    private void OnClearClick(object sender, RoutedEventArgs e) => ActivityLog.Clear();

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
