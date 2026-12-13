using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Reprole.Models;
using Reprole.Services;

namespace Reprole.Views;

/// <summary>Shows which friends of your accounts are online, and joins them or any user by name.</summary>
public partial class FriendsWindow : Window
{
    public sealed class FriendRow
    {
        public long UserId { get; init; }
        public string Name { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string? AvatarUrl { get; set; }
        public required UserPresence Presence { get; set; }
        public List<Account> FriendOf { get; } = new();

        public bool InGame => Presence.InGame;
        public string FriendOfText => string.Join(", ", FriendOf.Select(a => a.Label));
        public string StatusText => Presence.Type switch
        {
            2 => Presence.Location != null ? $"In game: {Presence.Location}" : "In game",
            3 => Presence.Location != null ? $"In Studio: {Presence.Location}" : "In Studio",
            _ => "Online",
        };
        public Brush DotColor => Presence.Type switch
        {
            2 => new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E)),
            3 => new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)),
            _ => new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6)),
        };
    }

    private sealed record AccountChoice(string Text, Account? Account);

    private readonly List<Account> _accounts;
    private readonly MainWindow _main;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(60) };
    private bool _loading;

    public FriendsWindow(List<Account> accounts, MainWindow main)
    {
        InitializeComponent();
        _accounts = accounts;
        _main = main;
        AccountBox.ItemsSource = new[] { new AccountChoice("All my accounts", null) }
            .Concat(accounts.Select(a => new AccountChoice(a.Label, a))).ToList();
        AccountBox.SelectedIndex = 0;

        _timer.Tick += async (_, _) => await LoadAsync();
        Loaded += async (_, _) => { _timer.Start(); await LoadAsync(); };
        Closed += (_, _) => _timer.Stop();
    }

    private async Task LoadAsync()
    {
        if (_loading || !IsLoaded) return;
        _loading = true;
        RefreshButton.IsEnabled = false;
        if (List.Items.Count == 0)
        {
            EmptyText.Text = "Loading friends…";
            EmptyText.Visibility = Visibility.Visible;
        }

        var scope = (AccountBox.SelectedItem as AccountChoice)?.Account is { } one ? new List<Account> { one } : _accounts;
        var mine = _accounts.Select(a => a.UserId).ToHashSet();
        var rows = new Dictionary<long, FriendRow>();
        var errors = 0;
        try
        {
            using var gate = new SemaphoreSlim(4);
            var results = await Task.WhenAll(scope.Select(async account =>
            {
                await gate.WaitAsync();
                try
                {
                    var ids = await RobloxApi.GetOnlineFriendIdsAsync(account.UserId, account.Cookie);
                    var presences = await RobloxApi.GetPresencesAsync(ids.Where(id => !mine.Contains(id)), account.Cookie);
                    return (account, presences: (Dictionary<long, UserPresence>?)presences);
                }
                catch (Exception) { return (account, presences: null); }
                finally { gate.Release(); }
            }));

            foreach (var (account, presences) in results)
            {
                if (presences == null) { errors++; continue; }
                foreach (var p in presences.Values.Where(p => p.Type is 1 or 2 or 3))
                {
                    if (!rows.TryGetValue(p.UserId, out var row))
                        rows[p.UserId] = row = new FriendRow { UserId = p.UserId, Presence = p };
                    else if (p.CanJoinServer && !row.Presence.CanJoinServer || p.Type > row.Presence.Type && !row.Presence.CanJoinServer)
                        row.Presence = p;
                    row.FriendOf.Add(account);
                }
            }

            if (rows.Count > 0 && scope.FirstOrDefault() is { } first)
            {
                var names = await RobloxApi.GetUserNamesAsync(rows.Keys, first.Cookie);
                var avatars = await RobloxApi.GetAvatarUrlsAsync(rows.Keys);
                foreach (var row in rows.Values)
                {
                    if (names.TryGetValue(row.UserId, out var n)) { row.Name = n.Name; row.DisplayName = n.DisplayName; }
                    if (string.IsNullOrEmpty(row.DisplayName)) row.DisplayName = string.IsNullOrEmpty(row.Name) ? $"User {row.UserId}" : row.Name;
                    row.AvatarUrl = avatars.GetValueOrDefault(row.UserId);
                }
            }

            var list = rows.Values
                .OrderByDescending(r => r.Presence.Type == 2).ThenByDescending(r => r.Presence.Type == 3)
                .ThenBy(r => r.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
            List.ItemsSource = list;

            var inGame = list.Count(r => r.InGame);
            CountText.Text = $"{list.Count} friend(s) online, {inGame} in a game. Updates every minute." +
                             (errors > 0 ? $" Couldn't load friends for {errors} account(s) (check their logins)." : "");
            EmptyText.Text = errors == scope.Count && errors > 0
                ? "Couldn't load friends. Check that your accounts are still logged in."
                : "None of these accounts' friends are online right now.";
            EmptyText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            EmptyText.Text = ex.Message;
            EmptyText.Visibility = Visibility.Visible;
        }
        finally
        {
            _loading = false;
            RefreshButton.IsEnabled = true;
        }
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void OnAccountChanged(object sender, SelectionChangedEventArgs e)
    {
        List.ItemsSource = null;
        await LoadAsync();
    }

    private async void OnJoinFriendClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not FriendRow row) return;
        _main.Activate();
        await _main.JoinUserAsync(row.UserId, string.IsNullOrEmpty(row.Name) ? row.DisplayName : row.Name, row.Presence);
    }

    private async void OnJoinUserClick(object sender, RoutedEventArgs e) => await JoinTypedUserAsync();

    private async void OnUserBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await JoinTypedUserAsync();
    }

    private async Task JoinTypedUserAsync()
    {
        var text = UserBox.Text.Trim();
        if (text.Length == 0)
        {
            MessageBox.Show(this, "Type a Roblox username first.", "Join a user");
            return;
        }

        // A profile link: roblox.com/users/123/profile
        try
        {
            if (text.Contains("roblox.com", StringComparison.OrdinalIgnoreCase) &&
                GameLink.Parse(text) is { FollowUserId: > 0 } link)
            {
                _main.Activate();
                await _main.JoinUserAsync(link.FollowUserId, null);
                return;
            }
        }
        catch (FormatException) { }

        _main.Activate();
        await _main.JoinUserByNameAsync(text);
    }
}
