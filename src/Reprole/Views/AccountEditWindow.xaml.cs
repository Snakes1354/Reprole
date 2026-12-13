using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Reprole.Models;

namespace Reprole.Views;

/// <summary>Edits an account's nickname, note, daily playtime limit and colour tag.</summary>
public partial class AccountEditWindow : Window
{
    public static readonly (string Name, string Hex)[] Colors =
    {
        ("None", ""), ("Red", "#E5484D"), ("Orange", "#F97316"), ("Yellow", "#EAB308"),
        ("Green", "#22C55E"), ("Blue", "#3B82F6"), ("Purple", "#A855F7"), ("Pink", "#EC4899")
    };

    private readonly Account _account;
    private string _color;

    public AccountEditWindow(Account account)
    {
        InitializeComponent();
        _account = account;
        _color = account.Color;
        Header.Text = $"{account.DisplayName} (@{account.Username})";
        AliasBox.Text = account.Alias;
        NoteBox.Text = account.Note;
        LimitBox.Text = account.DailyLimitMinutes.ToString();

        foreach (var (name, hex) in Colors)
        {
            var swatch = new RadioButton
            {
                GroupName = "Color",
                Style = (Style)Resources["Swatch"],
                ToolTip = name,
                Background = hex == "" ? Brushes.Transparent : (Brush)new BrushConverter().ConvertFromString(hex)!,
                Content = hex == "" ? "✕" : null,
                IsChecked = string.Equals(hex, account.Color, StringComparison.OrdinalIgnoreCase)
            };
            var value = hex;
            swatch.Checked += (_, _) => _color = value;
            Swatches.Children.Add(swatch);
        }

        Loaded += (_, _) => { AliasBox.Focus(); AliasBox.SelectAll(); };
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var limitText = LimitBox.Text.Trim();
        if (limitText.Length == 0) limitText = "0";
        if (!int.TryParse(limitText, out var limit) || limit < 0 || limit > 24 * 60)
        {
            MessageBox.Show(this, "Enter the daily limit in minutes, from 0 (no limit) to 1440.", "Edit account",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            LimitBox.Focus();
            LimitBox.SelectAll();
            return;
        }

        _account.Alias = AliasBox.Text.Trim();
        _account.Note = NoteBox.Text.Trim();
        _account.Color = _color;
        _account.DailyLimitMinutes = limit;
        DialogResult = true;
    }
}
