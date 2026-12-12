using System.Diagnostics;
using System.Windows;
using Reprole.Services;

namespace Reprole.Views;

public partial class ActivityWindow : Window
{
    public ActivityWindow()
    {
        InitializeComponent();
        List.ItemsSource = ActivityLog.Entries;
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
