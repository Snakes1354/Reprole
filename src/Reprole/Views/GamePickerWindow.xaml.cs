using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using Reprole.Models;
using Reprole.Services;

namespace Reprole.Views;

/// <summary>Find a game by name (or link) and pick it to join. Shows favourites and recent games first.</summary>
public partial class GamePickerWindow : Window
{
    private readonly ObservableCollection<GameInfo> _items = new();
    private readonly AppSettings _settings;
    private readonly string? _cookie;
    private int _searchId;

    /// <summary>Raised when the favourites list changes, so the main window can update its bar.</summary>
    public event Action? FavoritesChanged;

    /// <summary>The game the user chose to join.</summary>
    public GameInfo? Chosen { get; private set; }

    public GamePickerWindow(AppSettings settings, string? cookie, string? initialQuery = null)
    {
        InitializeComponent();
        _settings = settings;
        _cookie = cookie;
        Results.ItemsSource = _items;
        Loaded += async (_, _) =>
        {
            SearchBox.Focus();
            if (!string.IsNullOrWhiteSpace(initialQuery))
            {
                SearchBox.Text = initialQuery;
                await SearchAsync();
            }
            else await ShowFavoritesAndRecentAsync();
        };
    }

    private async void OnSearchClick(object sender, RoutedEventArgs e) => await SearchAsync();

    private async Task ShowFavoritesAndRecentAsync()
    {
        var id = ++_searchId;
        _items.Clear();
        HeaderText.Text = "Favourites and recent games";

        foreach (var f in _settings.FavoriteGames)
            _items.Add(new GameInfo
            {
                PlaceId = f.PlaceId, UniverseId = f.UniverseId, Input = f.Input, Name = f.Name,
                IconUrl = f.IconUrl, IsFavorite = true
            });

        var recent = _settings.RecentPlaces
            .Where(r => r.PlaceId > 0 && _items.All(i => i.JoinInput != r.Input && i.PlaceId.ToString() != r.Input))
            .Select(r => new GameInfo
            {
                PlaceId = r.PlaceId, Name = r.Name,
                Input = r.Input == r.PlaceId.ToString() ? "" : r.Input
            })
            .ToList();
        foreach (var r in recent) _items.Add(r);

        UpdateEmpty("No favourites or recent games yet.\nSearch for a game above.");

        // Fill in icons and live player counts.
        foreach (var g in _items.Where(g => g.UniverseId == 0).ToList())
            g.UniverseId = await RobloxApi.GetUniverseIdAsync(g.PlaceId);
        if (id != _searchId) return;
        await RobloxApi.FillGameDetailsAsync(_items.ToList());
    }

    private async Task SearchAsync()
    {
        var query = SearchBox.Text.Trim();
        if (query.Length == 0) { await ShowFavoritesAndRecentAsync(); return; }

        var id = ++_searchId;
        _items.Clear();
        HeaderText.Text = "Searching…";
        EmptyText.Text = "";

        try
        {
            List<GameInfo> found;
            if (LooksLikeLink(query, out var target))
            {
                if (target.PlaceId <= 0)
                {
                    // roblox.com/share links need a login to resolve; the main Game box handles those.
                    Chosen = new GameInfo { Input = query, Name = "Shared link" };
                    DialogResult = true;
                    return;
                }
                var game = await RobloxApi.GetGameAsync(target.PlaceId)
                           ?? new GameInfo { PlaceId = target.PlaceId, Name = $"Place {target.PlaceId}" };
                if (target.IsPrivateServer || target.JobId != null) game.Input = query;
                found = new List<GameInfo> { game };
            }
            else
            {
                found = await RobloxApi.SearchGamesAsync(query, _cookie);
            }
            if (id != _searchId) return;

            foreach (var g in found)
            {
                g.IsFavorite = _settings.FavoriteGames.Any(f => f.PlaceId == g.PlaceId && f.Input == g.Input);
                _items.Add(g);
            }
            HeaderText.Text = found.Count == 1 ? "1 game" : $"{found.Count} games";
            UpdateEmpty($"No games found for “{query}”.");
            await RobloxApi.FillGameDetailsAsync(found);
        }
        catch (Exception ex)
        {
            if (id != _searchId) return;
            HeaderText.Text = "";
            EmptyText.Text = $"Search didn't work: {ex.Message}\nYou can still paste a game link or Place ID.";
        }
    }

    private static bool LooksLikeLink(string text, out JoinTarget target)
    {
        target = new JoinTarget();
        if (!long.TryParse(text, out _) && !text.Contains("roblox.com", StringComparison.OrdinalIgnoreCase)) return false;
        try { target = GameLink.Parse(text); return true; }
        catch (FormatException) { return false; }
    }

    private void UpdateEmpty(string message) =>
        EmptyText.Text = _items.Count == 0 ? message : "";

    private void OnJoinItemClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is GameInfo game) Choose(game);
    }

    private void OnResultDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Results.SelectedItem is GameInfo game) Choose(game);
    }

    private void Choose(GameInfo game)
    {
        Chosen = game;
        DialogResult = true;
    }

    private void OnFavoriteItemClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not GameInfo game) return;
        if (game.IsFavorite)
        {
            _settings.FavoriteGames.RemoveAll(f => f.PlaceId == game.PlaceId && f.Input == game.Input);
            game.IsFavorite = false;
        }
        else
        {
            _settings.FavoriteGames.Add(new GameInfo
            {
                PlaceId = game.PlaceId, UniverseId = game.UniverseId, Input = game.Input,
                Name = game.Name, IconUrl = game.IconUrl
            });
            game.IsFavorite = true;
        }
        Storage.SaveSettings(_settings);
        FavoritesChanged?.Invoke();
    }
}
