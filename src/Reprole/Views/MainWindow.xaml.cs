using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Reprole.Models;
using Reprole.Services;

namespace Reprole.Views;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<Account> _accounts = new();
    private AppSettings _settings = new();
    private bool _busy;

    public MainWindow()
    {
        InitializeComponent();
        AccountList.ItemsSource = _accounts;
        _accounts.CollectionChanged += (_, _) => UpdateUi();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _settings = Storage.LoadSettings();

        try
        {
            foreach (var a in Storage.LoadAccounts()) _accounts.Add(a);
        }
        catch (CryptographicException)
        {
            MessageBox.Show(this,
                "Saved accounts could not be decrypted. They were probably saved by another Windows user or PC.\n\n" +
                "You'll need to add your accounts again.",
                "Reprole", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        if (_settings.MultiInstanceEnabled) SetMultiInstance(true, quiet: true);
        UpdateUi();
    }

    // ----- Multi-instance -----

    private void OnMultiToggleClick(object sender, RoutedEventArgs e)
    {
        SetMultiInstance(MultiToggle.IsChecked == true, quiet: false);
        _settings.MultiInstanceEnabled = MultiInstance.IsEnabled;
        Storage.SaveSettings(_settings);
    }

    private void SetMultiInstance(bool on, bool quiet)
    {
        if (on)
        {
            if (!MultiInstance.Enable())
            {
                var msg = "Roblox is already running, so multi-instance can't be turned on yet.\n\n" +
                          "Close every Roblox window (or use “Close all Roblox”) and then turn it on.";
                if (quiet) SetStatus("Multi-instance is off: close Roblox, then turn it on.");
                else MessageBox.Show(this, msg, "Reprole", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else SetStatus("Multi-instance on: you can open as many Roblox clients as you like.");
        }
        else
        {
            MultiInstance.Disable();
            SetStatus("Multi-instance off: opening a new client will close the previous one.");
        }

        MultiToggle.IsChecked = MultiInstance.IsEnabled;
        MultiDot.Fill = MultiInstance.IsEnabled ? Brushes.LimeGreen : Brushes.Gray;
    }

    // ----- Launching -----

    private async void OnLaunchClick(object sender, RoutedEventArgs e) => await LaunchSelectedAsync();

    private async void OnListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (AccountList.SelectedItem is Account) await LaunchSelectedAsync();
    }

    private async Task LaunchSelectedAsync()
    {
        var selected = SelectedAccounts();
        if (selected.Count == 0 || _busy) return;

        if (selected.Count > 1 && !MultiInstance.IsEnabled)
        {
            var r = MessageBox.Show(this,
                "Multi-instance is off, so each new client will close the one before it.\n\nLaunch anyway?",
                "Reprole", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return;
        }

        SetBusy(true);
        try
        {
            for (var i = 0; i < selected.Count; i++)
            {
                var account = selected[i];
                account.Status = "Launching…";
                SetStatus($"Launching {account.Label} ({i + 1}/{selected.Count})…");
                try
                {
                    await RobloxLauncher.LaunchAsync(account);
                    account.LastLaunched = DateTime.Now;
                    account.Status = "Launched";
                }
                catch (Exception ex)
                {
                    account.Status = ex is InvalidCookieException ? "Login expired" : "Failed";
                    SetStatus($"{account.Label}: {ex.Message}");
                    continue;
                }

                // Give each client time to start before opening the next one.
                if (i < selected.Count - 1)
                    await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, _settings.LaunchDelaySeconds)));
            }
            Save();
            if (selected.All(a => a.Status == "Launched"))
                SetStatus($"Launched {selected.Count} account(s).");
        }
        finally
        {
            SetBusy(false);
        }
    }

    // ----- Adding accounts -----

    private async void OnAddLoginClick(object sender, RoutedEventArgs e)
    {
        var login = new LoginWindow { Owner = this };
        if (login.ShowDialog() == true && login.Cookie != null)
            await AddAccountAsync(login.Cookie);
    }

    private async void OnAddCookieClick(object sender, RoutedEventArgs e)
    {
        var dlg = new InputDialog(
            "Add via cookie",
            "Paste the account's .ROBLOSECURITY cookie.\n" +
            "Anyone with this cookie can log in as you, so never share it.")
        { Owner = this };
        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.Value))
            await AddAccountAsync(dlg.Value);
    }

    private async Task AddAccountAsync(string rawCookie)
    {
        var cookie = RobloxApi.NormalizeCookie(rawCookie);
        SetBusy(true);
        SetStatus("Checking account…");
        try
        {
            var user = await RobloxApi.GetAuthenticatedUserAsync(cookie);
            var existing = _accounts.FirstOrDefault(a => a.UserId == user.Id);
            if (existing != null)
            {
                existing.Cookie = cookie;
                existing.Username = user.Name;
                existing.DisplayName = user.DisplayName;
                existing.Status = "Login updated";
                SetStatus($"Updated the login for {user.Name}.");
            }
            else
            {
                _accounts.Add(new Account
                {
                    UserId = user.Id,
                    Username = user.Name,
                    DisplayName = user.DisplayName,
                    Cookie = cookie,
                    Status = "Added"
                });
                SetStatus($"Added {user.Name}.");
            }
            Save();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Couldn't add account", MessageBoxButton.OK, MessageBoxImage.Warning);
            SetStatus("Ready");
        }
        finally
        {
            SetBusy(false);
        }
    }

    // ----- Managing accounts -----

    private void OnRenameClick(object sender, RoutedEventArgs e)
    {
        if (AccountList.SelectedItem is not Account account) return;
        var dlg = new InputDialog("Set nickname", $"Nickname for {account.Username} (leave empty to clear):", account.Alias)
        { Owner = this };
        if (dlg.ShowDialog() != true) return;
        account.Alias = dlg.Value.Trim();
        Save();
    }

    private async void OnVerifyClick(object sender, RoutedEventArgs e)
    {
        var selected = SelectedAccounts();
        if (selected.Count == 0) return;
        SetBusy(true);
        foreach (var a in selected)
        {
            a.Status = "Checking…";
            try
            {
                var user = await RobloxApi.GetAuthenticatedUserAsync(a.Cookie);
                a.Username = user.Name;
                a.DisplayName = user.DisplayName;
                a.Status = "Logged in";
            }
            catch (InvalidCookieException) { a.Status = "Login expired"; }
            catch (Exception) { a.Status = "Couldn't check"; }
        }
        Save();
        SetStatus("Check complete.");
        SetBusy(false);
    }

    private void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        var selected = SelectedAccounts();
        if (selected.Count == 0) return;
        var names = string.Join(", ", selected.Select(a => a.Label));
        if (MessageBox.Show(this, $"Remove {names} from Reprole?\n\nThis doesn't delete the Roblox account.",
                "Remove account", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        foreach (var a in selected) _accounts.Remove(a);
        Save();
        SetStatus($"Removed {selected.Count} account(s).");
    }

    private void OnCloseAllClick(object sender, RoutedEventArgs e)
    {
        var clients = MultiInstance.RunningClients();
        if (clients.Length == 0) { SetStatus("No Roblox clients are running."); return; }
        if (MessageBox.Show(this, $"Close {clients.Length} Roblox client(s)?", "Close all Roblox",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        foreach (var p in clients)
        {
            try { p.Kill(); } catch (Exception) { /* already gone or access denied */ }
            p.Dispose();
        }
        SetStatus($"Closed {clients.Length} Roblox client(s).");
    }

    private void OnOpenFolderClick(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Storage.Folder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Storage.Folder}\"") { UseShellExecute = true });
    }

    // ----- Helpers -----

    private List<Account> SelectedAccounts() =>
        AccountList.SelectedItems.Cast<Account>().OrderBy(a => _accounts.IndexOf(a)).ToList();

    private void OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => UpdateUi();

    private void Save()
    {
        try { Storage.SaveAccounts(_accounts); }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Couldn't save accounts: {ex.Message}", "Reprole",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        Cursor = busy ? Cursors.AppStarting : null;
        UpdateUi();
    }

    private void UpdateUi()
    {
        var count = AccountList.SelectedItems.Count;
        EmptyHint.Visibility = _accounts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        LaunchButton.IsEnabled = !_busy && count > 0;
        LaunchButton.Content = count > 1 ? $"▶  Launch {count} accounts" : "▶  Launch selected";
        RenameButton.IsEnabled = !_busy && count == 1;
        VerifyButton.IsEnabled = !_busy && count > 0;
        RemoveButton.IsEnabled = !_busy && count > 0;
    }

    private void SetStatus(string text) => StatusText.Text = text;
}
