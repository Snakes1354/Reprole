using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using Reprole.Models;

namespace Reprole.Views;

/// <summary>Lists the games accounts have favourited on Roblox, to add chosen ones to Reprole's favourites bar.</summary>
public partial class ImportFavoritesWindow : Window
{
    /// <summary>How many are ticked to start with, so a long list doesn't flood the favourites bar.</summary>
    private const int TickedAtFirst = 15;

    public sealed class Item : INotifyPropertyChanged
    {
        private bool _isChecked;
        public required GameInfo Game { get; init; }
        public required bool CanAdd { get; init; }
        public string Detail { get; init; } = "";

        public bool IsChecked
        {
            get => _isChecked;
            set { _isChecked = value; OnChanged(); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnChanged([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new(n));
    }

    private readonly List<Item> _items;

    /// <summary>The games ticked when Add was clicked.</summary>
    public List<GameInfo> Picked => _items.Where(i => i.CanAdd && i.IsChecked).Select(i => i.Game).ToList();

    /// <param name="games">Favourites found, newest first, with the accounts that favourited each.</param>
    /// <param name="alreadyAdded">Place IDs already in Reprole's favourites.</param>
    public ImportFavoritesWindow(IReadOnlyList<(GameInfo Game, string FromAccounts)> games, ISet<long> alreadyAdded,
        string fromText, bool severalAccounts)
    {
        InitializeComponent();
        var ticked = 0;
        _items = games.Select(g =>
        {
            var have = alreadyAdded.Contains(g.Game.PlaceId);
            var parts = new List<string>();
            if (have) parts.Add("Already in your favourites");
            if (severalAccounts) parts.Add(g.FromAccounts);
            if (g.Game.PlayingText.Length > 0) parts.Add(g.Game.PlayingText);
            var item = new Item { Game = g.Game, CanAdd = !have, Detail = string.Join(" · ", parts) };
            if (!have && ticked < TickedAtFirst) { item.IsChecked = true; ticked++; }
            return item;
        }).ToList();
        List.ItemsSource = _items;

        var count = games.Count;
        var newCount = _items.Count(i => i.CanAdd);
        Header.Text = $"{count} favourite game{(count == 1 ? "" : "s")} on Roblox ({fromText})";
        SubHeader.Text = newCount == 0
            ? "They're all in your favourites bar already."
            : newCount > TickedAtFirst
                ? $"The newest {TickedAtFirst} are ticked. Tick the ones you want on the favourites bar above the Game box."
                : "Ticked games are added to the favourites bar above the Game box.";
        OkButton.IsEnabled = newCount > 0;
        UpdateOkText();
        foreach (var i in _items) i.PropertyChanged += (_, _) => UpdateOkText();
    }

    private void UpdateOkText()
    {
        var n = _items.Count(i => i.CanAdd && i.IsChecked);
        OkButton.Content = n == 0 ? "Add" : $"Add {n}";
    }

    private void OnAllClick(object sender, RoutedEventArgs e)
    {
        foreach (var i in _items.Where(i => i.CanAdd)) i.IsChecked = true;
    }

    private void OnNoneClick(object sender, RoutedEventArgs e)
    {
        foreach (var i in _items) i.IsChecked = false;
    }

    private void OnOkClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
