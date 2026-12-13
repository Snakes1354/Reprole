using System.Windows;
using System.Windows.Controls;
using Reprole.Services;

namespace Reprole.Views;

/// <summary>Lists the automatic daily backups and picks one to restore.</summary>
public partial class RestoreBackupWindow : Window
{
    public sealed record Item(Storage.AutoBackup Backup, string Title, string Detail, bool CanRestore);

    public Storage.AutoBackup? Picked { get; private set; }

    public RestoreBackupWindow(IEnumerable<Storage.AutoBackup> backups)
    {
        InitializeComponent();
        List.ItemsSource = backups.Select(b =>
        {
            var count = Storage.CountBackup(b.Path);
            var detail = count switch
            {
                null => "Can't be opened on this PC",
                -1 => "Saved with a different master password: you'll type that password after restoring",
                _ => $"{count} account(s)"
            };
            if (b.BeforeRestore) detail += " · saved just before a restore";
            return new Item(b, b.When.ToString("dddd d MMMM yyyy, HH:mm"), detail, count != null);
        }).ToList();
    }

    private Item? Selected => List.SelectedItem as Item;

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        RestoreButton.IsEnabled = Selected?.CanRestore == true;

    private void OnDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (Selected?.CanRestore == true) OnRestoreClick(sender, e);
    }

    private void OnRestoreClick(object sender, RoutedEventArgs e)
    {
        if (Selected is not { CanRestore: true } item) return;
        if (MessageBox.Show(this,
                $"Go back to your accounts as they were on {item.Title}?\n\n" +
                "Accounts added or changed since then will be undone (your current accounts are kept as a backup). " +
                "Reprole restarts to load them; your Roblox clients keep running.",
                "Restore backup", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        Picked = item.Backup;
        DialogResult = true;
    }
}
