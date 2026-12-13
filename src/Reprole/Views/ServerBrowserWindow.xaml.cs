using System.Windows;
using System.Windows.Input;
using Reprole.Services;

namespace Reprole.Views;

/// <summary>Lists a game's public servers so you can pick one to join.</summary>
public partial class ServerBrowserWindow : Window
{
    private readonly long _placeId;
    private readonly string? _cookie;
    private readonly List<ServerInfo> _servers = new();
    private string? _cursor;
    private bool _loading;

    public ServerInfo? Chosen { get; private set; }

    /// <summary>True when "Use server ID" was clicked instead of Join.</summary>
    public bool CopyOnly { get; private set; }

    public ServerBrowserWindow(long placeId, string gameName, string? cookie)
    {
        InitializeComponent();
        _placeId = placeId;
        _cookie = cookie;
        Header.Text = $"Servers: {gameName}";
        Loaded += async (_, _) => await LoadAsync(reset: true);
    }

    private async Task LoadAsync(bool reset)
    {
        if (_loading) return;
        _loading = true;
        MoreButton.IsEnabled = false;
        if (reset)
        {
            _servers.Clear();
            _cursor = null;
            List.ItemsSource = null;
        }
        EmptyText.Text = "Loading servers…";
        EmptyText.Visibility = Visibility.Visible;
        try
        {
            var (servers, next) = await RobloxApi.GetServersAsync(_placeId, _cookie, _cursor);
            var known = _servers.Select(s => s.JobId).ToHashSet();
            _servers.AddRange(servers.Where(s => !known.Contains(s.JobId)));
            _cursor = next;
            ShowList();
        }
        catch (Exception ex)
        {
            EmptyText.Text = ex.Message;
            EmptyText.Visibility = Visibility.Visible;
        }
        finally
        {
            _loading = false;
            MoreButton.IsEnabled = _cursor != null;
        }
    }

    private void ShowList()
    {
        IEnumerable<ServerInfo> list = _servers;
        if (HideFullBox.IsChecked == true) list = list.Where(s => !s.IsFull);
        list = SortBox.SelectedIndex switch
        {
            1 => list.OrderBy(s => s.Playing),
            2 => list.OrderBy(s => s.Ping ?? double.MaxValue),
            3 => list.OrderByDescending(s => s.FreeSlots),
            _ => list.OrderByDescending(s => s.Playing),
        };
        var shown = list.ToList();
        List.ItemsSource = shown;
        var players = _servers.Sum(s => s.Playing);
        CountText.Text = $"{_servers.Count} server(s) loaded, {players:N0} players" + (_cursor != null ? " (more available)" : "");
        EmptyText.Text = _servers.Count == 0 ? "No public servers are running for this game right now." : "Every loaded server is full. Untick \"Hide full servers\" or load more.";
        EmptyText.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSortChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) ShowList();
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await LoadAsync(reset: true);
    private async void OnMoreClick(object sender, RoutedEventArgs e) => await LoadAsync(reset: false);

    private void OnJoinClick(object sender, RoutedEventArgs e) => Choose(copyOnly: false);
    private void OnUseIdClick(object sender, RoutedEventArgs e) => Choose(copyOnly: true);

    private void OnListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (List.SelectedItem != null) Choose(copyOnly: false);
    }

    private void Choose(bool copyOnly)
    {
        if (List.SelectedItem is not ServerInfo server)
        {
            MessageBox.Show(this, "Click a server in the list first.", "Servers");
            return;
        }
        Chosen = server;
        CopyOnly = copyOnly;
        DialogResult = true;
    }
}
