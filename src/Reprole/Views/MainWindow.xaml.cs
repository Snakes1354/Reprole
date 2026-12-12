using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Reprole.Models;
using Reprole.Services;

namespace Reprole.Views;

public partial class MainWindow : Window
{
    private const int MaxRecentPlaces = 10;

    private readonly ObservableCollection<Account> _accounts = new();
    private readonly ICollectionView _view;
    private AppSettings _settings = new();
    private PerformanceManager? _perf;
    private readonly ClientTracker _tracker = new();
    private readonly AudioMuter _audio = new();
    private readonly DispatcherTimer _monitorTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _presenceTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly Dictionary<long, List<DateTime>> _relaunches = new();
    private string _muteState = "";
    private int _monitorTicks;
    private bool _titlesNamed;
    private bool _closing;
    private UpdateInfo? _update;
    private bool _busy;

    public MainWindow()
    {
        InitializeComponent();
        AccountList.ItemsSource = _accounts;
        _view = CollectionViewSource.GetDefaultView(_accounts);
        _view.Filter = MatchesSearch;
        _accounts.CollectionChanged += (_, _) => UpdateUi();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _settings = Storage.LoadSettings();
        GameBox.ItemsSource = _settings.RecentPlaces.ToList();

        try
        {
            foreach (var a in Storage.LoadAccounts()) _accounts.Add(a);
        }
        catch (CryptographicException)
        {
            MessageBox.Show(this,
                "Saved accounts could not be decrypted. They were probably saved by another Windows user or PC.\n\n" +
                "Import a backup (Settings → Import backup) or add your accounts again.",
                "Reprole", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        if (_settings.MultiInstanceEnabled) SetMultiInstance(true, quiet: true);
        UpdateUi();

        _perf = new PerformanceManager(_settings);
        _tracker.ClientStarted += OnClientStarted;
        _tracker.ClientExited += OnClientExited;
        _monitorTimer.Tick += (_, _) => MonitorClients();
        _monitorTimer.Start();
        MonitorClients();

        _presenceTimer.Tick += async (_, _) => await RefreshPresenceAsync();
        _presenceTimer.Start();

        if (_settings.CheckForUpdates) _ = CheckForUpdatesAsync();

        await RefreshDetailsAsync(_accounts.ToList(), checkLogins: _settings.CheckLoginsOnStartup);
        await RefreshPresenceAsync();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _closing = true;
        _monitorTimer.Stop();
        _presenceTimer.Stop();
        // Put every client back to normal.
        _perf?.Dispose();
        _audio.Dispose();
        _tracker.Dispose();
        // A downloaded update goes in once Reprole has closed.
        if (SelfUpdater.PendingExe != null) SelfUpdater.Install(restart: false);
    }

    // ----- Client monitoring (performance, names, sound, crashes) -----

    private void MonitorClients()
    {
        if (_perf == null) return;
        var processes = Process.GetProcessesByName(PerformanceManager.ProcessName);
        try
        {
            _monitorTicks++;

            try
            {
                _tracker.Tick(processes, _settings.NameClientWindows);
                if (_settings.NameClientWindows) _titlesNamed = true;
                else if (_titlesNamed) { _tracker.ResetTitles(); _titlesNamed = false; }
            }
            catch (Exception) { /* keep monitoring */ }

            try { _perf.Tick(processes); }
            catch (Exception) { /* keep monitoring */ }

            try { UpdateMuting(processes); }
            catch (Exception) { /* no audio device, etc. */ }
        }
        finally
        {
            foreach (var p in processes) p.Dispose();
        }

        if (_perf.ClientCount == 0)
        {
            PerfText.Text = "No clients running";
            return;
        }
        var gb = _perf.TotalMemoryBytes / 1024d / 1024 / 1024;
        var text = $"{_perf.ClientCount} client{(_perf.ClientCount == 1 ? "" : "s")} · {gb:0.0} GB RAM";
        if (_perf.ThrottledCount > 0) text += $" · {_perf.ThrottledCount} turned down";
        PerfText.Text = text;
    }

    private void UpdateMuting(Process[] processes)
    {
        var pids = processes.Select(p => p.Id).ToList();
        var mute = _settings.MuteBackgroundClients && pids.Count >= 2 && _perf!.ActivePid != 0
            ? pids.Where(pid => pid != _perf.ActivePid).ToList()
            : new List<int>();

        // Apply when something changed, and every few seconds to catch clients that just started playing sound.
        var state = string.Join(",", pids.OrderBy(x => x)) + "|" + string.Join(",", mute.OrderBy(x => x));
        if (state == _muteState && _monitorTicks % 3 != 0) return;
        _muteState = state;

        if (mute.Count == 0) _audio.RestoreAll();
        else _audio.Apply(pids, mute);
    }

    private void OnClientStarted(TrackedClient client)
    {
        client.Account.Status = "Running";
    }

    private async void OnClientExited(TrackedClient client, uint exitCode)
    {
        var account = client.Account;
        var crashed = !client.CloseRequested && exitCode != 0;
        account.Status = crashed ? "Crashed" : "Closed";
        if (!crashed || _closing || !_settings.AutoRelaunchOnCrash || !_accounts.Contains(account)) return;

        // At most 3 relaunches per account in 10 minutes, so a broken game can't loop forever.
        if (!_relaunches.TryGetValue(account.UserId, out var history))
            _relaunches[account.UserId] = history = new List<DateTime>();
        history.RemoveAll(t => DateTime.Now - t > TimeSpan.FromMinutes(10));
        if (history.Count >= 3)
        {
            account.Status = "Crashed (not relaunched)";
            SetStatus($"{account.Label} crashed 3 times in 10 minutes, so it won't be relaunched again for now.");
            return;
        }
        history.Add(DateTime.Now);

        account.Status = "Crashed: relaunching…";
        SetStatus($"{account.Label}'s client crashed. Relaunching in 5 seconds…");
        await Task.Delay(TimeSpan.FromSeconds(5));

        // Wait for any launch already in progress.
        for (var i = 0; i < 120 && _busy && !_closing; i++) await Task.Delay(1000);
        if (_closing || _busy) return;
        await LaunchAsync(new List<Account> { account }, client.Target);
    }

    /// <summary>
    /// Puts the server an account is playing in into the Game and Server ID boxes,
    /// so other accounts can be sent to the same server with "Join with selected".
    /// </summary>
    private async void OnUseServerClick(object sender, RoutedEventArgs e)
    {
        if (AccountList.SelectedItems.Count != 1 || AccountList.SelectedItem is not Account a) return;

        if (a.CurrentPlaceId == null)
        {
            // The status may be up to 30 seconds old, so ask once more before giving up.
            SetStatus($"Checking where {a.Label} is…");
            await RefreshPresenceAsync();
        }
        if (a.CurrentPlaceId is not { } placeId)
        {
            MessageBox.Show(this,
                $"{a.Label} isn't in a game right now, or Roblox isn't sharing which game it's in.\n\n" +
                "Make sure Online status is on in Settings and the account is in a game, then try again.",
                "Use this account's server", MessageBoxButton.OK, MessageBoxImage.Information);
            SetStatus("Ready");
            return;
        }

        GameBox.Text = placeId.ToString();
        JobIdBox.Text = a.CurrentGameId ?? "";
        SetStatus(a.CurrentGameId != null
            ? $"Copied {a.Label}'s server. Select other accounts and click Join with selected to put them in the same server."
            : $"Copied {a.Label}'s game, but Roblox didn't share the exact server, so Join will pick any server.");
    }

    private void OnCloseClientClick(object sender, RoutedEventArgs e)
    {
        var closed = 0;
        foreach (var a in SelectedAccounts())
        {
            var client = _tracker.FindByAccount(a);
            if (client == null) continue;
            ClientTracker.Close(client);
            closed++;
        }
        SetStatus(closed == 0
            ? "None of the selected accounts has a client open from Reprole."
            : $"Closed {closed} client(s).");
    }

    // ----- Arranging windows -----

    private void OnArrangeGridClick(object sender, RoutedEventArgs e) => ArrangeWindows(small: false);
    private void OnArrangeSmallClick(object sender, RoutedEventArgs e) => ArrangeWindows(small: true);

    private void ArrangeWindows(bool small)
    {
        // Reprole's clients in account-list order first, then any other Roblox windows.
        var tracked = _tracker.Clients
            .OrderBy(c => _accounts.IndexOf(c.Account))
            .Select(c => c.Pid)
            .ToList();
        var processes = Process.GetProcessesByName(PerformanceManager.ProcessName);
        var others = processes.Select(p => p.Id).Where(pid => !tracked.Contains(pid)).OrderBy(pid => pid);
        foreach (var p in processes) p.Dispose();

        var windows = tracked.Concat(others)
            .Select(Native.FindMainWindow)
            .Where(h => h != IntPtr.Zero)
            .ToList();
        if (windows.Count == 0) { SetStatus("No Roblox windows are open."); return; }

        var area = Native.GetWorkArea();
        int areaW = area.Right - area.Left, areaH = area.Bottom - area.Top;
        int cols, w, h;
        if (small)
        {
            w = 640; h = 400;
            cols = Math.Max(1, areaW / w);
        }
        else
        {
            cols = (int)Math.Ceiling(Math.Sqrt(windows.Count));
            var rows = (int)Math.Ceiling(windows.Count / (double)cols);
            w = areaW / cols;
            h = areaH / rows;
        }

        // In small mode, when the screen is full, start again from the top with a slight offset.
        var rowsThatFit = Math.Max(1, areaH / h);
        for (var i = 0; i < windows.Count; i++)
        {
            int col = i % cols, row = i / cols;
            var layer = small ? row / rowsThatFit : 0;
            var r = small ? row % rowsThatFit : row;
            Native.MoveWindow(windows[i], area.Left + col * w + layer * 30, area.Top + r * h + layer * 30, w, h);
        }
        SetStatus($"Arranged {windows.Count} window(s).");
    }

    // ----- Online status -----

    private async Task RefreshPresenceAsync()
    {
        if (!_settings.ShowOnlineStatus)
        {
            foreach (var a in _accounts)
            {
                a.PresenceType = -1; a.PresenceText = "";
                a.CurrentPlaceId = null; a.CurrentGameId = null;
            }
            return;
        }

        await Task.WhenAll(_accounts.ToList().Select(async a =>
        {
            try
            {
                var presence = await RobloxApi.GetPresenceAsync(a.UserId, a.Cookie);
                if (presence is not { } p) return;
                a.PresenceType = p.Type;
                a.CurrentPlaceId = p.Type == 2 ? p.PlaceId : null;
                a.CurrentGameId = p.Type == 2 ? p.GameId : null;
                a.PresenceText = p.Type switch
                {
                    0 => "Offline",
                    1 => "Online",
                    2 => p.Location != null ? $"In game: {p.Location}" : "In game",
                    3 => p.Location != null ? $"In Studio: {p.Location}" : "In Studio",
                    4 => "Invisible",
                    _ => ""
                };
            }
            catch (Exception) { /* keep the last known status */ }
        }));
    }

    // ----- Updates -----

    private async Task CheckForUpdatesAsync()
    {
        _update = await UpdateChecker.CheckAsync();
        if (_update == null) return;

        // Download it quietly; it's installed when Reprole closes, or now with "Restart now".
        if (_settings.InstallUpdatesAutomatically && await SelfUpdater.DownloadAsync(_update.Version))
        {
            UpdateText.Text = $"Reprole {_update.Version} is ready. It installs when you close Reprole, or restart now.";
            DownloadUpdateButton.Content = "Restart now";
        }
        else
        {
            UpdateText.Text = $"Reprole {_update.Version} is available. You have {UpdateChecker.CurrentVersion.ToString(3)}.";
        }
        UpdateBanner.Visibility = Visibility.Visible;
    }

    private void OnDownloadUpdateClick(object sender, RoutedEventArgs e)
    {
        if (SelfUpdater.PendingExe != null)
        {
            if (Process.GetProcessesByName(PerformanceManager.ProcessName).Length > 0)
            {
                var r = MessageBox.Show(this,
                    "Restarting Reprole turns off multi-instance for a moment. Roblox clients that are open keep running.\n\nRestart now?",
                    "Update Reprole", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (r != MessageBoxResult.Yes) return;
            }
            if (SelfUpdater.Install(restart: true)) { Close(); return; }
        }
        Process.Start(new ProcessStartInfo(_update?.Url ?? UpdateChecker.ReleasesUrl) { UseShellExecute = true });
    }

    private void OnDismissUpdateClick(object sender, RoutedEventArgs e) =>
        UpdateBanner.Visibility = Visibility.Collapsed;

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

    private async void OnLaunchClick(object sender, RoutedEventArgs e) =>
        await LaunchAsync(SelectedAccounts(), target: null);

    private async void OnListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (AccountList.SelectedItem is Account) await LaunchAsync(SelectedAccounts(), target: null);
    }

    private async void OnJoinClick(object sender, RoutedEventArgs e)
    {
        var selected = SelectedAccounts();
        if (selected.Count == 0 || _busy) return;

        var input = GameBox.Text.Trim();
        if (input.Length == 0)
        {
            MessageBox.Show(this, "Type a Place ID or paste a game link in the Game box first.", "Join a game");
            GameBox.Focus();
            return;
        }

        JoinTarget target;
        try
        {
            target = GameLink.Parse(input, JobIdBox.Text);
        }
        catch (FormatException ex)
        {
            MessageBox.Show(this, ex.Message, "Join a game", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SetBusy(true);
        try
        {
            SetStatus("Looking up the game…");
            await RobloxApi.ResolveJoinTargetAsync(target, selected[0].Cookie);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Join a game", MessageBoxButton.OK, MessageBoxImage.Warning);
            SetStatus("Ready");
            return;
        }
        finally
        {
            SetBusy(false);
        }

        _ = RememberPlaceAsync(input, target.PlaceId);
        await LaunchAsync(selected, target);
    }

    private async Task LaunchAsync(List<Account> accounts, JoinTarget? target)
    {
        if (accounts.Count == 0 || _busy) return;

        if (accounts.Count > 1 && !MultiInstance.IsEnabled)
        {
            var r = MessageBox.Show(this,
                "Multi-instance is off, so each new client will close the one before it.\n\nLaunch anyway?",
                "Reprole", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return;
        }

        SetBusy(true);
        var failed = 0;
        try
        {
            for (var i = 0; i < accounts.Count; i++)
            {
                var account = accounts[i];
                account.Status = target == null ? "Launching…" : "Joining…";
                SetStatus($"Launching {account.Label} ({i + 1}/{accounts.Count})…");
                try
                {
                    var trackerId = await RobloxLauncher.LaunchAsync(account, target);
                    _tracker.RegisterLaunch(account, trackerId, target);
                    account.LastLaunched = DateTime.Now;
                    account.Status = target == null ? "Launched" : "Joined game";
                }
                catch (Exception ex)
                {
                    failed++;
                    account.Status = ex is InvalidCookieException ? "Login expired" : "Failed";
                    SetStatus($"{account.Label}: {ex.Message}");
                    continue;
                }

                // Give each client time to start before opening the next one.
                if (i < accounts.Count - 1)
                    await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, _settings.LaunchDelaySeconds)));
            }
            Save();
            _ = RefreshPresenceSoonAsync();
            if (failed == 0) SetStatus($"Launched {accounts.Count} account(s).");
            else if (accounts.Count > 1) SetStatus($"Launched {accounts.Count - failed} of {accounts.Count}; {failed} failed (see Status).");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task RefreshPresenceSoonAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(20));
        if (!_closing) await RefreshPresenceAsync();
    }

    private async Task RememberPlaceAsync(string input, long placeId)
    {
        var existing = _settings.RecentPlaces.FirstOrDefault(p => p.Input == input);
        var name = existing?.Name;
        if (string.IsNullOrEmpty(name) || name.StartsWith("Place "))
            name = await RobloxApi.GetPlaceNameAsync(placeId) ?? $"Place {placeId}";

        _settings.RecentPlaces.RemoveAll(p => p.Input == input);
        _settings.RecentPlaces.Insert(0, new RecentPlace { Input = input, Name = name });
        if (_settings.RecentPlaces.Count > MaxRecentPlaces)
            _settings.RecentPlaces.RemoveRange(MaxRecentPlaces, _settings.RecentPlaces.Count - MaxRecentPlaces);
        Storage.SaveSettings(_settings);

        var text = GameBox.Text;
        GameBox.ItemsSource = _settings.RecentPlaces.ToList();
        GameBox.Text = text;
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
        var cookie = InputDialog.Ask(this, "Add via cookie",
            "Paste the account's .ROBLOSECURITY cookie.\n" +
            "Anyone with this cookie can log in as you, so never share it.");
        if (!string.IsNullOrWhiteSpace(cookie)) await AddAccountAsync(cookie);
    }

    private async Task AddAccountAsync(string rawCookie)
    {
        var cookie = RobloxApi.NormalizeCookie(rawCookie);
        SetBusy(true);
        SetStatus("Checking account…");
        Account account;
        try
        {
            var user = await RobloxApi.GetAuthenticatedUserAsync(cookie);
            var existing = _accounts.FirstOrDefault(a => a.UserId == user.Id);
            if (existing != null)
            {
                account = existing;
                existing.Cookie = cookie;
                existing.Username = user.Name;
                existing.DisplayName = user.DisplayName;
                existing.Status = "Login updated";
                SetStatus($"Updated the login for {user.Name}.");
            }
            else
            {
                account = new Account
                {
                    UserId = user.Id,
                    Username = user.Name,
                    DisplayName = user.DisplayName,
                    Cookie = cookie,
                    Status = "Added"
                };
                _accounts.Add(account);
                SetStatus($"Added {user.Name}.");
            }
            Save();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Couldn't add account", MessageBoxButton.OK, MessageBoxImage.Warning);
            SetStatus("Ready");
            return;
        }
        finally
        {
            SetBusy(false);
        }

        AccountList.SelectedItem = account;
        AccountList.ScrollIntoView(account);
        await RefreshDetailsAsync(new List<Account> { account }, checkLogins: false);
        account.Robux = await SafeRobuxAsync(account);
    }

    // ----- Account details (avatar, login, Robux) -----

    private async Task RefreshDetailsAsync(List<Account> accounts, bool checkLogins)
    {
        if (accounts.Count == 0) return;

        try
        {
            var avatars = await RobloxApi.GetAvatarUrlsAsync(accounts.Select(a => a.UserId));
            foreach (var a in accounts)
                if (avatars.TryGetValue(a.UserId, out var url)) a.AvatarUrl = url;
        }
        catch (Exception) { /* avatars are optional */ }

        if (!checkLogins) return;

        foreach (var a in accounts) a.Status = "Checking…";
        await Task.WhenAll(accounts.Select(VerifyAsync));
        Save();

        var expired = accounts.Count(a => a.Status == "Login expired");
        SetStatus(expired == 0
            ? $"All {accounts.Count} login(s) are working."
            : $"{expired} login(s) have expired. Add those accounts again to refresh them.");
    }

    private static async Task VerifyAsync(Account a)
    {
        try
        {
            var user = await RobloxApi.GetAuthenticatedUserAsync(a.Cookie);
            a.Username = user.Name;
            a.DisplayName = user.DisplayName;
            a.Status = "Logged in";
            a.Robux = await SafeRobuxAsync(a);
        }
        catch (InvalidCookieException) { a.Status = "Login expired"; }
        catch (Exception) { a.Status = "Couldn't check"; }
    }

    private static async Task<long?> SafeRobuxAsync(Account a)
    {
        try { return await RobloxApi.GetRobuxAsync(a.UserId, a.Cookie); }
        catch (Exception) { return null; }
    }

    // ----- Managing accounts -----

    private void OnRenameClick(object sender, RoutedEventArgs e)
    {
        if (AccountList.SelectedItems.Count != 1 || AccountList.SelectedItem is not Account account) return;
        var alias = InputDialog.Ask(this, "Set nickname",
            $"Nickname for {account.Username} (leave empty to clear):", account.Alias);
        if (alias == null) return;
        account.Alias = alias.Trim();
        Save();
        _view.Refresh();
    }

    private async void OnVerifyClick(object sender, RoutedEventArgs e)
    {
        var selected = SelectedAccounts();
        if (selected.Count == 0 || _busy) return;
        SetBusy(true);
        try { await RefreshDetailsAsync(selected, checkLogins: true); }
        finally { SetBusy(false); }
    }

    private void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        var selected = SelectedAccounts();
        if (selected.Count == 0 || _busy) return;
        var names = string.Join(", ", selected.Select(a => a.Label));
        if (MessageBox.Show(this, $"Remove {names} from Reprole?\n\nThis doesn't delete the Roblox account.",
                "Remove account", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        foreach (var a in selected) _accounts.Remove(a);
        Save();
        SetStatus($"Removed {selected.Count} account(s).");
    }

    private void OnCopyUsernameClick(object sender, RoutedEventArgs e)
    {
        var selected = SelectedAccounts();
        if (selected.Count == 0) return;
        Clipboard.SetText(string.Join(Environment.NewLine, selected.Select(a => a.Username)));
        SetStatus(selected.Count == 1 ? $"Copied {selected[0].Username}." : $"Copied {selected.Count} usernames.");
    }

    private void OnOpenProfileClick(object sender, RoutedEventArgs e)
    {
        foreach (var a in SelectedAccounts().Take(5))
            Process.Start(new ProcessStartInfo($"https://www.roblox.com/users/{a.UserId}/profile") { UseShellExecute = true });
    }

    private void OnMoveUpClick(object sender, RoutedEventArgs e) => MoveSelected(-1);
    private void OnMoveDownClick(object sender, RoutedEventArgs e) => MoveSelected(+1);

    private void MoveSelected(int direction)
    {
        if (AccountList.SelectedItems.Count != 1 || AccountList.SelectedItem is not Account a) return;
        var from = _accounts.IndexOf(a);
        var to = from + direction;
        if (to < 0 || to >= _accounts.Count) return;
        _accounts.Move(from, to);
        AccountList.SelectedItem = a;
        Save();
    }

    private void OnCloseAllClick(object sender, RoutedEventArgs e)
    {
        var clients = MultiInstance.RunningClients();
        if (clients.Length == 0) { SetStatus("No Roblox clients are running."); return; }
        if (MessageBox.Show(this, $"Close {clients.Length} Roblox client(s)?", "Close all Roblox",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        _tracker.MarkAllCloseRequested();
        foreach (var p in clients)
        {
            try { p.Kill(); } catch (Exception) { /* already gone or access denied */ }
            p.Dispose();
        }
        SetStatus($"Closed {clients.Length} Roblox client(s).");
    }

    private async void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        var dlg = new SettingsWindow(_settings, _accounts) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            _perf?.Invalidate();
            _muteState = "";
            await RefreshPresenceAsync();
        }
        if (dlg.Imported.Count > 0)
            await RefreshDetailsAsync(dlg.Imported, checkLogins: true);
    }

    // ----- Search -----

    private void OnSearchChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        _view.Refresh();
        UpdateUi();
    }

    private bool MatchesSearch(object item)
    {
        var q = SearchBox?.Text.Trim();
        if (string.IsNullOrEmpty(q) || item is not Account a) return true;
        return a.Label.Contains(q, StringComparison.OrdinalIgnoreCase)
               || a.Username.Contains(q, StringComparison.OrdinalIgnoreCase)
               || a.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
               || a.UserId.ToString().Contains(q);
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
        JoinButton.IsEnabled = !_busy && count > 0;
        JoinButton.Content = count > 1 ? $"Join with {count} accounts" : "Join with selected";
        RenameButton.IsEnabled = !_busy && count == 1;
        VerifyButton.IsEnabled = !_busy && count > 0;
        RemoveButton.IsEnabled = !_busy && count > 0;

        var shown = _view.Cast<object>().Count();
        CountText.Text = shown == _accounts.Count
            ? $"{_accounts.Count} account(s)"
            : $"{shown} of {_accounts.Count}";
    }

    private void SetStatus(string text) => StatusText.Text = text;
}
