using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Reprole.Models;

namespace Reprole.Views;

/// <summary>Edits the nickname, note, colour tag, daily playtime limit and launch order of one account, or of several at once.</summary>
public partial class AccountEditWindow : Window
{
    public static readonly (string Name, string Hex)[] Colors =
    {
        ("None", ""), ("Red", "#E5484D"), ("Orange", "#F97316"), ("Yellow", "#EAB308"),
        ("Green", "#22C55E"), ("Blue", "#3B82F6"), ("Purple", "#A855F7"), ("Pink", "#EC4899")
    };

    private readonly IReadOnlyList<Account> _accounts;
    private readonly bool _many;
    private readonly string _initialNote;
    private readonly string _initialOrder;
    private readonly string _initialLimit;
    private string? _color; // null: leave each account's colour as it is

    public AccountEditWindow(Account account) : this(new[] { account }) { }

    /// <param name="accounts">The accounts to edit, in list order.</param>
    public AccountEditWindow(IReadOnlyList<Account> accounts)
    {
        InitializeComponent();
        _accounts = accounts;
        _many = accounts.Count > 1;
        var first = accounts[0];

        if (_many)
        {
            Title = "Edit accounts";
            Header.Text = $"Edit {accounts.Count} accounts";
            AliasPanel.Visibility = Visibility.Collapsed; // nicknames stay one per account
            NumberBox.Visibility = Visibility.Visible;
            GroupsHint.Visibility = Visibility.Visible;
            NumberBox.Checked += (_, _) => OrderBox.IsEnabled = false;
            NumberBox.Unchecked += (_, _) => OrderBox.IsEnabled = true;
        }
        else
        {
            Header.Text = $"{first.DisplayName} (@{first.Username})";
            AliasBox.Text = first.Alias;
        }

        // Shared values are shown; different ones are left empty and kept unless changed.
        var sameNote = accounts.All(a => a.Note == first.Note);
        _initialNote = sameNote ? first.Note : "";
        NoteBox.Text = _initialNote;
        if (!sameNote) NoteHint.Visibility = Visibility.Visible;

        var sameColor = accounts.All(a => string.Equals(a.Color, first.Color, StringComparison.OrdinalIgnoreCase));
        _color = sameColor ? first.Color : null;
        if (!sameColor) ColorHint.Visibility = Visibility.Visible;

        var sameOrder = accounts.All(a => a.LaunchOrder == first.LaunchOrder);
        _initialOrder = sameOrder && first.HasLaunchOrder ? first.LaunchOrder.ToString() : "";
        OrderBox.Text = _initialOrder;

        var sameLimit = accounts.All(a => a.DailyLimitMinutes == first.DailyLimitMinutes);
        _initialLimit = sameLimit ? first.DailyLimitMinutes.ToString() : "";
        LimitBox.Text = _initialLimit;

        foreach (var (name, hex) in Colors)
        {
            var swatch = new RadioButton
            {
                GroupName = "Color",
                Style = (Style)Resources["Swatch"],
                ToolTip = name,
                Background = hex == "" ? Brushes.Transparent : (Brush)new BrushConverter().ConvertFromString(hex)!,
                Content = hex == "" ? "✕" : null,
                IsChecked = sameColor && string.Equals(hex, first.Color, StringComparison.OrdinalIgnoreCase)
            };
            var value = hex;
            swatch.Checked += (_, _) => _color = value;
            Swatches.Children.Add(swatch);
        }

        Loaded += (_, _) =>
        {
            var box = _many ? NoteBox : AliasBox;
            box.Focus();
            box.SelectAll();
        };
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var orderText = OrderBox.Text.Trim();
        var order = 0;
        if (NumberBox.IsChecked != true && orderText != "" && (!int.TryParse(orderText, out order) || order < 1 || order > 999))
        {
            MessageBox.Show(this, "Launch order must be a number from 1 to 999, or empty for no number.", "Launch order",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            OrderBox.Focus();
            OrderBox.SelectAll();
            return;
        }

        var limitText = LimitBox.Text.Trim();
        var changeLimit = !_many || limitText != _initialLimit;
        var limit = 0;
        if (changeLimit && limitText != "" && (!int.TryParse(limitText, out limit) || limit < 0 || limit > 24 * 60))
        {
            MessageBox.Show(this, "Enter the daily limit in minutes, from 0 (no limit) to 1440.", "Daily playtime limit",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            LimitBox.Focus();
            LimitBox.SelectAll();
            return;
        }

        var note = NoteBox.Text.Trim();
        var changeNote = !_many || note != _initialNote.Trim();
        var changeOrder = !_many || orderText != _initialOrder;

        for (var i = 0; i < _accounts.Count; i++)
        {
            var a = _accounts[i];
            if (!_many) a.Alias = AliasBox.Text.Trim();
            if (changeNote) a.Note = note;
            if (_color != null) a.Color = _color;
            if (changeLimit) a.DailyLimitMinutes = limit;
            if (NumberBox.IsChecked == true) a.LaunchOrder = i + 1;
            else if (changeOrder) a.LaunchOrder = order;
        }
        DialogResult = true;
    }
}
