using System.Windows;
using System.Windows.Controls;
using Reprole.Services;

namespace Reprole.Views;

/// <summary>Lists what changed in one or more versions.</summary>
public partial class WhatsNewWindow : Window
{
    public WhatsNewWindow(IReadOnlyList<Changelog.Release> releases, string header)
    {
        InitializeComponent();
        Header.Text = header;
        foreach (var release in releases)
        {
            List.Children.Add(new TextBlock
            {
                Text = $"Version {release.Version.ToString(3)}",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, List.Children.Count == 0 ? 0 : 12, 0, 6)
            });
            foreach (var change in release.Changes)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
                var bullet = new TextBlock { Text = "•", Margin = new Thickness(2, 0, 8, 0) };
                DockPanel.SetDock(bullet, Dock.Left);
                row.Children.Add(bullet);
                row.Children.Add(new TextBlock { Text = change, TextWrapping = TextWrapping.Wrap });
                List.Children.Add(row);
            }
        }
    }

    private void OnOkClick(object sender, RoutedEventArgs e) => Close();
}
