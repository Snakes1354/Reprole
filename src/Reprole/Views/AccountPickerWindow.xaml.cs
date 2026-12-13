using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using Reprole.Models;

namespace Reprole.Views;

/// <summary>Asks which accounts to use, when Join is clicked with no accounts selected.</summary>
public partial class AccountPickerWindow : Window
{
    public sealed class Item : INotifyPropertyChanged
    {
        private bool _isChecked;
        public required Account Account { get; init; }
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

    public List<Account> Picked => _items.Where(i => i.IsChecked).Select(i => i.Account).ToList();

    /// <summary>True when the extra button (if any) was clicked instead of the main one.</summary>
    public bool ExtraChosen { get; private set; }

    public AccountPickerWindow(IEnumerable<Account> accounts, ICollection<long> preselected, string gameName,
        string? header = null, string? okText = null, Func<Account, string>? describe = null, string? extraText = null)
    {
        InitializeComponent();
        Header.Text = header ?? $"Which accounts should join {gameName}?";
        if (okText != null) OkButton.Content = okText;
        if (extraText != null)
        {
            ExtraButton.Content = extraText;
            ExtraButton.Visibility = Visibility.Visible;
            Width = 500;
        }
        _items = accounts.Select(a => new Item
        {
            Account = a,
            IsChecked = preselected.Contains(a.UserId),
            Detail = describe != null ? $"  ({describe(a)})" : "",
        }).ToList();
        List.ItemsSource = _items;
    }

    private void OnAllClick(object sender, RoutedEventArgs e) { foreach (var i in _items) i.IsChecked = true; }
    private void OnNoneClick(object sender, RoutedEventArgs e) { foreach (var i in _items) i.IsChecked = false; }

    private void OnExtraClick(object sender, RoutedEventArgs e)
    {
        if (Picked.Count == 0)
        {
            MessageBox.Show(this, "Tick at least one account.", "Which accounts?");
            return;
        }
        ExtraChosen = true;
        DialogResult = true;
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        if (Picked.Count == 0)
        {
            MessageBox.Show(this, "Tick at least one account.", "Which accounts?");
            return;
        }
        DialogResult = true;
    }
}
