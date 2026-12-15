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
    private readonly RobloxLogWatcher _logs = new();
    private DiscordNotifier? _discord;
    private AntiAfk? _antiAfk;
    private int _lastMinimizeActive;
    private readonly DispatcherTimer _monitorTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _presenceTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly Dictionary<long, List<DateTime>> _relaunches = new();
    private string _muteState = "";
    private int _monitorTicks;
    private bool _titlesNamed;
    private bool _closing;
    private DateTime _lastLaunchAt = DateTime.MinValue;
    private bool _warnedSingleInstance;
    private UpdateInfo? _update;
    private bool _installingUpdate;
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromMinutes(30) };
    private bool _updateErrorLogged;
    private bool _accountsLoaded;
    private readonly DispatcherTimer _followTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    private bool _following;
    private string? _pendingMainJob;
    private string? _lastFollowedJob;
    private readonly Dictionary<int, bool> _pinned = new();
    private bool _locked;
    private DateTime _lastUserInput = DateTime.Now;
    private readonly SemaphoreSlim _unlockGate = new(1, 1);
    private DateTime _lastUnlockScan = DateTime.MinValue;
    private int _lastUnlockProcessCount = -1;
    private readonly HashSet<int> _unlockedPids = new();
    private readonly HashSet<int> _unlockFailuresLogged = new();
    private readonly HashSet<int> _diagnosedPids = new();
    /// <summary>Whether new clients turn out to create the lock (then each launch waits until it's removed).</summary>
    private bool? _clientsCreateLock;
    private bool _busy;

    public MainWindow()
    {
        InitializeComponent();
        Title = $"Reprole {UpdateChecker.CurrentVersion.ToString(3)}";
        AccountList.ItemsSource = _accounts;
        _view = CollectionViewSource.GetDefaultView(_accounts);
        _view.Filter = MatchesSearch;
        _accounts.CollectionChanged += (_, _) => UpdateUi();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _settings = Storage.LoadSettings();
        if (_settings.SettingsVersion < 1)
        {
            // Auto-minimize used to be on by default, which hid every client but the one in use,
            // so you couldn't play several side by side. Turn it off once; it can be turned back on.
            var wasOn = _settings.AutoMinimizeBackground;
            _settings.AutoMinimizeBackground = false;
            _settings.SettingsVersion = 1;
            Storage.SaveSettings(_settings);
            if (wasOn) ActivityLog.Add(ActivityType.Info,
                "Auto-minimize was turned off so several Roblox windows can stay on screen. Turn it back on in Settings → Windows.");
        }
        GameBox.ItemsSource = _settings.RecentPlaces.ToList();
        FavoritesBar.ItemsSource = _favorites;
        RefreshFavorites();
        _ = RefreshFavoriteIconsAsync();

        try
        {
            foreach (var a in Storage.LoadAccounts()) _accounts.Add(a);
            _accountsLoaded = true;
            foreach (var a in _accounts.Concat(Storage.Removed)) a.AvatarImage = AvatarCache.LoadCached(a.UserId);
            AvatarCache.DeleteOthers(_accounts.Concat(Storage.Removed).Select(a => a.UserId).ToHashSet());
            _ = Task.Run(Storage.DailyBackup);
        }
        catch (CryptographicException)
        {
            // Keep the unreadable file (don't overwrite it) and start with no accounts.
            string kept = "";
            try { kept = "\n\nThe unreadable file was kept as " + Path.GetFileName(Storage.SetAccountsFileAside("unreadable")) + "."; }
            catch (Exception) { }
            _accountsLoaded = !Storage.AccountsFileExists;
            MessageBox.Show(this,
                "Saved accounts could not be decrypted. They were probably saved by another Windows user or PC.\n\n" +
                "Import a backup (Settings → Backup → Import backup) or add your accounts again." + kept,
                "Reprole", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            // Never save over accounts that couldn't be opened.
            MessageBox.Show(this, $"Saved accounts couldn't be opened: {ex.Message}\n\nReprole won't change them until it's restarted.",
                "Reprole", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        UpdateLockUi();

        SameServerBox.IsChecked = _settings.SameServerForAll;
        RefreshGroupFilter();

        if (_settings.MultiInstanceEnabled) SetMultiInstance(true, quiet: true);
        UpdateMultiInstanceUi();
        UpdateUi();

        _perf = new PerformanceManager(_settings);
        _discord = new DiscordNotifier(_settings);
        _antiAfk = new AntiAfk(_settings);
        _tracker.ClientStarted += OnClientStarted;
        _tracker.ClientExited += OnClientExited;
        _logs.Disconnected += OnClientDisconnected;

        // What was running last time (read before it's updated), for "restore last session".
        var previousSession = Storage.LoadSession();
        Storage.SaveSession(new LastSession { SavedAt = DateTime.Now }); // offered once; this run records afresh
        Application.Current.SessionEnding += (_, _) =>
        {
            // Windows is shutting down or restarting: remember what's running before it's all closed.
            UpdateSession(endedWithWindows: true);
            _sessionEnding = true;
        };

        // Recognise clients that were still open when Reprole was last closed.
        var adopted = 0;
        foreach (var saved in Storage.LoadClients())
        {
            var account = _accounts.FirstOrDefault(a => a.UserId == saved.UserId);
            if (account != null && _tracker.Adopt(saved, account)) adopted++;
        }
        if (adopted > 0) ActivityLog.Add(ActivityType.Info, $"Found {adopted} client(s) still open from last time.");
        ActivityLog.Add(ActivityType.Info, $"Reprole {UpdateChecker.CurrentVersion.ToString(3)} started.");

        _monitorTimer.Tick += (_, _) => MonitorClients();
        _monitorTimer.Start();
        _tagTimer.Tick += (_, _) => UpdateNameTags();
        _tagTimer.Start();
        MonitorClients();

        _presenceTimer.Tick += async (_, _) => await RefreshPresenceAsync();
        _presenceTimer.Start();

        if (App.JustUpdated)
        {
            var v = UpdateChecker.CurrentVersion.ToString(3);
            ActivityLog.Add(ActivityType.Info, $"Updated to Reprole {v}.");
            SetStatus($"Updated to Reprole {v}. Your Roblox clients kept running.");
        }
        if (!App.StartLocked) _ = Dispatcher.BeginInvoke(ShowWhatsNewIfUpdated, DispatcherPriority.ApplicationIdle);
        if (!App.StartLocked && _accountsLoaded && ShouldOfferSession(previousSession))
            _ = Dispatcher.BeginInvoke(async () => await OfferRestoreSessionAsync(previousSession), DispatcherPriority.ApplicationIdle);
        if (!App.StartLocked && !_settings.SeenGuide && _accounts.Count == 0 && _accountsLoaded)
            _ = Dispatcher.BeginInvoke(ShowGuide, DispatcherPriority.ApplicationIdle);

        UpdateMainBadges();
        _followTimer.Tick += async (_, _) => await FollowMainAsync();
        _followTimer.Start();

        if (App.StartLocked) _ = Dispatcher.BeginInvoke(LockNow);
        else _ = Dispatcher.BeginInvoke(OfferMasterPasswordOnce);

        _updateTimer.Tick += async (_, _) => { if (_settings.CheckForUpdates) await CheckForUpdatesAsync(manual: false); };
        _updateTimer.Start();
        if (_settings.CheckForUpdates) _ = CheckForUpdatesAsync(manual: false);

        await RefreshDetailsAsync(_accounts.ToList(), checkLogins: _settings.CheckLoginsOnStartup);
        if (_settings.CheckLoginsOnStartup && _accounts.Count > 0)
        {
            _settings.LastLoginCheck = DateTime.Now;
            Storage.SaveSettings(_settings);
            var problems = _accounts.Where(a => a.Status == "Login expired" || a.IsBanned)
                .Select(a => (a, a.IsBanned ? (a.BanStatus == "Terminated" ? "terminated" : "banned") : "login expired")).ToList();
            if (problems.Count > 0) ShowAccountAlert(problems);
        }
        await RefreshPresenceAsync();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _closing = true;
        _monitorTimer.Stop();
        _tagTimer.Stop();
        foreach (var tag in _tags.Values) tag.CloseQuietly();
        _tags.Clear();
        _presenceTimer.Stop();
        _updateTimer.Stop();
        _followTimer.Stop();
        AccruePlaytime();
        Storage.SaveClients(_tracker.Snapshot());
        try { if (!_sessionEnding) UpdateSession(closing: true); } catch (Exception) { }
        Save();
        // Put every client back to normal.
        _perf?.Dispose();
        _audio.Dispose();
        _tracker.Dispose();
    }

    // ----- Client monitoring (performance, names, sound, crashes) -----

    private void MonitorClients()
    {
        if (_perf == null) return;
        var processes = Process.GetProcessesByName(PerformanceManager.ProcessName);
        try
        {
            _monitorTicks++;

            if (_monitorTicks % 5 == 0) CheckAutoLock();
            if (_monitorTicks % 60 == 0 && _settings.LoginCheckHours > 0 &&
                DateTime.Now - _settings.LastLoginCheck >= TimeSpan.FromHours(_settings.LoginCheckHours))
                _ = BackgroundLoginCheckAsync();
            if (_monitorTicks % 3 == 0)
            {
                try { ApplyPins(); }
                catch (Exception) { /* keep monitoring */ }
            }

            // Remove Roblox's one-window lock from running clients: often just after a launch or a
            // change in clients, otherwise every 30 seconds.
            if (MultiInstance.State != MultiInstanceState.Off && processes.Length > 0)
            {
                var soon = DateTime.Now - _lastLaunchAt < TimeSpan.FromSeconds(90) ||
                           processes.Length != _lastUnlockProcessCount || MultiInstance.State == MultiInstanceState.Waiting;
                if (DateTime.Now - _lastUnlockScan > TimeSpan.FromSeconds(soon ? 2 : 30))
                {
                    _lastUnlockProcessCount = processes.Length;
                    _ = UnlockClientsAsync(wait: false);
                }
            }

            if (MultiInstance.State == MultiInstanceState.Waiting && processes.Length == 0 && MultiInstance.TryActivate())
            {
                UpdateMultiInstanceUi();
                SetStatus("Multi-instance is on now: you can open as many Roblox clients as you like.");
                ActivityLog.Add(ActivityType.Info, "Multi-instance turned on.");
            }

            try
            {
                _tracker.Tick(processes, _settings.NameClientWindows);
                if (_settings.NameClientWindows) _titlesNamed = true;
                else if (_titlesNamed) { _tracker.ResetTitles(); _titlesNamed = false; }
            }
            catch (Exception) { /* keep monitoring */ }

            // While anti-AFK briefly moves focus between windows, don't treat that as you switching clients.
            if (_antiAfk?.IsBusy != true)
            {
                try { _perf.Tick(processes); }
                catch (Exception) { /* keep monitoring */ }

                try { AutoMinimize(processes); }
                catch (Exception) { /* keep monitoring */ }
            }

            if (_monitorTicks % 3600 == 0 && _accountsLoaded) _ = Task.Run(Storage.DailyBackup);
            if (_monitorTicks % 60 == 0 && _outage != ConnectionState.Ok) _ = RecheckOutageAsync();

            if (_monitorTicks % 10 == 0)
            {
                try { UpdateSession(); }
                catch (Exception) { /* best-effort */ }
            }

            if (_monitorTicks % 3 == 0)
            {
                try { UpdateGameNames(); }
                catch (Exception) { /* titles are cosmetic */ }
            }

            if (_monitorTicks % FrozenCheckSeconds == 0)
            {
                try { CheckFrozenClients(); }
                catch (Exception) { /* keep monitoring */ }
                try { CheckStuckClients(); }
                catch (Exception) { /* keep monitoring */ }
            }

            if (_antiAfk != null && !_antiAfk.IsBusy)
                _ = RunAntiAfkAsync(processes.Select(p => p.Id).ToList(), PerformanceManager.GetForegroundPid());

            try { UpdateMuting(processes); }
            catch (Exception) { /* no audio device, etc. */ }

            try
            {
                if (_monitorTicks % 2 == 0)
                    _logs.Tick(_tracker.Clients.Select(c => (c.Pid, c.StartTime)).ToList());
            }
            catch (Exception) { /* keep monitoring */ }

            AccruePlaytime();
            if (_monitorTicks % 60 == 0 && _tracker.Clients.Any())
            {
                Storage.SaveClients(_tracker.Snapshot());
                Save();
            }
        }
        finally
        {
            foreach (var p in processes) p.Dispose();
        }

        UpdateTotals();

        if (_perf.ClientCount == 0)
        {
            PerfText.Text = "No clients running";
            return;
        }
        var gb = _perf.TotalMemoryBytes / 1024d / 1024 / 1024;
        var text = $"{_perf.ClientCount} client{(_perf.ClientCount == 1 ? "" : "s")} · {gb:0.0} GB RAM";
        if (_perf.ThrottledCount > 0) text += $" · {_perf.ThrottledCount} turned down";
        if (_settings.AntiAfkEnabled && _antiAfk != null && _antiAfk.NextRun != DateTime.MaxValue)
        {
            var mins = Math.Max(0, (int)Math.Ceiling((_antiAfk.NextRun - DateTime.Now).TotalMinutes));
            text += $" · anti-AFK in {mins} min";
        }
        PerfText.Text = text;
    }

    private async Task RunAntiAfkAsync(List<int> pids, int foregroundPid)
    {
        try
        {
            var nudged = await _antiAfk!.TickAsync(pids, foregroundPid);
            if (nudged > 0) SetStatus($"Anti-AFK: pressed a key in {nudged} client(s) so Roblox doesn't kick them.");
        }
        catch (Exception ex)
        {
            ActivityLog.Add(ActivityType.Error, $"Anti-AFK failed: {ex.Message}");
        }
    }

    /// <summary>When you switch to a Roblox client, minimizes the others (they then use far less GPU).</summary>
    private void AutoMinimize(Process[] processes)
    {
        var active = _perf!.ActivePid;
        if (!_settings.AutoMinimizeBackground || processes.Length < 2 || active == 0)
        {
            _lastMinimizeActive = active;
            return;
        }
        if (active == _lastMinimizeActive) return; // only act when you switch clients
        _lastMinimizeActive = active;

        foreach (var p in processes)
        {
            if (p.Id == active) continue;
            if (_tracker.Clients.Any(c => c.Pid == p.Id && c.Account.PinOnTop)) continue; // pinned windows stay up
            var hwnd = Native.FindMainWindow(p.Id);
            if (hwnd != IntPtr.Zero && !Native.IsIconic(hwnd))
                Native.ShowWindowCmd(hwnd, Native.SW_SHOWMINNOACTIVE);
        }
    }

    // ----- Totals -----

    private void UpdateTotals()
    {
        var inGame = _accounts.Count(a => a.PresenceType == 2);
        var online = _accounts.Count(a => a.PresenceType is 1 or 3);
        var robux = _accounts.Sum(a => a.Robux ?? 0);
        var today = TimeSpan.FromSeconds(_accounts
            .Where(a => a.PlaytimeDay == DateTime.Today)
            .Sum(a => a.PlaytimeTodaySeconds));
        var banned = _accounts.Count(a => a.IsBanned);
        var expired = _accounts.Count(a => a.Status == "Login expired");

        var key = $"{_accounts.Count}|{inGame}|{online}|{robux}|{(int)today.TotalMinutes}|{banned}|{expired}";
        if (key == _totalsKey) return;
        _totalsKey = key;

        var muted = (System.Windows.Media.Brush)FindResource("Muted");
        SummaryText.Inlines.Clear();
        void Add(string text, System.Windows.Media.Brush? brush = null, bool bold = false)
        {
            if (SummaryText.Inlines.Count > 0)
                SummaryText.Inlines.Add(new System.Windows.Documents.Run("   •   ") { Foreground = muted });
            SummaryText.Inlines.Add(new System.Windows.Documents.Run(text)
            {
                Foreground = brush ?? (System.Windows.Media.Brush)FindResource("Text"),
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
            });
        }

        Add($"{_accounts.Count} account{(_accounts.Count == 1 ? "" : "s")}");
        if (inGame > 0) Add($"{inGame} in game", new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E)));
        if (online > 0) Add($"{online} online", new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6)));
        Add($"R$ {robux:N0} total");
        Add($"{(today.TotalHours >= 1 ? $"{(int)today.TotalHours}h {today.Minutes:00}m" : $"{today.Minutes}m")} played today");
        if (banned > 0) Add($"{banned} banned", new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D)), bold: true);
        if (expired > 0) Add($"{expired} login{(expired == 1 ? "" : "s")} expired", new SolidColorBrush(Color.FromRgb(0xA8, 0x55, 0xF7)), bold: true);
    }

    private string _totalsKey = "";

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
        client.Account.SessionStart ??= client.StartTime;
        Storage.SaveClients(_tracker.Snapshot());
    }

    /// <summary>Counts time with a client open towards each account's playtime.</summary>
    private void AccruePlaytime()
    {
        var now = DateTime.Now;
        foreach (var c in _tracker.Clients)
        {
            var delta = now - c.LastAccrual;
            if (delta > TimeSpan.Zero) c.Account.AddPlaytime(delta);
            c.LastAccrual = now;
        }
    }

    private async void OnClientExited(TrackedClient client, uint exitCode)
    {
        var account = client.Account;
        var delta = DateTime.Now - client.LastAccrual;
        if (delta > TimeSpan.Zero) account.AddPlaytime(delta);
        if (_tracker.FindByAccount(account) == null) account.SessionStart = null;
        Storage.SaveClients(_tracker.Snapshot());
        Save();

        var crashed = !client.CloseRequested && exitCode != 0;
        account.Status = crashed ? "Crashed" : "Closed";
        if (!GraphicsProfile.For(account, _settings).IsNormal) _ = RestoreGraphicsLaterAsync();

        // A client that quietly closes right after another one was launched means Roblox's
        // single-instance check still won.
        if (!client.CloseRequested && exitCode == 0 && _lastLaunchAt > client.StartTime &&
            DateTime.Now - _lastLaunchAt < TimeSpan.FromSeconds(30) && !_warnedSingleInstance)
        {
            _warnedSingleInstance = true;
            account.Status = "Closed by Roblox";
            var msg = MultiInstance.IsEnabled
                ? "Roblox closed this client when the next one opened, even though multi-instance is on. " +
                  "A Roblox update may have changed how it blocks extra clients; check for a Reprole update."
                : "Roblox closed this client when the next one opened. Turn on multi-instance (top right) " +
                  "and close all Roblox windows first.";
            ActivityLog.Add(ActivityType.Error, msg, account);
            SetStatus(msg);
        }
        if (!crashed || _closing) return;

        string crashText;
        try { crashText = CrashInfo.Describe(exitCode, _logs.GetLogPath(client.Pid)); }
        catch (Exception) { crashText = $"Client crashed (exit code 0x{exitCode:X})."; }
        ActivityLog.Add(ActivityType.Crash, crashText, account);
        if (!_settings.AutoRelaunchOnCrash || !_accounts.Contains(account)) return;
        await RelaunchAsync(account, client.Target, "crashed");
    }

    private async void OnClientDisconnected(int pid, long placeId, string reason)
    {
        var client = _tracker.Clients.FirstOrDefault(c => c.Pid == pid);
        if (client == null || _closing) return;
        var account = client.Account;
        account.Status = "Disconnected";
        ActivityLog.Add(ActivityType.Disconnect, reason, account);

        if (!_settings.AutoRejoinOnDisconnect || !_accounts.Contains(account)) return;

        // Rejoin the same game; private servers keep their original link.
        var target = client.Target is { IsPrivateServer: true } || placeId <= 0
            ? client.Target
            : new JoinTarget { PlaceId = placeId };

        ClientTracker.Close(client);
        await RelaunchAsync(account, target, "was disconnected");
    }

    private const int FrozenCheckSeconds = 5;

    // ----- Game names in window titles -----

    private readonly Dictionary<long, string?> _placeNames = new(); // null: being looked up, or not found

    /// <summary>Works out which game each client is in, for its window title.</summary>
    private void UpdateGameNames()
    {
        foreach (var c in _tracker.Clients)
        {
            var placeId = _settings.ShowGameInTitle && _logs.GetJobId(c.Pid) != null ? _logs.GetPlaceId(c.Pid) : 0;
            if (placeId <= 0) { c.GameName = null; continue; }
            if (_placeNames.TryGetValue(placeId, out var name)) { c.GameName = name; continue; }

            // Names Reprole already knows, then Roblox.
            var known = _settings.RecentPlaces.FirstOrDefault(p => p.PlaceId == placeId && !p.Name.StartsWith("Place "))?.Name;
            if (known != null) { _placeNames[placeId] = c.GameName = ShortGameName(known); continue; }
            _placeNames[placeId] = null;
            _ = LookUpPlaceNameAsync(placeId);
        }
    }

    private async Task LookUpPlaceNameAsync(long placeId)
    {
        var name = await RobloxApi.GetPlaceNameAsync(placeId);
        if (name != null)
        {
            _placeNames[placeId] = ShortGameName(name);
            return;
        }
        await Task.Delay(TimeSpan.FromMinutes(5)); // try again later
        _placeNames.Remove(placeId);
    }

    private static string ShortGameName(string name)
    {
        name = name.Trim();
        return name.Length > 40 ? name[..39].TrimEnd() + "…" : name;
    }

    /// <summary>The game a client is in, to reopen it there (private servers keep their link; null: the home screen).</summary>
    private JoinTarget? TargetToRejoin(TrackedClient client)
    {
        if (client.Target is { IsPrivateServer: true }) return client.Target;
        var placeId = client.Account.ServerPlaceId > 0 ? client.Account.ServerPlaceId : _logs.GetPlaceId(client.Pid);
        return placeId > 0 ? new JoinTarget { PlaceId = placeId } : client.Target;
    }

    // ----- Roblox outages -----

    private ConnectionState _outage = ConnectionState.Ok;
    private DateTime _outageCheckedAt;
    private Task<ConnectionState>? _outageCheck; // shared, so many disconnects at once make one check
    private DateTime _outageSince;
    private readonly List<(Account Account, JoinTarget? Target, string What)> _waitingRelaunches = new();

    /// <summary>
    /// Whether Roblox or the internet is down right now. Checks at most every 30 seconds; during an
    /// outage the answer stays "down" until the regular recheck sees it's back.
    /// </summary>
    private async Task<bool> IsOutageAsync()
    {
        if (_outage != ConnectionState.Ok) return true;
        if (_outageCheck == null || DateTime.Now - _outageCheckedAt >= TimeSpan.FromSeconds(30))
        {
            _outageCheckedAt = DateTime.Now;
            _outageCheck = OutageCheck.CheckAsync();
        }
        var state = await _outageCheck;
        if (state != ConnectionState.Ok && _outage == ConnectionState.Ok && _outageCheckedAt > _outageSince) EnterOutage(state);
        return _outage != ConnectionState.Ok;
    }

    private void EnterOutage(ConnectionState state)
    {
        _outage = state;
        _outageSince = DateTime.Now;
        var msg = state == ConnectionState.InternetDown
            ? "Your internet connection seems to be down"
            : "Roblox seems to be down (its servers aren't answering, but your internet works)";
        OutageText.Text = $"{msg}. Auto-relaunch is waiting and will carry on by itself when it's back. Checking every minute…";
        OutageBanner.Visibility = Visibility.Visible;
        SetStatus(msg + ".");
        ActivityLog.Add(ActivityType.Disconnect, msg + ". Auto-relaunch paused until it's back.");
        try { Native.FlashTaskbar(new System.Windows.Interop.WindowInteropHelper(this).Handle); } catch (Exception) { }
    }

    private async Task RecheckOutageAsync()
    {
        if (_outage == ConnectionState.Ok) return;
        var state = await OutageCheck.CheckAsync();
        if (_outage == ConnectionState.Ok) return; // another check already saw it come back
        _outageCheckedAt = DateTime.Now;
        if (state == ConnectionState.Ok)
        {
            var was = _outage;
            _outage = ConnectionState.Ok;
            _outageCheck = null;
            OutageBanner.Visibility = Visibility.Collapsed;
            var minutes = Math.Max(1, (int)Math.Round((DateTime.Now - _outageSince).TotalMinutes));
            var what = was == ConnectionState.InternetDown ? "Your internet" : "Roblox";
            ActivityLog.Add(ActivityType.Info, $"{what} is back after about {minutes} minute(s).");

            var waiting = _waitingRelaunches.ToList();
            _waitingRelaunches.Clear();
            SetStatus(waiting.Count > 0 ? $"{what} is back. Relaunching {waiting.Count} account(s)…" : $"{what} is back.");
            foreach (var (account, target, reason) in waiting)
            {
                if (_closing || _outage != ConnectionState.Ok) break;
                if (!_accounts.Contains(account) || _tracker.FindByAccount(account) != null) continue; // removed, or opened since
                await RelaunchAsync(account, target, reason);
            }
        }
        else if (state != _outage)
        {
            EnterOutage(state); // changed between "Roblox down" and "internet down"
        }
    }

    private async void OnOutageCheckClick(object sender, RoutedEventArgs e)
    {
        var text = OutageText.Text;
        OutageText.Text = "Checking…";
        await RecheckOutageAsync();
        if (_outage != ConnectionState.Ok) OutageText.Text = text; // still down
    }

    private void OnOutageStatusClick(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("https://status.roblox.com") { UseShellExecute = true }); }
        catch (Exception) { }
    }

    // ----- Restart all -----

    // ----- Live previews and the guide -----

    private PreviewsWindow? _previews;

    private void OnPreviewsClick(object sender, RoutedEventArgs e)
    {
        if (_previews is { IsLoaded: true })
        {
            if (_previews.WindowState == WindowState.Minimized) _previews.WindowState = WindowState.Normal;
            _previews.Activate();
            return;
        }
        _previews = new PreviewsWindow(
            () => _tracker.Clients.OrderBy(c => _accounts.IndexOf(c.Account))
                .Select(c => (c.Pid, GameWindowOf(c), c.Account)).ToList(),
            a => ShowClientWindow(a),
            _settings.PreviewsOnTop,
            onTop => { _settings.PreviewsOnTop = onTop; Storage.SaveSettings(_settings); }) { Owner = this };
        _previews.Closed += (_, _) => _previews = null;
        _previews.Show();
    }

    /// <summary>A client's Roblox game window (not its splash screen), or zero if it hasn't opened yet.</summary>
    private static IntPtr GameWindowOf(TrackedClient c)
    {
        if (c.Window != IntPtr.Zero && Native.IsWindow(c.Window) && Native.IsGameWindow(c.Window)) return c.Window;
        var hwnd = Native.FindMainWindow(c.Pid);
        if (hwnd == IntPtr.Zero || !Native.IsGameWindow(hwnd)) return IntPtr.Zero;
        c.Window = hwnd;
        return hwnd;
    }

    private void OnGuideClick(object sender, RoutedEventArgs e) => ShowGuide();

    private void ShowGuide()
    {
        if (OwnedWindows.OfType<GuideWindow>().FirstOrDefault() is { } open) { open.Activate(); return; }
        if (!_settings.SeenGuide)
        {
            _settings.SeenGuide = true;
            Storage.SaveSettings(_settings);
        }
        new GuideWindow { Owner = this }.Show();
    }

    private async void OnRestartAllClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var clients = _tracker.Clients.Where(c => _accounts.Contains(c.Account) && !c.CloseRequested).ToList();
        if (clients.Count == 0)
        {
            SetStatus("No Roblox clients opened from Reprole are running.");
            return;
        }
        if (MessageBox.Show(this,
                $"Close all {clients.Count} Roblox client(s) and open them again, each in the game it was in?\n\n" +
                "They rejoin the same game, not necessarily the same server.",
                "Restart all clients", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;

        // Work out where each one goes before closing them. Keep list order.
        var plan = clients.Select(c => (c.Account, Target: TargetToRejoin(c)))
            .OrderBy(p => _accounts.IndexOf(p.Account)).ToList();

        SetBusy(true);
        try
        {
            SetStatus($"Closing {plan.Count} client(s)…");
            ActivityLog.Add(ActivityType.Info, $"Restarting all clients ({plan.Count}).");
            await CloseClientsAndWaitAsync(plan.Select(p => p.Account));

            await LaunchPlanAsync(plan);
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>Launches each account into its own game; accounts going to the same game are launched together.</summary>
    private async Task LaunchPlanAsync(List<(Account Account, JoinTarget? Target)> plan)
    {
        var failed = 0;
        var launched = 0;
        foreach (var group in plan.GroupBy(p => TargetKey(p.Target)))
        {
            if (_stopLaunch || _closing) break;
            if (launched > 0) await DelayUnlessStopped(TimeSpan.FromSeconds(Math.Max(1, _settings.LaunchDelaySeconds)));
            var accounts = group.Select(g => g.Account).ToList();
            failed += await LaunchCoreAsync(accounts, group.First().Target);
            launched += accounts.Count;
        }
        ReportLaunch(plan.Count, failed);
    }

    // ----- Clean Roblox files -----

    private async void OnCleanFilesClick(object sender, RoutedEventArgs e)
    {
        SetStatus("Looking for Roblox files that can go…");
        var groups = await Task.Run(RobloxCleaner.Scan);
        var robloxOpen = RunningClientIds().Count > 0;
        var usable = groups.Where(g => g.Files.Count > 0 && !(g.NeedsRobloxClosed && robloxOpen)).ToList();
        var waiting = groups.Where(g => g.Files.Count > 0 && g.NeedsRobloxClosed && robloxOpen).ToList();

        var lines = groups.Where(g => g.Files.Count > 0).Select(g =>
            $"• {g.Name}: {RobloxCleaner.Size(g.Bytes)} ({g.Files.Count:N0} files), {g.Description}" +
            (g.NeedsRobloxClosed && robloxOpen ? ". Close all Roblox windows first to clean these." : ""));
        if (usable.Count == 0)
        {
            SetStatus("Nothing to clean.");
            MessageBox.Show(this,
                waiting.Count > 0
                    ? "Roblox's cache can only be cleaned while no Roblox windows are open:\n\n" + string.Join("\n", lines)
                    : "Roblox's folders are already tidy. Nothing to clean.",
                "Clean Roblox files", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var total = usable.Sum(g => g.Bytes);
        if (MessageBox.Show(this,
                $"Reprole can free {RobloxCleaner.Size(total)}:\n\n{string.Join("\n", lines)}\n\n" +
                "Roblox makes these again when it needs them; your settings and accounts aren't touched. Delete them?",
                "Clean Roblox files", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            SetStatus("Ready");
            return;
        }

        SetStatus("Cleaning…");
        var (deleted, freed, skipped) = await Task.Run(() => RobloxCleaner.Clean(usable));
        var msg = $"Freed {RobloxCleaner.Size(freed)} ({deleted:N0} files deleted" + (skipped > 0 ? $", {skipped:N0} in use were left" : "") + ").";
        SetStatus(msg);
        ActivityLog.Add(ActivityType.Info, "Cleaned Roblox files: " + msg);
    }

    // ----- Restore last session -----

    private readonly LastSession _session = new();
    private bool _sessionEnding;
    private string _sessionKey = "";

    /// <summary>
    /// Keeps session.json up to date with the accounts that are running and where. Accounts are
    /// dropped 2 minutes after their client closes, so clients Windows closes while shutting down
    /// are still remembered.
    /// </summary>
    private void UpdateSession(bool endedWithWindows = false, bool closing = false)
    {
        if (_sessionEnding || !_accountsLoaded) return;
        var now = DateTime.Now;
        foreach (var c in _tracker.Clients.Where(c => _accounts.Contains(c.Account) && !c.CloseRequested))
        {
            var entry = _session.Clients.FirstOrDefault(e => e.UserId == c.Account.UserId);
            if (entry == null) _session.Clients.Add(entry = new SessionEntry { UserId = c.Account.UserId });
            entry.LastSeen = now;
            entry.Target = TargetToRejoin(c);
        }
        var keepFor = closing ? TimeSpan.Zero : TimeSpan.FromMinutes(2);
        if (!endedWithWindows) _session.Clients.RemoveAll(e => now - e.LastSeen > keepFor);

        var key = endedWithWindows + "|" + string.Join(",", _session.Clients.Select(e => $"{e.UserId}:{TargetKey(e.Target)}"));
        if (key == _sessionKey) return;
        _sessionKey = key;
        _session.SavedAt = now;
        _session.EndedWithWindows = endedWithWindows;
        Storage.SaveSession(_session);
    }

    /// <summary>Whether the PC was restarted (or shut down) while accounts were playing, recently enough to offer them back.</summary>
    private bool ShouldOfferSession(LastSession previous)
    {
        if (!_settings.OfferRestoreSession || previous.Clients.Count == 0) return false;
        if (DateTime.Now - previous.SavedAt > TimeSpan.FromDays(3)) return false;
        var bootTime = DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);
        return previous.EndedWithWindows || bootTime > previous.SavedAt;
    }

    private async Task OfferRestoreSessionAsync(LastSession previous)
    {
        if (_busy || _closing) return;
        var entries = previous.Clients
            .Select(e => (Entry: e, Account: _accounts.FirstOrDefault(a => a.UserId == e.UserId)))
            .Where(x => x.Account != null && _tracker.FindByAccount(x.Account) == null && !x.Account.IsBanned)
            .Select(x => (x.Entry, Account: x.Account!))
            .ToList();
        if (entries.Count == 0) return;

        // Game names for the list.
        var names = new Dictionary<long, string>();
        foreach (var placeId in entries.Select(x => x.Entry.Target?.PlaceId ?? 0).Where(p => p > 0).Distinct())
        {
            var name = _settings.RecentPlaces.FirstOrDefault(p => p.PlaceId == placeId && !p.Name.StartsWith("Place "))?.Name;
            try { name ??= await RobloxApi.GetPlaceNameAsync(placeId); } catch (Exception) { }
            names[placeId] = name ?? $"place {placeId}";
        }
        string DescribeWhere(Account a)
        {
            var t = entries.First(x => x.Account == a).Entry.Target;
            if (t == null || t.PlaceId <= 0) return "home screen";
            var game = names.GetValueOrDefault(t.PlaceId, $"place {t.PlaceId}");
            return t.IsPrivateServer ? $"{game}, private server" : game;
        }

        var picker = new AccountPickerWindow(entries.Select(x => x.Account).ToList(), entries.Select(x => x.Account.UserId).ToList(), "",
            header: $"Your PC restarted while {(entries.Count == 1 ? "this account was" : $"these {entries.Count} accounts were")} playing. " +
                    "Reopen them, each in the game it was in?",
            okText: "Reopen", describe: DescribeWhere, plainDetail: true)
        { Owner = this, Title = "Restore last session" };
        if (picker.ShowDialog() != true) return;

        if (_busy) { SetStatus("Another launch is running. Try again when it's finished."); return; }
        if (await ConfirmLaunchAsync(picker.Picked, askIfMany: false) is not { } ok) return;
        var plan = ok.Select(a => (a, entries.First(x => x.Account == a).Entry.Target)).ToList();
        SetBusy(true);
        try
        {
            ActivityLog.Add(ActivityType.Info, $"Restoring last session: reopening {plan.Count} account(s).");
            await LaunchPlanAsync(plan);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private static string TargetKey(JoinTarget? t) =>
        t == null ? "" : $"{t.PlaceId}|{t.JobId}|{t.LinkCode}|{t.AccessCode}|{t.ShareCode}";

    // ----- What's new and backups -----

    private void ShowWhatsNewIfUpdated()
    {
        var current = UpdateChecker.CurrentVersion;
        Version.TryParse(_settings.LastRunVersion, out var last);
        if (last != null && last >= current) return;

        _settings.LastRunVersion = current.ToString(3);
        Storage.SaveSettings(_settings);
        if (last == null && !App.JustUpdated) return; // a fresh install: nothing to compare with

        var releases = Changelog.Since(last, current);
        if (releases.Count == 0) return;
        new WhatsNewWindow(releases, $"Reprole was updated to {current.ToString(3)}. Here's what's new:") { Owner = this }.Show();
    }

    /// <summary>Restores an automatic backup: puts the file back and restarts Reprole without saving over it.</summary>
    private void RestoreBackupAndRestart(Storage.AutoBackup backup)
    {
        try
        {
            AccruePlaytime();
            Storage.SaveClients(_tracker.Snapshot());
            _accountsLoaded = false; // from now on nothing saves over the restored file
            Storage.RestoreBackup(backup.Path);
            ActivityLog.Add(ActivityType.Info, $"Restored the automatic backup from {backup.When:g}. Restarting.");
            Updater.Restart(locked: false);
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Couldn't restore the backup: {ex.Message}", "Restore backup",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>
    /// Restarts clients whose window has stopped responding for longer than the chosen time.
    /// Checks are counted (not clock time), so a PC waking from sleep doesn't look like a long freeze.
    /// </summary>
    private void CheckFrozenClients()
    {
        if (!_settings.RestartFrozenClients || _closing) return;
        var limit = Math.Max(2, _settings.FrozenSeconds / FrozenCheckSeconds);
        foreach (var client in _tracker.Clients.ToList())
        {
            var hwnd = Native.FindMainWindow(client.Pid);
            if (hwnd != IntPtr.Zero) client.Window = hwnd;
            else if (client.Window != IntPtr.Zero && !Native.IsWindow(client.Window)) client.Window = IntPtr.Zero;

            if (client.Window == IntPtr.Zero || client.CloseRequested || !Native.IsHungAppWindow(client.Window))
            {
                client.FrozenChecks = 0;
                continue;
            }
            if (++client.FrozenChecks < limit) continue;

            client.FrozenChecks = 0;
            _ = RestartFrozenAsync(client);
        }
    }

    /// <summary>When Reprole started; clients opened before that are never treated as stuck.</summary>
    private static readonly DateTime ReproleStarted = Process.GetCurrentProcess().StartTime;

    /// <summary>
    /// Retries clients sent into a game that still haven't got into it after the chosen time
    /// (stuck on the loading screen). Uses the client's log, or the account's online status.
    /// </summary>
    private void CheckStuckClients()
    {
        if (!_settings.RestartStuckClients || _closing) return;
        foreach (var client in _tracker.Clients.ToList())
        {
            if (client.Joined || client.CloseRequested || client.Target == null) continue;
            if (client.StartTime < ReproleStarted) { client.Joined = true; continue; } // can't tell how it got here

            var log = _logs.HasJoinedOrLeft(client.Pid);
            if (log == true || client.Account.PresenceType == 2) { client.Joined = true; continue; }
            if (DateTime.Now - client.StartTime < TimeSpan.FromMinutes(Math.Max(1, _settings.StuckMinutes))) continue;

            // Only act when there's a way to tell: its log, or online status for the account.
            var canTell = log != null || (_settings.ShowOnlineStatus && client.Account.PresenceType >= 0);
            if (!canTell) continue;

            client.Joined = true; // once per client
            _ = RestartStuckAsync(client);
        }
    }

    private async Task RestartStuckAsync(TrackedClient client)
    {
        var account = client.Account;
        var target = client.Target!;
        account.Status = "Stuck joining";
        ActivityLog.Add(ActivityType.Disconnect,
            $"Didn't get into {target.Describe()} within {_settings.StuckMinutes} minute(s), so Reprole closed it.", account);
        ClientTracker.Close(client);
        if (!_accounts.Contains(account)) return;
        await RelaunchAsync(account, target, "got stuck joining");
    }

    private async Task RestartFrozenAsync(TrackedClient client)
    {
        var account = client.Account;
        var seconds = _settings.FrozenSeconds;
        var time = seconds >= 60 ? $"{seconds / 60} minute(s)" : $"{seconds} seconds";
        account.Status = "Frozen";
        ActivityLog.Add(ActivityType.Crash, $"Client froze (Not responding for {time}), so Reprole closed it.", account);

        var target = TargetToRejoin(client);
        ClientTracker.Close(client);
        if (!_accounts.Contains(account)) return;
        await RelaunchAsync(account, target, "froze");
    }

    /// <summary>Reopens an account's client after a crash or disconnect (at most 3 times per 10 minutes).</summary>
    private async Task RelaunchAsync(Account account, JoinTarget? target, string what)
    {
        // If Roblox (or the internet) is down, relaunching would just fail: wait until it's back.
        if (await IsOutageAsync())
        {
            _waitingRelaunches.RemoveAll(w => w.Account == account);
            _waitingRelaunches.Add((account, target, what));
            account.Status = _outage == ConnectionState.InternetDown ? "Waiting for internet" : "Waiting for Roblox";
            return;
        }

        if (!_relaunches.TryGetValue(account.UserId, out var history))
            _relaunches[account.UserId] = history = new List<DateTime>();
        history.RemoveAll(t => DateTime.Now - t > TimeSpan.FromMinutes(10));
        if (history.Count >= 3)
        {
            account.Status = "Stopped relaunching";
            var msg = "Relaunched 3 times in 10 minutes, so Reprole has stopped relaunching this account for now.";
            SetStatus($"{account.Label}: {msg}");
            ActivityLog.Add(ActivityType.Error, msg, account);
            return;
        }
        history.Add(DateTime.Now);

        account.Status = "Relaunching…";
        SetStatus($"{account.Label} {what}. Relaunching in 5 seconds…");
        await Task.Delay(TimeSpan.FromSeconds(5));

        // Wait for any launch already in progress.
        for (var i = 0; i < 120 && _busy && !_closing; i++) await Task.Delay(1000);
        if (_closing || _busy) return;

        ActivityLog.Add(ActivityType.Relaunch,
            target == null ? $"Relaunched after it {what}." : $"Rejoining {target.Describe()} after it {what}.", account);
        await LaunchAsync(new List<Account> { account }, target, interactive: false);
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

    /// <param name="automatic">Arranged by itself after a launch (rather than by the button).</param>
    private void ArrangeWindows(bool small, bool automatic = false)
    {
        // Reprole's clients in account-list order first, then any other Roblox windows.
        var tracked = _tracker.Clients
            .OrderBy(c => _accounts.IndexOf(c.Account))
            .Select(c => c.Pid)
            .ToList();
        // Read the IDs before releasing the processes (ToList), since a released Process has no ID.
        var processes = Process.GetProcessesByName(PerformanceManager.ProcessName);
        var others = processes.Select(p => p.Id).Where(pid => !tracked.Contains(pid)).OrderBy(pid => pid).ToList();
        foreach (var p in processes) p.Dispose();

        var windows = tracked.Concat(others)
            .Select(Native.FindMainWindow)
            .Where(h => h != IntPtr.Zero)
            .ToList();
        if (windows.Count == 0) { if (!automatic) SetStatus("No Roblox windows are open."); return; }

        // Side by side only works if clicking one doesn't minimize the rest.
        var stoppedMinimizing = _settings.AutoMinimizeBackground && !automatic;
        if (stoppedMinimizing)
        {
            _settings.AutoMinimizeBackground = false;
            Storage.SaveSettings(_settings);
        }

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
        SetStatus($"Arranged {windows.Count} window(s){(automatic ? " side by side" : "")}." +
                  (stoppedMinimizing ? " Auto-minimize was turned off so they stay on screen when you click between them." : ""));
    }

    // ----- Online status -----

    private async Task RefreshPresenceAsync()
    {
        if (!_settings.ShowOnlineStatus)
        {
            foreach (var a in _accounts) { a.PresenceType = -1; a.PresenceText = ""; }
            _presences.Clear();
            await UpdateServerColumnAsync(); // from client logs only
            return;
        }

        await Task.WhenAll(_accounts.ToList().Select(async a =>
        {
            try
            {
                var p = (await RobloxApi.GetPresencesAsync(new[] { a.UserId }, a.Cookie)).GetValueOrDefault(a.UserId);
                _presences[a.UserId] = p;
                if (p == null) return;
                a.PresenceType = p.Type;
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
        await UpdateServerColumnAsync();
    }

    // ----- Server column -----

    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, UserPresence?> _presences = new();
    private readonly Dictionary<string, string> _serverColors = new();
    private readonly Dictionary<long, (DateTime At, List<ServerInfo> Servers)> _serverListCache = new();
    private static readonly string[] ServerPalette =
        { "#3B82F6", "#22C55E", "#F59E0B", "#EC4899", "#14B8A6", "#A855F7", "#EF4444", "#84CC16", "#06B6D4", "#F97316" };

    /// <summary>
    /// Fills the Server column: which server each account is in (from its client's log, or its
    /// online status), the server's player count, and a shared colour for accounts in the same server.
    /// </summary>
    private async Task UpdateServerColumnAsync()
    {
        var known = new Dictionary<Account, (long PlaceId, string JobId)>();
        foreach (var a in _accounts)
        {
            if (_tracker.FindByAccount(a) is { } c && _logs.GetJobId(c.Pid) is { } job && _logs.GetPlaceId(c.Pid) is > 0 and var place)
                known[a] = (place, job);
            else if (_presences.TryGetValue(a.UserId, out var p) && p is { CanJoinServer: true })
                known[a] = (p.PlaceId, p.GameId!);
        }

        // Player counts, from each game's public server list (cached for 2 minutes).
        var counts = new Dictionary<string, ServerInfo>();
        foreach (var placeGroup in known.Values.GroupBy(k => k.PlaceId))
        {
            var wanted = placeGroup.Select(k => k.JobId).ToHashSet();
            if (!_serverListCache.TryGetValue(placeGroup.Key, out var cached) || DateTime.Now - cached.At > TimeSpan.FromMinutes(2) ||
                wanted.Any(j => cached.Servers.All(sv => sv.JobId != j) ) && DateTime.Now - cached.At > TimeSpan.FromSeconds(30))
            {
                var list = new List<ServerInfo>();
                try
                {
                    string? cursor = null;
                    for (var page = 0; page < 3; page++)
                    {
                        var (servers, next) = await RobloxApi.GetServersAsync(placeGroup.Key, known.Keys.First().Cookie, cursor);
                        list.AddRange(servers);
                        if (next == null || wanted.All(j => list.Any(sv => sv.JobId == j))) break;
                        cursor = next;
                    }
                }
                catch (Exception) { /* counts are optional */ }
                cached = (DateTime.Now, list);
                _serverListCache[placeGroup.Key] = cached;
            }
            foreach (var sv in cached.Servers.Where(sv => wanted.Contains(sv.JobId))) counts[sv.JobId] = sv;
        }

        var byServer = known.GroupBy(k => k.Value.JobId).ToDictionary(g => g.Key, g => g.Select(k => k.Key).ToList());
        foreach (var job in _serverColors.Keys.Where(j => !byServer.ContainsKey(j)).ToList()) _serverColors.Remove(job);

        foreach (var a in _accounts)
        {
            if (!known.TryGetValue(a, out var server))
            {
                a.ServerJobId = null;
                a.ServerPlaceId = 0;
                a.ServerText = a.PresenceType == 2 ? "Hidden" : "";
                a.ServerTooltip = a.PresenceType == 2 ? "In a game, but Roblox doesn't show which server." : "";
                a.ServerColor = "Transparent";
                continue;
            }

            var mates = byServer[server.JobId];
            if (mates.Count > 1 && !_serverColors.ContainsKey(server.JobId))
                _serverColors[server.JobId] = ServerPalette.FirstOrDefault(c => !_serverColors.ContainsValue(c)) ?? ServerPalette[0];

            a.ServerJobId = server.JobId;
            a.ServerPlaceId = server.PlaceId;
            var shortId = server.JobId.Length > 8 ? server.JobId[..8] : server.JobId;
            var players = counts.TryGetValue(server.JobId, out var info) ? $" · {info.Playing}/{info.MaxPlayers}" : "";
            a.ServerText = shortId + players + (mates.Count > 1 ? $" · {mates.Count} yours" : "");
            a.ServerColor = mates.Count > 1 ? _serverColors[server.JobId] : "#8A94A3";
            a.ServerTooltip = $"Server {server.JobId}\nPlace {server.PlaceId}" +
                              (info != null ? $"\n{info.Playing} of {info.MaxPlayers} players, ping {info.PingText}" : "") +
                              (mates.Count > 1 ? $"\nYour accounts here: {string.Join(", ", mates.Select(m => m.Label))}" : "");
        }
    }

    private void OnCopyServerIdClick(object sender, RoutedEventArgs e)
    {
        var ids = SelectedAccounts().Select(a => a.ServerJobId).OfType<string>().Distinct().ToList();
        if (ids.Count == 0) { SetStatus("Reprole doesn't know which server the selected account(s) are in."); return; }
        Clipboard.SetText(string.Join(Environment.NewLine, ids));
        SetStatus(ids.Count == 1 ? $"Copied server ID {ids[0]}." : $"Copied {ids.Count} server IDs.");
    }

    // ----- Regular login checks -----

    private bool _checkingLogins;

    /// <summary>
    /// Every few hours (Settings), quietly checks every login and ban status. Statuses only change
    /// when there's a problem; new problems show an alert (and go to Discord if set up).
    /// </summary>
    private async Task BackgroundLoginCheckAsync()
    {
        if (_checkingLogins || _busy || _locked || _accounts.Count == 0) return;
        _checkingLogins = true;
        _settings.LastLoginCheck = DateTime.Now;
        Storage.SaveSettings(_settings);
        try
        {
            var problems = new List<(Account Account, string What)>();
            foreach (var a in _accounts.ToList())
            {
                if (_closing) return;
                var wasExpired = a.Status == "Login expired";
                var wasBanned = a.IsBanned;
                var status = a.Status;
                await VerifyAsync(a);
                if (a.Status is "Logged in" or "Couldn't check") a.Status = status; // keep "Running" etc.

                if (a.Status == "Login expired" && !wasExpired) problems.Add((a, "login expired"));
                else if (a.IsBanned && !wasBanned) problems.Add((a, a.BanStatus == "Terminated" ? "terminated" : "banned"));
                await Task.Delay(1000); // go easy on Roblox
            }
            Save();
            ActivityLog.Add(ActivityType.Info, problems.Count == 0
                ? $"Regular check: all {_accounts.Count} login(s) are fine."
                : $"Regular check found {problems.Count} problem(s).");
            if (problems.Count > 0) ShowAccountAlert(problems);
        }
        finally
        {
            _checkingLogins = false;
        }
    }

    private List<Account> _alertAccounts = new();

    private void ShowAccountAlert(List<(Account Account, string What)> problems)
    {
        _alertAccounts = problems.Select(p => p.Account).ToList();
        AlertText.Text = "⚠  " + string.Join("; ", problems.Select(p => $"{p.Account.Label}: {p.What}")) +
                         (problems.Any(p => p.What == "login expired") ? ".  Right-click → Log in again to fix an expired login." : ".");
        AlertBanner.Visibility = Visibility.Visible;
        try { Native.FlashTaskbar(new System.Windows.Interop.WindowInteropHelper(this).Handle); }
        catch (Exception) { }
    }

    private void OnAlertShowClick(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = "";
        if (_groupFilter != null) GroupFilter.SelectedItem = AllAccountsItem;
        AccountList.SelectedItems.Clear();
        foreach (var a in _alertAccounts.Where(_accounts.Contains)) AccountList.SelectedItems.Add(a);
        if (_alertAccounts.FirstOrDefault() is { } first) AccountList.ScrollIntoView(first);
        AlertBanner.Visibility = Visibility.Collapsed;
    }

    private void OnAlertDismissClick(object sender, RoutedEventArgs e) => AlertBanner.Visibility = Visibility.Collapsed;

    // ----- Updates -----

    /// <summary>Checks GitHub for a newer version. With auto-install on, installs it straight away.</summary>
    /// <returns>A short result for the Settings window.</returns>
    public async Task<string> CheckForUpdatesAsync(bool manual)
    {
        if (_installingUpdate) return "An update is already being installed.";
        var result = await UpdateChecker.CheckAsync();
        if (result.Error != null)
        {
            // Shown once per session; it is tried again every 30 minutes.
            if (!_updateErrorLogged || manual) ActivityLog.Add(ActivityType.Error, result.Error);
            _updateErrorLogged = true;
            return result.Error;
        }
        if (result.Update is not { } update)
            return $"You have the latest version (Reprole {UpdateChecker.CurrentVersion.ToString(3)}).";

        _update = update;
        UpdateText.Text = $"Reprole {update.Version} is available. You have {UpdateChecker.CurrentVersion.ToString(3)}.";
        UpdateNowButton.Content = "Update now";
        UpdateNowButton.IsEnabled = true;
        DismissUpdateButton.IsEnabled = true;
        UpdateBanner.Visibility = Visibility.Visible;

        if (_settings.AutoInstallUpdates && Updater.ExePath != null)
        {
            await InstallUpdateAsync(automatic: !manual);
            return _installingUpdate ? $"Installing Reprole {update.Version}…" : UpdateText.Text;
        }
        return $"Reprole {update.Version} is available. Use \"Update now\" at the top of the main window.";
    }

    private async Task InstallUpdateAsync(bool automatic)
    {
        if (_update is not { } update || _installingUpdate) return;
        if (Updater.ExePath == null)
        {
            OpenUpdatePage();
            return;
        }

        _installingUpdate = true;
        UpdateNowButton.IsEnabled = false;
        DismissUpdateButton.IsEnabled = false;
        try
        {
            // Don't restart in the middle of launching accounts.
            if (_busy) UpdateText.Text = $"Reprole {update.Version} will install once the current launch finishes…";
            while (_busy && !_closing) await Task.Delay(1000);
            if (_closing) return;

            ActivityLog.Add(ActivityType.Info, $"Downloading Reprole {update.Version}…");
            var progress = new Progress<double>(p =>
                UpdateText.Text = $"Downloading Reprole {update.Version}… {p:P0}");
            UpdateText.Text = $"Downloading Reprole {update.Version}…";
            string file;
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    file = await Updater.DownloadAsync(update, progress);
                    break;
                }
                catch (Exception ex) when (attempt < 3 && ex is HttpRequestException or TaskCanceledException or IOException)
                {
                    // A dropped connection: try again shortly.
                    UpdateText.Text = $"Download interrupted. Trying again ({attempt + 1}/3)…";
                    await Task.Delay(TimeSpan.FromSeconds(5 * attempt));
                }
            }

            while (_busy && !_closing) await Task.Delay(1000);
            if (_closing) return;

            UpdateText.Text = $"Installing Reprole {update.Version}. Reprole will restart; your Roblox clients keep running.";
            ActivityLog.Add(ActivityType.Info, $"Installing Reprole {update.Version} and restarting.");
            await Task.Delay(1500);

            Updater.InstallAndRestart(file, locked: _locked);
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            ActivityLog.Add(ActivityType.Error, $"Update to {update.Version} failed: {ex.Message}");
            UpdateText.Text = $"Couldn't install Reprole {update.Version} automatically: {ex.Message}";
            UpdateNowButton.Content = "Download manually";
            UpdateNowButton.IsEnabled = true;
            DismissUpdateButton.IsEnabled = true;
            _installingUpdate = false;
            if (!automatic)
                MessageBox.Show(this, $"{ex.Message}\n\nYou can download the new version from the releases page instead.",
                    "Reprole update", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void OnUpdateNowClick(object sender, RoutedEventArgs e)
    {
        if (UpdateNowButton.Content as string == "Download manually") OpenUpdatePage();
        else await InstallUpdateAsync(automatic: false);
    }

    private void OpenUpdatePage() =>
        Process.Start(new ProcessStartInfo(_update?.PageUrl ?? UpdateChecker.ReleasesUrl) { UseShellExecute = true });

    private void OnDismissUpdateClick(object sender, RoutedEventArgs e) =>
        UpdateBanner.Visibility = Visibility.Collapsed;

    // ----- Multi-instance -----

    private void OnMultiToggleClick(object sender, RoutedEventArgs e)
    {
        SetMultiInstance(MultiToggle.IsChecked == true, quiet: false);
        _settings.MultiInstanceEnabled = MultiInstance.State != MultiInstanceState.Off;
        Storage.SaveSettings(_settings);
    }

    private void SetMultiInstance(bool on, bool quiet)
    {
        if (on)
        {
            if (MultiInstance.Enable())
            {
                SetStatus("Multi-instance on: you can open as many Roblox clients as you like.");
            }
            else if (quiet)
            {
                SetStatus("Multi-instance is waiting: close the Roblox window(s) that were open before Reprole.");
            }
            else
            {
                var r = MessageBox.Show(this,
                    "Roblox was already open before Reprole started, so multi-instance can't take over yet.\n\n" +
                    "Close all Roblox windows now? Multi-instance turns on as soon as they're closed.",
                    "Multi-instance", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (r == MessageBoxResult.Yes) _ = CloseAllAndActivateAsync();
                else SetStatus("Multi-instance is waiting: it turns on once every Roblox window is closed.");
            }
        }
        else
        {
            MultiInstance.Disable();
            SetStatus("Multi-instance off: opening a new client will close the previous one.");
        }
        UpdateMultiInstanceUi();
    }

    private void UpdateMultiInstanceUi()
    {
        var state = MultiInstance.State;
        MultiToggle.IsChecked = state != MultiInstanceState.Off;
        MultiDot.Fill = state switch
        {
            MultiInstanceState.On => Brushes.LimeGreen,
            MultiInstanceState.Waiting => Brushes.Orange,
            _ => Brushes.Gray
        };
        MultiToggle.ToolTip = MultiDot.ToolTip = state switch
        {
            MultiInstanceState.On => "Multi-instance is on: open as many Roblox clients as you like.",
            MultiInstanceState.Waiting => "Turning on: removing the one-window lock from Roblox windows opened before Reprole…",
            _ => "Multi-instance is off: each new client closes the previous one."
        };
    }

    /// <summary>Closes every Roblox client, waits for them to exit, then takes the multi-instance lock.</summary>
    private async Task<bool> CloseAllAndActivateAsync()
    {
        _tracker.MarkAllCloseRequested();
        foreach (var p in MultiInstance.RunningClients())
        {
            try { p.Kill(); } catch (Exception) { }
            p.Dispose();
        }

        for (var i = 0; i < 20; i++)
        {
            await Task.Delay(500);
            var left = MultiInstance.RunningClients();
            var any = left.Length > 0;
            foreach (var p in left) p.Dispose();
            if (!any && MultiInstance.TryActivate()) break;
        }

        UpdateMultiInstanceUi();
        if (MultiInstance.IsEnabled)
        {
            SetStatus("Multi-instance on: you can open as many Roblox clients as you like.");
            ActivityLog.Add(ActivityType.Info, "Multi-instance turned on after closing Roblox.");
            return true;
        }
        SetStatus("Multi-instance still couldn't turn on. Check Task Manager for leftover Roblox processes.");
        return false;
    }

    /// <summary>
    /// Makes sure multi-instance is working before launching. Returns false if the user cancelled.
    /// </summary>
    private async Task<bool> EnsureMultiInstanceAsync(int launching)
    {
        var running = MultiInstance.RunningClients();
        var runningCount = running.Length;
        foreach (var p in running) p.Dispose();

        // Off, and this launch would close something: offer to turn it on.
        if (MultiInstance.State == MultiInstanceState.Off && (launching > 1 || runningCount > 0))
        {
            var r = MessageBox.Show(this,
                "Multi-instance is off, so each new client will close the one before it.\n\nTurn multi-instance on?",
                "Multi-instance", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel) return false;
            if (r == MessageBoxResult.No) return true;
            MultiInstance.Enable();
            _settings.MultiInstanceEnabled = true;
            Storage.SaveSettings(_settings);
            UpdateMultiInstanceUi();
        }

        if (MultiInstance.State != MultiInstanceState.Off) await UnlockClientsAsync(wait: true);
        if (MultiInstance.State != MultiInstanceState.Waiting || MultiInstance.TryActivate())
        {
            UpdateMultiInstanceUi();
            return true;
        }

        // Waiting: a client opened before Reprole is holding Roblox's lock.
        var answer = MessageBox.Show(this,
            "A Roblox window that was open before Reprole is blocking multi-instance, so a new client " +
            "would close it.\n\n" +
            "Yes: close all Roblox windows, then launch (recommended)\n" +
            "No: launch anyway\n" +
            "Cancel: don't launch",
            "Multi-instance", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
        if (answer == MessageBoxResult.Cancel) return false;
        if (answer == MessageBoxResult.Yes) await CloseAllAndActivateAsync();
        return true;
    }

    // ----- Launching -----

    private async void OnLaunchClick(object sender, RoutedEventArgs e) =>
        await LaunchAsync(SelectedAccounts(), target: null);

    private async void OnListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (AccountList.SelectedItem is not Account account) return;
        if (AccountList.SelectedItems.Count == 1 && account.Status == "Login expired")
        {
            if (MessageBox.Show(this, $"{account.Label}'s login has expired. Log in again now?", "Login expired",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                await ReloginAsync(account);
            return;
        }
        // Already running: bring its window up instead of opening a second copy.
        if (AccountList.SelectedItems.Count == 1 && _tracker.FindByAccount(account) != null)
        {
            ShowClientWindow(account);
            return;
        }
        await LaunchAsync(SelectedAccounts(), target: null);
    }

    private void OnShowWindowClick(object sender, RoutedEventArgs e)
    {
        var running = SelectedAccounts().Where(a => _tracker.FindByAccount(a) != null).ToList();
        if (running.Count == 0)
        {
            SetStatus("That account's Roblox isn't open. Launch it first.");
            return;
        }
        foreach (var a in running) ShowClientWindow(a); // the last one ends up in front
    }

    /// <summary>Brings an account's Roblox window to the front, restoring it if it's minimized.</summary>
    private bool ShowClientWindow(Account account)
    {
        var client = _tracker.FindByAccount(account);
        if (client == null) return false;
        var hwnd = Native.FindMainWindow(client.Pid);
        if (hwnd == IntPtr.Zero) hwnd = client.Window;
        if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd))
        {
            SetStatus($"{account.Label}'s Roblox window isn't open yet.");
            return false;
        }
        Native.BringToFront(hwnd);
        SetStatus($"Showing {account.Label}.");
        return true;
    }

    // ----- Name tags on Roblox windows -----

    private readonly DispatcherTimer _tagTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Dictionary<int, NameTagWindow> _tags = new();
    private int _tagTicks;

    /// <summary>Keeps a name tag on each Roblox window opened from Reprole (when turned on).</summary>
    private void UpdateNameTags()
    {
        _tagTicks++;
        try
        {
            var clients = _settings.ShowNameTags ? _tracker.Clients.ToList() : new List<TrackedClient>();
            var alive = clients.Select(c => c.Pid).ToHashSet();
            foreach (var pid in _tags.Keys.Where(p => !alive.Contains(p)).ToList())
            {
                _tags[pid].CloseQuietly();
                _tags.Remove(pid);
            }

            foreach (var c in clients)
            {
                if (c.Window == IntPtr.Zero || !Native.IsWindow(c.Window) || !Native.IsGameWindow(c.Window))
                {
                    if (_tagTicks % 4 != 0) continue; // look for its game window about once a second
                    var hwnd = Native.FindMainWindow(c.Pid);
                    if (hwnd == IntPtr.Zero || !Native.IsGameWindow(hwnd)) continue;
                    c.Window = hwnd;
                }

                if (_tags.TryGetValue(c.Pid, out var tag) && (tag.IsClosed || tag.Target != c.Window))
                {
                    tag.CloseQuietly(); // the client made a new window, or Windows closed the tag with the old one
                    _tags.Remove(c.Pid);
                    tag = null;
                }
                try
                {
                    if (tag == null)
                    {
                        tag = new NameTagWindow(c.Window);
                        _tags[c.Pid] = tag;
                    }
                    tag.Update(c.Account);
                    tag.Follow();
                }
                catch (Exception)
                {
                    // Window gone in the meantime: start again on the next tick.
                    tag?.CloseQuietly();
                    _tags.Remove(c.Pid);
                }
            }
        }
        catch (Exception) { /* tags are cosmetic */ }
    }

    // ----- Auto-arrange after launching -----

    private int _autoArrangeRequest;

    /// <summary>
    /// After a launch, waits for the new clients' game windows to open (and any other launch to
    /// finish), then tiles all Roblox windows side by side.
    /// </summary>
    private async Task AutoArrangeAfterLaunchAsync(List<Account> launched)
    {
        if (!_settings.AutoArrangeOnLaunch || launched.Count == 0) return;
        var request = ++_autoArrangeRequest; // only the latest request arranges

        for (var i = 0; i < 60 && !_closing; i++)
        {
            var ready = launched.All(a =>
            {
                var c = _tracker.FindByAccount(a);
                if (c == null) return false;
                var hwnd = Native.FindMainWindow(c.Pid);
                return hwnd != IntPtr.Zero && Native.IsGameWindow(hwnd);
            });
            if (ready) break;
            await Task.Delay(1000);
        }
        await Task.Delay(3000); // let Roblox finish sizing its new window
        for (var i = 0; i < 120 && _busy && !_closing; i++) await Task.Delay(1000);
        if (_closing || request != _autoArrangeRequest || !_settings.AutoArrangeOnLaunch) return;
        if (RunningClientIds().Count < 2) return; // one window: leave it as it is
        ArrangeWindows(small: false, automatic: true);
    }

    private async void OnJoinClick(object sender, RoutedEventArgs e) =>
        await JoinAsync(GameBox.Text.Trim(), JobIdBox.Text, gameName: null);

    /// <summary>
    /// Sends accounts into a game: the selected accounts, or (if none are selected) the ones
    /// picked in a small dialog.
    /// </summary>
    private async Task JoinAsync(string input, string? jobId, string? gameName)
    {
        if (_busy) return;
        if (_accounts.Count == 0)
        {
            MessageBox.Show(this, "Add an account first (Add via Roblox login).", "Join a game");
            return;
        }
        if (input.Length == 0)
        {
            // Nothing typed: open the game finder instead.
            await FindGameAsync();
            return;
        }

        // "@name": join the game that user is in.
        if (input.StartsWith('@') && input.Length > 1 && !input.Contains(' '))
        {
            await JoinUserByNameAsync(input[1..]);
            return;
        }

        JoinTarget target;
        try
        {
            target = GameLink.Parse(input, jobId);
        }
        catch (FormatException)
        {
            // Not a link or ID: treat it as a game name to search for.
            await FindGameAsync(input);
            return;
        }

        if (target.FollowUserId > 0)
        {
            await JoinUserAsync(target.FollowUserId, null);
            return;
        }

        var selected = PickAccounts(gameName ?? (target.PlaceId > 0 ? $"place {target.PlaceId}" : "this game"));
        if (selected == null) return;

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

        _ = RememberPlaceAsync(input, target.PlaceId, gameName);
        CountFavoriteJoin(input, target.PlaceId);
        if (_settings.SameServerForAll && selected.Count > 1 && target.IsPlainPublic)
            await LaunchTogetherAsync(selected, target);
        else
            await LaunchAsync(selected, target);
    }

    /// <summary>The selected accounts, or (if none are selected) the ones ticked in a small dialog. Null if cancelled.</summary>
    private List<Account>? PickAccounts(string what)
    {
        var selected = SelectedAccounts();
        if (selected.Count > 0) return selected;

        var picker = new AccountPickerWindow(_accounts, _settings.LastJoinAccountIds, what) { Owner = this };
        if (picker.ShowDialog() != true) return null;
        _settings.LastJoinAccountIds = picker.Picked.Select(a => a.UserId).ToList();
        Storage.SaveSettings(_settings);
        return picker.Picked;
    }

    private void OnSameServerClick(object sender, RoutedEventArgs e)
    {
        _settings.SameServerForAll = SameServerBox.IsChecked == true;
        Storage.SaveSettings(_settings);
    }

    // ----- Servers -----

    private async void OnServersClick(object sender, RoutedEventArgs e)
    {
        var input = GameBox.Text.Trim();
        if (input.Length == 0)
        {
            MessageBox.Show(this, "Pick a game first: type its name, paste a link, or use Find game.", "Servers");
            return;
        }

        JoinTarget target;
        try
        {
            target = GameLink.Parse(input);
            if (!string.IsNullOrEmpty(target.ShareCode) && _accounts.FirstOrDefault() is { } first)
                await RobloxApi.ResolveJoinTargetAsync(target, first.Cookie);
        }
        catch (FormatException)
        {
            await FindGameAsync(input);
            return;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Servers", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (target.IsPrivateServer || target.FollowUserId > 0 || target.PlaceId <= 0)
        {
            MessageBox.Show(this, "The server list is for public games. Put a game name, Place ID or game link in the Game box.", "Servers");
            return;
        }

        var name = _settings.RecentPlaces.FirstOrDefault(p => p.PlaceId == target.PlaceId)?.Name
                   ?? await RobloxApi.GetPlaceNameAsync(target.PlaceId) ?? $"Place {target.PlaceId}";
        var browser = new ServerBrowserWindow(target.PlaceId, name, _accounts.FirstOrDefault()?.Cookie) { Owner = this };
        if (browser.ShowDialog() != true || browser.Chosen is not { } server) return;

        if (browser.CopyOnly)
        {
            JobIdBox.Text = server.JobId;
            SetStatus($"Server {server.ShortId} is in the Server ID box. Press Join to send accounts there.");
            return;
        }

        var accounts = PickAccounts(name);
        if (accounts == null) return;
        if (accounts.Count > server.FreeSlots &&
            MessageBox.Show(this, $"That server has room for {server.FreeSlots} more, but {accounts.Count} accounts are joining. " +
                                  "Some may not get in. Join anyway?", "Servers", MessageBoxButton.YesNo, MessageBoxImage.Question)
            != MessageBoxResult.Yes) return;

        var serverTarget = new JoinTarget { PlaceId = target.PlaceId, JobId = server.JobId };
        _ = RememberPlaceAsync(input, target.PlaceId, name);
        await LaunchAsync(accounts, serverTarget);
    }

    // ----- Friends and joining users -----

    private void OnFriendsClick(object sender, RoutedEventArgs e)
    {
        if (_accounts.Count == 0)
        {
            MessageBox.Show(this, "Add an account first (Add via Roblox login).", "Friends");
            return;
        }
        var window = new FriendsWindow(_accounts.ToList(), this) { Owner = this };
        window.Show();
    }

    /// <summary>Account menu: the selected accounts join a player typed by name.</summary>
    private async void OnJoinPlayerClick(object sender, RoutedEventArgs e)
    {
        var accounts = SelectedAccounts();
        if (accounts.Count == 0) return;
        var who = accounts.Count == 1 ? accounts[0].Label : $"These {accounts.Count} accounts";
        var text = InputDialog.Ask(this, "Join a player",
            $"Roblox username or profile link. {who} will join the server that player is in, if their privacy settings allow it.",
            _settings.LastJoinedPlayer)?.Trim();
        if (string.IsNullOrEmpty(text)) return;

        try
        {
            if (text.Contains("roblox.com", StringComparison.OrdinalIgnoreCase) &&
                GameLink.Parse(text) is { FollowUserId: > 0 } link)
            {
                await JoinUserAsync(link.FollowUserId, null, accounts: accounts);
                return;
            }
        }
        catch (FormatException) { /* not a profile link: treat it as a name */ }

        var name = text.TrimStart('@');
        if (name.Length == 0 || name.Contains(' '))
        {
            MessageBox.Show(this, "Type a Roblox username (no spaces) or paste a profile link.", "Join a player");
            return;
        }
        _settings.LastJoinedPlayer = name;
        Storage.SaveSettings(_settings);
        await JoinUserByNameAsync(name, accounts);
    }

    /// <summary>Account menu: the selected account's friends who are in a game, to join one.</summary>
    private void OnJoinFriendMenuClick(object sender, RoutedEventArgs e)
    {
        var accounts = SelectedAccounts();
        if (accounts.Count == 0) return;
        var window = new FriendsWindow(_accounts.ToList(), this, joinWith: accounts) { Owner = this };
        window.Show();
    }

    public async Task JoinUserByNameAsync(string username, List<Account>? accounts = null)
    {
        if (_accounts.FirstOrDefault() is not { } first) return;
        try
        {
            SetStatus($"Looking up {username}…");
            var user = await RobloxApi.FindUserAsync(username, first.Cookie);
            if (user == null)
            {
                MessageBox.Show(this, $"There's no Roblox user called \"{username}\".", "Join a user");
                SetStatus("Ready");
                return;
            }
            await JoinUserAsync(user.Id, user.Name, accounts: accounts);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Join a user", MessageBoxButton.OK, MessageBoxImage.Warning);
            SetStatus("Ready");
        }
    }

    /// <summary>
    /// Sends accounts into the game a user is in. If one of your accounts can see the user's server,
    /// everyone joins that server directly; otherwise Roblox's "follow" join is used, which works
    /// when the user's privacy settings let that account join them.
    /// </summary>
    /// <param name="presence">The user's presence if already known (from the friends list).</param>
    public async Task JoinUserAsync(long userId, string? name, UserPresence? presence = null, List<Account>? accounts = null)
    {
        if (_busy) return;
        name ??= $"user {userId}";
        accounts ??= PickAccounts($"{name}'s game");
        if (accounts == null || accounts.Count == 0) return;

        if (presence == null)
        {
            SetStatus($"Checking what {name} is doing…");
            // Ask through each account until one can see the server (friends usually can).
            foreach (var a in accounts.Concat(_accounts.Except(accounts)).Take(6))
            {
                try
                {
                    var p = (await RobloxApi.GetPresencesAsync(new[] { userId }, a.Cookie)).GetValueOrDefault(userId);
                    if (p == null) continue;
                    if (presence == null || p.CanJoinServer) presence = p;
                    if (p.CanJoinServer) break;
                }
                catch (Exception) { /* try the next account */ }
            }
        }

        if (presence is { InGame: false })
        {
            var state = presence.Type switch { 0 => "offline", 1 => "online but not in a game", 3 => "in Roblox Studio", _ => "not in a game" };
            if (MessageBox.Show(this, $"Roblox says {name} is {state} (or hides it). Try to join anyway?", "Join a user",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                SetStatus("Ready");
                return;
            }
        }

        var target = presence is { CanJoinServer: true }
            ? new JoinTarget { PlaceId = presence.PlaceId, JobId = presence.GameId }
            : new JoinTarget { FollowUserId = userId, FollowUserName = name };
        ActivityLog.Add(ActivityType.Info, presence is { CanJoinServer: true }
            ? $"Joining {name}'s server in {presence.Location ?? $"place {presence.PlaceId}"}."
            : $"Following {name} into their game.");
        await LaunchAsync(accounts, target);
    }

    // ----- Finding games and favourites -----

    private async void OnFindGameClick(object sender, RoutedEventArgs e) => await FindGameAsync();

    private async Task FindGameAsync(string? query = null)
    {
        var picker = new GamePickerWindow(_settings, _accounts.FirstOrDefault()?.Cookie, query) { Owner = this };
        picker.FavoritesChanged += RefreshFavorites;
        if (picker.ShowDialog() != true || picker.Chosen is not { } game) return;

        GameBox.Text = game.JoinInput;
        JobIdBox.Text = "";
        await JoinAsync(game.JoinInput, null, game.PlaceId > 0 ? game.Name : null);
    }

    private async void OnFavoriteGameClick(object sender, RoutedEventArgs e)
    {
        if (_favoriteDragged)
        {
            _favoriteDragged = false; // the button was dragged, not clicked
            return;
        }
        if ((sender as FrameworkElement)?.DataContext is not GameInfo game) return;
        GameBox.Text = game.JoinInput;
        JobIdBox.Text = "";
        await JoinAsync(game.JoinInput, null, game.Name);
    }

    private void OnRemoveFavoriteClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not GameInfo game) return;
        _settings.FavoriteGames.Remove(game);
        Storage.SaveSettings(_settings);
        RefreshFavorites();
    }

    /// <summary>Adds what's in the Game box to the favourites bar.</summary>
    private async void OnAddFavoriteClick(object sender, RoutedEventArgs e)
    {
        var input = GameBox.Text.Trim();
        if (input.Length == 0)
        {
            await FindGameAsync();
            return;
        }

        JoinTarget target;
        try { target = GameLink.Parse(input); }
        catch (FormatException)
        {
            await FindGameAsync(input); // a game name: search, then use ☆ there
            return;
        }

        // Plain game links and IDs are stored as just the place; private servers and share links keep the link.
        var keepInput = target.IsPrivateServer || target.JobId != null || target.ShareCode != null ? input : "";

        try
        {
            if (target.PlaceId <= 0 && _accounts.FirstOrDefault() is { } first)
                await RobloxApi.ResolveJoinTargetAsync(target, first.Cookie); // share links
        }
        catch (Exception) { /* keep going with what we have */ }

        if (target.PlaceId <= 0)
        {
            MessageBox.Show(this, "Couldn't find the game for that link.", "Add to favourites");
            return;
        }
        if (_settings.FavoriteGames.Any(f => f.PlaceId == target.PlaceId && f.Input == keepInput))
        {
            SetStatus("That game is already in your favourites.");
            return;
        }

        var game = await RobloxApi.GetGameAsync(target.PlaceId)
                   ?? new GameInfo { PlaceId = target.PlaceId, Name = $"Place {target.PlaceId}" };
        game.Input = keepInput;
        _settings.FavoriteGames.Add(game);
        Storage.SaveSettings(_settings);
        RefreshFavorites();
        SetStatus($"Added {game.Name} to favourites.");
    }

    private readonly ObservableCollection<GameInfo> _favorites = new();

    /// <summary>Counts a join towards "Sort by most joined" when it's for a favourite game.</summary>
    private void CountFavoriteJoin(string input, long placeId)
    {
        var input2 = input.Trim();
        var fav = _settings.FavoriteGames.FirstOrDefault(f => f.JoinInput == input2)
                  ?? (placeId > 0 ? _settings.FavoriteGames.FirstOrDefault(f => f.PlaceId == placeId && string.IsNullOrEmpty(f.Input)) : null);
        if (fav == null) return;
        fav.JoinCount++;
        Storage.SaveSettings(_settings);
    }

    // Dragging favourites to reorder them.
    private Point _favoriteDragStart;
    private GameInfo? _favoriteDragItem;
    private bool _favoriteDragged;

    private void OnFavoriteMouseDown(object sender, MouseButtonEventArgs e)
    {
        _favoriteDragStart = e.GetPosition(this);
        _favoriteDragItem = (sender as FrameworkElement)?.DataContext as GameInfo;
        _favoriteDragged = false;
    }

    private void OnFavoriteMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _favoriteDragItem == null || _favorites.Count < 2) return;
        var delta = e.GetPosition(this) - _favoriteDragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var item = _favoriteDragItem;
        _favoriteDragItem = null;
        _favoriteDragged = true;
        try
        {
            if (sender is UIElement source && source.IsMouseCaptured) source.ReleaseMouseCapture();
            DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(typeof(GameInfo), item), DragDropEffects.Move);
        }
        finally
        {
            // A Click can still arrive after the drop; ignore it, then forget the drag.
            Dispatcher.BeginInvoke(() => _favoriteDragged = false, DispatcherPriority.Input);
        }
    }

    private void OnFavoriteDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(GameInfo)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnFavoriteDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(GameInfo)) is not GameInfo dragged ||
            (sender as FrameworkElement)?.DataContext is not GameInfo target || dragged == target) return;
        var list = _settings.FavoriteGames;
        var to = list.IndexOf(target);
        if (to < 0 || !list.Remove(dragged)) return;
        list.Insert(Math.Min(to, list.Count), dragged);
        Storage.SaveSettings(_settings);
        RefreshFavorites();
        e.Handled = true;
    }

    private void OnMoveFavoriteLeftClick(object sender, RoutedEventArgs e) => MoveFavorite(sender, -1);
    private void OnMoveFavoriteRightClick(object sender, RoutedEventArgs e) => MoveFavorite(sender, +1);

    private void MoveFavorite(object sender, int by)
    {
        if ((sender as FrameworkElement)?.DataContext is not GameInfo game) return;
        var list = _settings.FavoriteGames;
        var from = list.IndexOf(game);
        var to = from + by;
        if (from < 0 || to < 0 || to >= list.Count) return;
        list.RemoveAt(from);
        list.Insert(to, game);
        Storage.SaveSettings(_settings);
        RefreshFavorites();
    }

    private void OnSortFavoritesClick(object sender, RoutedEventArgs e)
    {
        if (_settings.FavoriteGames.All(f => f.JoinCount == 0))
        {
            SetStatus("No joins counted yet: favourites are counted each time you join them (from version 1.22.0).");
            return;
        }
        // Stable: games joined equally often keep their current order.
        var sorted = _settings.FavoriteGames.Select((f, i) => (f, i))
            .OrderByDescending(x => x.f.JoinCount).ThenBy(x => x.i).Select(x => x.f).ToList();
        _settings.FavoriteGames.Clear();
        _settings.FavoriteGames.AddRange(sorted);
        Storage.SaveSettings(_settings);
        RefreshFavorites();
        SetStatus("Favourites sorted by how often you join them.");
    }

    private void RefreshFavorites()
    {
        _favorites.Clear();
        foreach (var f in _settings.FavoriteGames) _favorites.Add(f);
        FavoritesRow.Visibility = _favorites.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Refreshes favourite icons and names (Roblox's image links expire after a while).</summary>
    private async Task RefreshFavoriteIconsAsync()
    {
        if (_settings.FavoriteGames.Count == 0) return;
        foreach (var f in _settings.FavoriteGames.Where(f => f.UniverseId == 0).ToList())
            f.UniverseId = await RobloxApi.GetUniverseIdAsync(f.PlaceId);
        await RobloxApi.FillGameDetailsAsync(_settings.FavoriteGames.ToList());
        Storage.SaveSettings(_settings);
    }

    // ----- Import favourites from Roblox -----

    /// <summary>Account menu: import the selected accounts' Roblox favourites.</summary>
    private async void OnImportFavoritesClick(object sender, RoutedEventArgs e) =>
        await ImportRobloxFavoritesAsync(SelectedAccounts());

    /// <summary>Right-click on ☆: asks whose favourites to import.</summary>
    private async void OnImportFavoritesFromStarClick(object sender, RoutedEventArgs e)
    {
        if (_accounts.Count == 0)
        {
            SetStatus("Add an account first: favourites are read from its Roblox profile.");
            return;
        }
        var accounts = _accounts.ToList();
        if (accounts.Count > 1)
        {
            var preselect = SelectedAccounts().Select(a => a.UserId).ToList();
            if (preselect.Count == 0) preselect.Add(accounts[0].UserId);
            var picker = new AccountPickerWindow(accounts, preselect, "",
                header: "Whose Roblox favourites should be imported?", okText: "Next") { Owner = this, Title = "Import Roblox favourites" };
            if (picker.ShowDialog() != true || picker.Picked.Count == 0) return;
            accounts = picker.Picked;
        }
        await ImportRobloxFavoritesAsync(accounts);
    }

    private bool _importingFavorites;

    private async Task ImportRobloxFavoritesAsync(List<Account> accounts)
    {
        if (accounts.Count == 0 || _importingFavorites) return;
        _importingFavorites = true;
        try
        {
            SetStatus(accounts.Count == 1
                ? $"Loading {accounts[0].Label}'s Roblox favourites…"
                : $"Loading the Roblox favourites of {accounts.Count} accounts…");

            // Newest first per account; a game favourited by several accounts is listed once.
            var found = new List<(GameInfo Game, List<string> From)>();
            var failed = new List<string>();
            foreach (var account in accounts)
            {
                List<GameInfo> games;
                try
                {
                    games = await RobloxApi.GetFavoriteGamesAsync(account.UserId,
                        string.IsNullOrEmpty(account.Cookie) ? null : account.Cookie);
                }
                catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException)
                {
                    failed.Add(account.Label);
                    continue;
                }
                foreach (var g in games)
                {
                    var existing = found.FindIndex(f => f.Game.UniverseId == g.UniverseId);
                    if (existing >= 0) found[existing].From.Add(account.Label);
                    else found.Add((g, new List<string> { account.Label }));
                }
            }

            if (found.Count == 0)
            {
                var msg = failed.Count == accounts.Count
                    ? "Couldn't load favourites from Roblox. Check your internet connection, or that the login hasn't expired (Check login)."
                    : "No favourite games found. Favourite a game on Roblox (the ☆ on its page) and try again.";
                SetStatus(msg);
                MessageBox.Show(this, msg, "Import Roblox favourites");
                return;
            }

            await RobloxApi.FillGameDetailsAsync(found.Select(f => f.Game).ToList()); // icons and player counts

            var have = _settings.FavoriteGames.Where(f => string.IsNullOrEmpty(f.Input)).Select(f => f.PlaceId).ToHashSet();
            var fromText = accounts.Count == 1 ? accounts[0].Label : $"{accounts.Count} accounts";
            var dlg = new ImportFavoritesWindow(
                found.Select(f => (f.Game, string.Join(", ", f.From))).ToList(), have, fromText, accounts.Count > 1)
            { Owner = this };
            if (failed.Count > 0) dlg.Title += $" (couldn't load: {string.Join(", ", failed)})";
            if (dlg.ShowDialog() != true)
            {
                SetStatus("");
                return;
            }

            var added = 0;
            foreach (var game in dlg.Picked)
            {
                if (_settings.FavoriteGames.Any(f => f.PlaceId == game.PlaceId && string.IsNullOrEmpty(f.Input))) continue;
                _settings.FavoriteGames.Add(new GameInfo
                {
                    PlaceId = game.PlaceId,
                    UniverseId = game.UniverseId,
                    Name = game.Name,
                    IconUrl = game.IconUrl,
                });
                added++;
            }
            if (added == 0)
            {
                SetStatus("No games added.");
                return;
            }
            Storage.SaveSettings(_settings);
            RefreshFavorites();
            SetStatus($"Added {added} game{(added == 1 ? "" : "s")} to your favourites. Click one to join it.");
        }
        finally
        {
            _importingFavorites = false;
        }
    }

    // ----- Game links from the clipboard, drag and drop, Enter -----

    private string? _lastClipboard;

    private void OnWindowActivated(object? sender, EventArgs e)
    {
        if (!_settings.FillGameFromClipboard || _busy) return;
        string text;
        try
        {
            if (!Clipboard.ContainsText()) return;
            text = Clipboard.GetText().Trim();
        }
        catch (Exception) { return; } // clipboard busy

        if (text == _lastClipboard || text.Length > 500) return;
        _lastClipboard = text;
        if (!IsGameLink(text) || GameBox.Text.Trim() == text) return;

        GameBox.Text = text;
        JobIdBox.Text = "";
        SetStatus("Filled in the game link you copied. Click Join (or press Enter).");
    }

    private static bool IsGameLink(string text)
    {
        if (!text.Contains("roblox.com", StringComparison.OrdinalIgnoreCase)) return false;
        try { GameLink.Parse(text); return true; }
        catch (FormatException) { return false; }
    }

    private void OnWindowDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.UnicodeText) || e.Data.GetDataPresent(DataFormats.Text)
            ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnWindowDrop(object sender, DragEventArgs e)
    {
        var text = (e.Data.GetData(DataFormats.UnicodeText) ?? e.Data.GetData(DataFormats.Text)) as string;
        if (string.IsNullOrWhiteSpace(text)) return;
        text = text.Trim().Split('\n')[0].Trim();
        if (!IsGameLink(text) && !long.TryParse(text, out _))
        {
            SetStatus("That isn't a Roblox game link.");
            return;
        }
        GameBox.Text = text;
        JobIdBox.Text = "";
        SetStatus("Game link added. Click Join (or press Enter).");
    }

    private async void OnGameBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await JoinAsync(GameBox.Text.Trim(), JobIdBox.Text, gameName: null);
    }

    /// <summary>Warns about banned accounts and checks multi-instance. Returns the accounts to launch, or null to stop.</summary>
    private async Task<List<Account>?> ConfirmLaunchAsync(List<Account> accounts, bool askIfMany = true)
    {
        var limit = _settings.ConfirmLaunchAbove;
        if (askIfMany && limit > 0 && accounts.Count > limit)
        {
            var r = MessageBox.Show(this,
                $"Launch {accounts.Count} accounts?\n\nThat's more than {limit}, so Reprole checks first in case it was a misclick. " +
                "You can change this in Settings → Launching.",
                "Launch many accounts", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.OK);
            if (r != MessageBoxResult.OK) return null;
        }

        var banned = accounts.Where(a => a.IsBanned).ToList();
        if (banned.Count > 0)
        {
            var list = string.Join("\n", banned.Select(a => $"• {a.Label}: {a.BanStatus}"));
            var r = MessageBox.Show(this,
                $"{(banned.Count == 1 ? "This account is" : "These accounts are")} banned:\n\n{list}\n\n" +
                "Yes: skip them and launch the rest\nNo: launch them anyway\nCancel: don't launch",
                "Banned accounts", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
            if (r == MessageBoxResult.Cancel) return null;
            if (r == MessageBoxResult.Yes) accounts = accounts.Except(banned).ToList();
            if (accounts.Count == 0) return null;
        }
        if (!await EnsureMultiInstanceAsync(accounts.Count)) return null;
        return accounts;
    }

    /// <param name="interactive">False for automatic relaunches: no questions are asked.</param>
    private async Task LaunchAsync(List<Account> accounts, JoinTarget? target, bool interactive = true)
    {
        if (accounts.Count == 0 || _busy) return;
        if (interactive)
        {
            if (await ConfirmLaunchAsync(accounts) is not { } ok) return;
            accounts = ok;
        }
        else MultiInstance.TryActivate();

        SetBusy(true);
        try
        {
            var failed = await LaunchCoreAsync(accounts, target);
            ReportLaunch(accounts.Count, failed);
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>
    /// "Same server": sends every account into one server. Picks a public server with room for all
    /// of them; if there isn't one, launches the first account and sends the rest to its server.
    /// </summary>
    private async Task LaunchTogetherAsync(List<Account> accounts, JoinTarget target)
    {
        if (_busy) return;
        if (await ConfirmLaunchAsync(accounts) is not { } ok) return;
        accounts = InLaunchOrder(ok);

        SetBusy(true);
        try
        {
            SetStatus($"Finding a server with room for {accounts.Count} accounts…");
            ServerInfo? server = null;
            try { server = await RobloxApi.FindServerWithRoomAsync(target.PlaceId, accounts.Count, accounts[0].Cookie); }
            catch (Exception ex) { ActivityLog.Add(ActivityType.Info, $"Same server: couldn't list servers ({ex.Message})."); }

            if (server != null)
            {
                var t = target.Clone();
                t.JobId = server.JobId;
                ActivityLog.Add(ActivityType.Info, $"Same server: picked server {server.ShortId} ({server.PlayersText} players).");
                ReportLaunch(accounts.Count, await LaunchCoreAsync(accounts, t));
                return;
            }

            // No public server has room: start one account, then send the others to wherever it lands.
            var first = accounts[0];
            if (await LaunchCoreAsync(new List<Account> { first }, target) > 0) return;

            string? jobId = null;
            long placeId = target.PlaceId;
            ShowStopButton(true);
            for (var i = 0; i < 30 && jobId == null && !_closing && !_stopLaunch; i++)
            {
                SetStatus($"Same server: waiting for {first.Label} to get into a server…");
                await Task.Delay(TimeSpan.FromSeconds(4));
                try
                {
                    var p = (await RobloxApi.GetPresencesAsync(new[] { first.UserId }, first.Cookie)).GetValueOrDefault(first.UserId);
                    if (p is { CanJoinServer: true }) { jobId = p.GameId; placeId = p.PlaceId; }
                }
                catch (Exception) { }
            }

            var rest = accounts.Skip(1).ToList();
            if (_stopLaunch)
            {
                ShowStopButton(false);
                foreach (var a in rest) a.Status = "Not launched";
                SetStatus($"Stopped: launched 1 of {accounts.Count}.");
                return;
            }
            var restTarget = target.Clone();
            if (jobId != null)
            {
                restTarget.JobId = jobId;
                restTarget.PlaceId = placeId;
            }
            else
            {
                ActivityLog.Add(ActivityType.Info, $"Same server: couldn't see which server {first.Label} joined, so the others join normally.");
            }
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, _settings.LaunchDelaySeconds)));
            ReportLaunch(accounts.Count, await LaunchCoreAsync(rest, restTarget));
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>Launches the accounts one after another. Returns how many failed.</summary>
    private async Task<int> LaunchCoreAsync(List<Account> accounts, JoinTarget? target)
    {
        ShowStopButton(accounts.Count > 1);
        try
        {
            var failed = await LaunchAccountsAsync(accounts, target);
            _ = AutoArrangeAfterLaunchAsync(accounts.Where(a => a.Status is "Launched" or "Joined game").ToList());
            return failed;
        }
        finally { ShowStopButton(false); }
    }

    /// <summary>Set by the Stop button: no more accounts are launched (cleared when the next launch starts).</summary>
    private bool _stopLaunch;

    private void ShowStopButton(bool show)
    {
        StopLaunchButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        StopLaunchButton.IsEnabled = true;
    }

    private void OnStopLaunchClick(object sender, RoutedEventArgs e)
    {
        _stopLaunch = true;
        StopLaunchButton.IsEnabled = false;
        SetStatus("Stopping after the account that's opening now…");
    }

    /// <summary>Waits, but returns early if the Stop button is clicked.</summary>
    private async Task DelayUnlessStopped(TimeSpan time)
    {
        var until = DateTime.Now + time;
        while (!_stopLaunch && !_closing && DateTime.Now < until)
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(250, Math.Max(1, (until - DateTime.Now).TotalMilliseconds))));
    }

    /// <summary>
    /// Puts accounts with a launch order number first (1, 2, 3…), then the rest in the order given.
    /// Unchanged if none has a number.
    /// </summary>
    private static List<Account> InLaunchOrder(List<Account> accounts) =>
        accounts.Any(a => a.HasLaunchOrder)
            ? accounts.Select((a, i) => (a, i))
                .OrderBy(x => x.a.HasLaunchOrder ? x.a.LaunchOrder : int.MaxValue).ThenBy(x => x.i)
                .Select(x => x.a).ToList()
            : accounts;

    private async Task<int> LaunchAccountsAsync(List<Account> accounts, JoinTarget? target)
    {
        // Per-account graphics (low graphics, frame rate caps): launch accounts with the same
        // settings together, normal ones first, so the shared Roblox settings file changes as
        // few times as possible.
        var profiles = accounts.ToDictionary(a => a, a => GraphicsProfile.For(a, _settings));
        UpdateReproleCaps();
        var useGraphics = profiles.Values.Any(p => !p.IsNormal) || _settings.LastWrittenGraphics != null;
        var numbered = accounts.Any(a => a.HasLaunchOrder);
        accounts = InLaunchOrder(accounts); // your launch order wins over grouping by graphics
        if (!numbered && profiles.Values.Distinct().Count() > 1)
            accounts = accounts.OrderBy(a => profiles[a].IsNormal ? 0 : 1)
                .ThenBy(a => profiles[a].Low).ThenBy(a => profiles[a].QualityLevel).ThenBy(a => profiles[a].FpsCap).ToList();
        GraphicsProfile? previous = null;
        var changedGraphics = false;
        var failed = 0;

        try
        {
        for (var i = 0; i < accounts.Count; i++)
        {
            SetTaskbarProgress(accounts.Count, i, failed > 0);
            var account = accounts[i];
            if (_stopLaunch || _closing)
            {
                foreach (var a in accounts.Skip(i)) a.Status = "Not launched";
                SetStatus($"Stopped: launched {i - failed} of {accounts.Count}; {accounts.Count - i} not launched.");
                ActivityLog.Add(ActivityType.Info, $"Launching stopped: {accounts.Count - i} account(s) not launched.");
                break;
            }
            account.Status = target == null ? "Launching…" : "Joining…";
            SetStatus($"Launching {account.Label} ({i + 1}/{accounts.Count})…");
            try
            {
                if (useGraphics)
                {
                    // Give the previous client time to read its graphics settings before they change.
                    var profile = profiles[account];
                    if (previous != null && previous != profile)
                    {
                        var wait = 8 - Math.Max(1, _settings.LaunchDelaySeconds);
                        if (wait > 0) await DelayUnlessStopped(TimeSpan.FromSeconds(wait));
                        if (_stopLaunch) { i--; continue; } // reported at the top of the loop
                    }
                    var error = RobloxGraphics.Prepare(profile, _settings);
                    if (error != null && !profile.IsNormal) ActivityLog.Add(ActivityType.Error, error, account);
                    previous = profile;
                    changedGraphics |= !profile.IsNormal;
                }

                // Make sure the clients already open won't be closed by this one.
                if (MultiInstance.State != MultiInstanceState.Off) await UnlockClientsAsync(wait: true);
                _pidsBeforeLaunch = RunningClientIds();

                _lastLaunchAt = DateTime.Now;
                var trackerId = await RobloxLauncher.LaunchAsync(account, target);
                _tracker.RegisterLaunch(account, trackerId, target);
                account.LastLaunched = DateTime.Now;
                account.Status = target == null ? "Launched" : "Joined game";
                ActivityLog.Add(ActivityType.Launch,
                    (target == null ? "Launched Roblox." : $"Launched into {target.Describe()}.") +
                        (profiles[account].IsNormal ? "" : $" ({profiles[account]})"),
                    account);
            }
            catch (Exception ex)
            {
                failed++;
                account.Status = ex is InvalidCookieException ? "Login expired" : "Failed";
                ActivityLog.Add(ex is InvalidCookieException ? ActivityType.LoginExpired : ActivityType.Error,
                    $"Launch failed: {ex.Message}", account);
                SetStatus($"{account.Label}: {ex.Message}");
                if (ex is not InvalidCookieException) _ = IsOutageAsync(); // shows a banner if Roblox is down
                continue;
            }

            // Give each client time to start (and remove its lock) before opening the next one.
            if (i < accounts.Count - 1)
                await WaitForClientToStartAsync(launchedAt: _lastLaunchAt);
        }
        }
        finally
        {
            SetTaskbarProgress(0, 0, false); // done (or stopped): back to a plain icon
        }

        Save();
        _ = RefreshPresenceSoonAsync();
        if (changedGraphics) _ = RestoreGraphicsLaterAsync();
        return failed;
    }

    private HashSet<int> _pidsBeforeLaunch = new();

    /// <summary>
    /// Fills Reprole's taskbar button like a progress bar while launching ("3 of 8 opened"), red
    /// once one has failed. total 0 clears it.
    /// </summary>
    private void SetTaskbarProgress(int total, int done, bool problem)
    {
        try
        {
            var info = TaskbarItemInfo ??= new System.Windows.Shell.TaskbarItemInfo();
            if (total <= 0)
            {
                info.ProgressState = System.Windows.Shell.TaskbarItemProgressState.None;
                info.Description = "";
                return;
            }
            info.ProgressState = problem
                ? System.Windows.Shell.TaskbarItemProgressState.Error
                : System.Windows.Shell.TaskbarItemProgressState.Normal;
            // Show a sliver for the first one so it's visible straight away.
            info.ProgressValue = Math.Max(0.04, (double)done / total);
            info.Description = $"Launching: {done} of {total} opened";
        }
        catch (Exception) { /* cosmetic */ }
    }

    private static HashSet<int> RunningClientIds()
    {
        var processes = MultiInstance.RunningClients();
        var ids = processes.Select(p => p.Id).ToHashSet();
        foreach (var p in processes) p.Dispose();
        return ids;
    }

    /// <summary>
    /// Waits for the client just launched to open, then removes its one-window lock, so the next
    /// client doesn't close it. Waits at least the launch delay from Settings.
    /// </summary>
    private async Task WaitForClientToStartAsync(DateTime launchedAt)
    {
        // Smart wait: carry on as soon as the new client's game window is up (with a short minimum),
        // instead of always waiting the fixed time from Settings.
        var smart = _settings.SmartLaunchWait;
        var minimum = launchedAt + TimeSpan.FromSeconds(smart ? 2 : Math.Max(1, _settings.LaunchDelaySeconds));
        int? newPid = null;
        if (MultiInstance.State != MultiInstanceState.Off || smart)
        {
            // Wait (up to 20 s) for the new client's process.
            for (var i = 0; i < 40 && newPid == null && !_closing && !_stopLaunch; i++)
            {
                newPid = RunningClientIds().Except(_pidsBeforeLaunch).Cast<int?>().FirstOrDefault();
                if (newPid == null) await Task.Delay(500);
            }

            if (newPid is { } pid && MultiInstance.State != MultiInstanceState.Off)
            {
                // Remove its lock as soon as it appears. If clients haven't been seen to make one
                // (Reprole's own lock stopped them), a couple of checks is enough.
                var tries = _clientsCreateLock == false ? 2 : 10;
                for (var i = 0; i < tries && !_unlockedPids.Contains(pid) && !_closing; i++)
                {
                    await Task.Delay(1000);
                    await UnlockClientsAsync(wait: true);
                }
                if (_unlockedPids.Contains(pid)) _clientsCreateLock = true;
                else _clientsCreateLock ??= false;
            }
        }

        if (smart && newPid is { } started)
        {
            // Its game window means it has started up (and read its settings). At most 45 s.
            var deadline = launchedAt + TimeSpan.FromSeconds(45);
            while (DateTime.Now < deadline && !_closing && !_stopLaunch)
            {
                var hwnd = Native.FindMainWindow(started);
                if (hwnd != IntPtr.Zero && Native.IsGameWindow(hwnd)) break;
                if (!RunningClientIds().Contains(started)) break; // it closed
                await Task.Delay(500);
            }
            var settled = DateTime.Now + TimeSpan.FromSeconds(1);
            if (settled > minimum) minimum = settled;
        }

        var left = minimum - DateTime.Now;
        if (left > TimeSpan.Zero) await DelayUnlessStopped(left);
    }

    /// <summary>Removes Roblox's one-window lock from every running client. Returns how many were removed.</summary>
    /// <param name="wait">Wait for a check already running; otherwise skip if one is.</param>
    private async Task<int> UnlockClientsAsync(bool wait)
    {
        if (MultiInstance.State == MultiInstanceState.Off) return 0;
        if (wait) await _unlockGate.WaitAsync();
        else if (!await _unlockGate.WaitAsync(0)) return 0;
        try
        {
            var pids = RunningClientIds();
            if (pids.Count == 0) return 0;

            SingletonCloser.Result result;
            try { result = await Task.Run(() => SingletonCloser.Close(pids)); }
            catch (Exception ex)
            {
                if (_unlockFailuresLogged.Add(-1))
                    ActivityLog.Add(ActivityType.Error, $"Multi-instance: couldn't check Roblox clients ({ex.Message}).");
                return 0;
            }
            finally { _lastUnlockScan = DateTime.Now; }

            foreach (var (pid, _) in result.Closed)
            {
                if (_unlockedPids.Add(pid))
                    ActivityLog.Add(ActivityType.Info, $"Multi-instance: removed Roblox's one-window lock from a client (process {pid}).");
            }
            foreach (var (pid, error) in result.Failed)
            {
                if (_unlockFailuresLogged.Add(pid))
                    ActivityLog.Add(ActivityType.Error, $"Multi-instance: {error} (process {pid}). Other clients may close when it opens.");
            }
            WriteMultiInstanceDiagnostics(result);

            // With the old clients' locks gone, Reprole can take the lock itself.
            if (MultiInstance.State == MultiInstanceState.Waiting && MultiInstance.TryActivate())
            {
                UpdateMultiInstanceUi();
                SetStatus("Multi-instance is on now: you can open as many Roblox clients as you like.");
                ActivityLog.Add(ActivityType.Info, "Multi-instance turned on.");
            }
            _unlockedPids.IntersectWith(pids.Concat(result.Closed.Select(c => c.Pid)));
            return result.Closed.Count;
        }
        finally
        {
            _unlockGate.Release();
        }
    }

    /// <summary>
    /// Notes which Roblox lock objects each client has (once per client) in multiinstance.log,
    /// to diagnose it if a Roblox update changes how the lock works.
    /// </summary>
    private void WriteMultiInstanceDiagnostics(SingletonCloser.Result result)
    {
        try
        {
            var lines = new List<string>();
            foreach (var group in result.RobloxObjects.GroupBy(o => o.Pid))
            {
                if (!_diagnosedPids.Add(group.Key)) continue;
                lines.Add($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} Reprole {UpdateChecker.CurrentVersion.ToString(3)}, client {group.Key}, " +
                          $"multi-instance {MultiInstance.State}:");
                lines.AddRange(group.Select(o => "    " + o.Name).Distinct());
            }
            if (lines.Count == 0) return;
            Directory.CreateDirectory(Storage.Folder);
            File.AppendAllLines(Path.Combine(Storage.Folder, "multiinstance.log"), lines);
        }
        catch (Exception) { }
    }

    private void ReportLaunch(int count, int failed)
    {
        if (_stopLaunch) return; // the "Stopped" message stays
        if (failed == 0) SetStatus($"Launched {count} account(s).");
        else if (count > 1) SetStatus($"Launched {count - failed} of {count}; {failed} failed (see Status).");
    }

    /// <summary>After alts have started (or closed), put the user's own graphics settings back.</summary>
    private void UpdateReproleCaps()
    {
        RobloxGraphics.ReproleCaps = _accounts.Select(a => a.FpsCap).Append(_settings.AltFpsCap).Where(c => c > 0).ToHashSet();
        RobloxGraphics.ReproleLevels = _accounts.Where(a => !a.LowGraphics).Select(a => a.GraphicsLevel)
            .Append(1).Where(l => l > 0).ToHashSet();
    }

    private async Task RestoreGraphicsLaterAsync()
    {
        UpdateReproleCaps();
        await Task.Delay(TimeSpan.FromSeconds(20));
        if (_busy || _closing) return; // the next launch sets what it needs
        RobloxGraphics.RestoreNormal(_settings);
    }

    private async Task RefreshPresenceSoonAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(20));
        if (!_closing) await RefreshPresenceAsync();
    }

    private async Task RememberPlaceAsync(string input, long placeId, string? knownName = null)
    {
        var existing = _settings.RecentPlaces.FirstOrDefault(p => p.Input == input);
        var name = knownName ?? existing?.Name;
        if (string.IsNullOrEmpty(name) || name.StartsWith("Place "))
            name = await RobloxApi.GetPlaceNameAsync(placeId) ?? $"Place {placeId}";

        _settings.RecentPlaces.RemoveAll(p => p.Input == input);
        _settings.RecentPlaces.Insert(0, new RecentPlace { Input = input, Name = name, PlaceId = placeId });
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
        // Offer the next login straight away, so adding many accounts goes quickly.
        var added = 0;
        while (true)
        {
            var login = new LoginWindow { Owner = this };
            if (added > 0) login.Title = $"Add account {added + 1}";
            if (login.ShowDialog() != true || login.Cookie == null) break;
            var account = await AddAccountAsync(login.Cookie);
            if (account == null) break;
            added++;
            if (MessageBox.Show(this, $"{account.Label} (@{account.Username}) was added.\n\nAdd another account now?",
                    "Add via Roblox login", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                break;
        }
        if (added > 1) SetStatus($"Added {added} accounts.");
    }

    private async void OnAddCookieClick(object sender, RoutedEventArgs e)
    {
        var cookie = InputDialog.Ask(this, "Add via cookie",
            "Paste the account's .ROBLOSECURITY cookie (it stays hidden).\n" +
            "Anyone with this cookie can log in as you, so never share it.", isPassword: true);
        if (string.IsNullOrWhiteSpace(cookie)) return;
        ClearClipboardIfContains(RobloxApi.NormalizeCookie(cookie));
        await AddAccountAsync(cookie);
    }

    /// <summary>Clears the clipboard if it still holds a login cookie, so it can't be pasted somewhere by mistake.</summary>
    private static void ClearClipboardIfContains(string secret)
    {
        try
        {
            if (secret.Length > 0 && Clipboard.ContainsText() && Clipboard.GetText().Contains(secret)) Clipboard.Clear();
        }
        catch (Exception) { /* the clipboard is busy */ }
    }

    /// <summary>Adds (or updates) an account from a login cookie. Returns it, or null if that failed.</summary>
    private async Task<Account?> AddAccountAsync(string rawCookie)
    {
        SetBusy(true);
        SetStatus("Checking account…");
        Account account;
        try
        {
            (account, var added) = await UpsertAccountAsync(rawCookie);
            SetStatus(added ? $"Added {account.Username}." : $"Updated the login for {account.Username}.");
            Save();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Couldn't add account", MessageBoxButton.OK, MessageBoxImage.Warning);
            SetStatus("Ready");
            return null;
        }
        finally
        {
            SetBusy(false);
        }

        AccountList.SelectedItem = account;
        AccountList.ScrollIntoView(account);
        await RefreshDetailsAsync(new List<Account> { account }, checkLogins: false);
        account.Robux = await SafeRobuxAsync(account);
        return account;
    }

    /// <summary>Checks a cookie and adds the account, or updates its login if it's already in the list.</summary>
    private async Task<(Account Account, bool Added)> UpsertAccountAsync(string rawCookie)
    {
        var cookie = RobloxApi.NormalizeCookie(rawCookie);
        var user = await RobloxApi.GetAuthenticatedUserAsync(cookie);
        var existing = _accounts.FirstOrDefault(a => a.UserId == user.Id);
        if (existing != null)
        {
            existing.Cookie = cookie;
            existing.Username = user.Name;
            existing.DisplayName = user.DisplayName;
            existing.Status = "Login updated";
            ActivityLog.Add(ActivityType.Info, "Login updated.", existing);
            return (existing, false);
        }

        var account = new Account
        {
            UserId = user.Id,
            Username = user.Name,
            DisplayName = user.DisplayName,
            Cookie = cookie,
            Status = "Added"
        };
        _accounts.Add(account);
        ActivityLog.Add(ActivityType.Info, "Account added.", account);
        return (account, true);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"_\|WARNING:-DO-NOT-SHARE-THIS\.[^\s:;,""']+")]
    private static partial System.Text.RegularExpressions.Regex CookieRegex();

    private async void OnBulkImportClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import cookies from a text file",
            Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;

        // Find every cookie in the file. Lines like "user:pass:cookie" work too.
        var text = File.ReadAllText(dlg.FileName);
        var cookies = CookieRegex().Matches(text).Select(m => m.Value).ToList();
        if (cookies.Count == 0)
        {
            cookies = text.Split('\n')
                .Select(l => RobloxApi.NormalizeCookie(l))
                .Where(l => l.Length > 100 && !l.Contains(' '))
                .ToList();
        }
        cookies = cookies.Distinct().ToList();

        if (cookies.Count == 0)
        {
            MessageBox.Show(this, "No cookies were found in that file. Put one .ROBLOSECURITY cookie on each line.",
                "Import cookies", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show(this, $"Found {cookies.Count} cookie(s). Check and add them?", "Import cookies",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        SetBusy(true);
        int added = 0, updated = 0, failed = 0;
        var changed = new List<Account>();
        try
        {
            for (var i = 0; i < cookies.Count; i++)
            {
                SetStatus($"Importing {i + 1}/{cookies.Count}…");
                try
                {
                    var (account, isNew) = await UpsertAccountAsync(cookies[i]);
                    changed.Add(account);
                    if (isNew) added++; else updated++;
                }
                catch (Exception)
                {
                    failed++;
                }
                await Task.Delay(400); // go easy on Roblox's rate limits
            }
            Save();
        }
        finally
        {
            SetBusy(false);
        }

        var summary = $"Added {added}, updated {updated}" + (failed > 0 ? $", {failed} invalid or expired." : ".");
        SetStatus($"Import finished: {summary}");
        ActivityLog.Add(ActivityType.Info, $"Bulk import: {summary}");
        if (MessageBox.Show(this, $"{summary}\n\nThe file you imported has your logins in plain text, so anyone who opens it " +
                                  "can use your accounts. Delete it now?\n\n" + dlg.FileName,
                "Import cookies", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            try
            {
                // Overwrite it first so the logins aren't left on the disk.
                var length = new FileInfo(dlg.FileName).Length;
                using (var f = new FileStream(dlg.FileName, FileMode.Open, FileAccess.Write, FileShare.None))
                {
                    f.Write(new byte[length]);
                    f.Flush(flushToDisk: true);
                }
                File.Delete(dlg.FileName);
                SetStatus($"Import finished: {summary} The cookie file was deleted.");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Couldn't delete the file: {ex.Message}\nDelete it yourself (and empty the Recycle Bin).",
                    "Import cookies", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        await RefreshDetailsAsync(changed, checkLogins: false);
    }

    // ----- Security -----

    /// <summary>Shows the Lock button only when there's a master password.</summary>
    public void UpdateLockUi() =>
        LockButton.Visibility = Storage.HasMasterPassword ? Visibility.Visible : Visibility.Collapsed;

    private void OnLockClick(object sender, RoutedEventArgs e) => LockNow();

    /// <summary>
    /// Hides Reprole until the master password is typed. Roblox windows, anti-AFK, auto-relaunch and
    /// updates keep working meanwhile.
    /// </summary>
    private void LockNow()
    {
        if (!Storage.HasMasterPassword || _locked || _closing) return;
        _locked = true;
        foreach (var w in OwnedWindows.Cast<Window>().ToList()) w.Close();
        Hide();
        ActivityLog.Add(ActivityType.Info, "Reprole locked.");

        var unlocked = new UnlockWindow(relock: true).ShowDialog() == true;
        if (!unlocked)
        {
            if (!_closing) Application.Current.Shutdown(); // closing the lock window quits Reprole (clients keep running)
            return;
        }
        _locked = false;
        _lastUserInput = DateTime.Now;
        Show();
        Activate();
        ActivityLog.Add(ActivityType.Info, "Reprole unlocked.");
    }

    /// <summary>Locks Reprole after the chosen time without you using the PC.</summary>
    private void CheckAutoLock()
    {
        if (_settings.AutoLockMinutes <= 0 || !Storage.HasMasterPassword || _locked) return;

        // Anti-AFK's key presses count as input to Windows, so ignore input made while it runs.
        var idle = Native.IdleTime();
        var input = DateTime.Now - idle;
        var antiAfkInput = _antiAfk != null && (_antiAfk.IsBusy || (input - _antiAfk.LastRunEnded).Duration() < TimeSpan.FromSeconds(3));
        if (!antiAfkInput && input > _lastUserInput) _lastUserInput = input;

        if (DateTime.Now - _lastUserInput >= TimeSpan.FromMinutes(_settings.AutoLockMinutes))
            Dispatcher.BeginInvoke(LockNow);
    }

    /// <summary>Once, after updating to this version: suggest a master password if there isn't one.</summary>
    private void OfferMasterPasswordOnce()
    {
        if (_settings.OfferedMasterPassword || Storage.HasMasterPassword || _accounts.Count == 0 || !_accountsLoaded) return;
        _settings.OfferedMasterPassword = true;
        Storage.SaveSettings(_settings);
        if (MessageBox.Show(this,
                "Protect your saved logins with a master password?\n\n" +
                "Right now any program running on your Windows account could read them. With a master password, " +
                "nobody can open them without it, and you type it when Reprole starts.\n\n" +
                "You can set or remove it any time in Settings → Security.",
                "Master password", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            if (SecurityDialogs.SetMasterPassword(this, _accounts)) UpdateLockUi();
        }
    }

    private async void OnSignOutOthersClick(object sender, RoutedEventArgs e)
    {
        var selected = SelectedAccounts();
        if (selected.Count == 0 || _busy) return;
        if (MessageBox.Show(this,
                $"Sign {(selected.Count == 1 ? selected[0].Label : $"{selected.Count} accounts")} out of every other device and browser?\n\n" +
                "Use this if you think someone else has your login. Any copy of it stops working; Reprole gets a fresh login " +
                "and keeps working. You'll need to log in again in your browser and on other devices, " +
                "and this account's open Roblox window may disconnect.",
                "Sign out everywhere else", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        SetBusy(true);
        var done = 0;
        try
        {
            foreach (var account in selected)
            {
                SetStatus($"Signing {account.Label} out everywhere else…");
                try
                {
                    var fresh = await RobloxApi.SignOutOtherSessionsAsync(account.Cookie);
                    var user = await RobloxApi.GetAuthenticatedUserAsync(fresh);
                    if (user.Id != account.UserId) throw new InvalidOperationException("Roblox sent a login for a different account.");
                    account.Cookie = fresh;
                    account.Status = "Signed out elsewhere";
                    Save();
                    done++;
                    ActivityLog.Add(ActivityType.Info, "Signed out of every other device and browser; Reprole has a fresh login.", account);
                }
                catch (InvalidCookieException)
                {
                    account.Status = "Login expired";
                    ActivityLog.Add(ActivityType.LoginExpired, "Login expired; log in again.", account);
                }
                catch (Exception ex)
                {
                    // If the old login stopped working without a new one, ask for a fresh login.
                    var stillValid = false;
                    try { stillValid = (await RobloxApi.GetAuthenticatedUserAsync(account.Cookie)).Id == account.UserId; }
                    catch (Exception) { }
                    account.Status = stillValid ? "Failed" : "Login expired";
                    ActivityLog.Add(ActivityType.Error, $"Sign out everywhere else failed: {ex.Message}" +
                        (stillValid ? "" : " The old login no longer works; log in again."), account);
                }
            }
        }
        finally
        {
            SetBusy(false);
        }
        SetStatus($"Signed {done} of {selected.Count} account(s) out everywhere else." + (done < selected.Count ? " See the Status column." : ""));
    }

    private async void OnReloginClick(object sender, RoutedEventArgs e)
    {
        if (AccountList.SelectedItems.Count == 1 && AccountList.SelectedItem is Account account)
            await ReloginAsync(account);
    }

    /// <summary>Opens the login window for an account whose login expired, and updates it.</summary>
    /// <returns>True if the account is logged in again, false if it failed, null if the login window was closed.</returns>
    private async Task<bool?> ReloginAsync(Account account, string? title = null)
    {
        if (_busy) return false;
        var login = new LoginWindow(account.Username) { Owner = this };
        if (title != null) login.Title = title;
        if (login.ShowDialog() != true || login.Cookie == null) return null;
        var fixedIt = false;

        SetBusy(true);
        try
        {
            var cookie = RobloxApi.NormalizeCookie(login.Cookie);
            var user = await RobloxApi.GetAuthenticatedUserAsync(cookie);
            if (user.Id != account.UserId)
            {
                var r = MessageBox.Show(this,
                    $"You logged in as {user.Name}, not {account.Username}.\n\nAdd {user.Name} as a separate account?",
                    "Log in again", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (r == MessageBoxResult.Yes) await UpsertAccountAsync(cookie);
            }
            else
            {
                account.Cookie = cookie;
                account.Username = user.Name;
                account.DisplayName = user.DisplayName;
                account.Status = "Logged in";
                ActivityLog.Add(ActivityType.Info, "Logged in again.", account);
                SetStatus($"{account.Label} is logged in again.");
                fixedIt = true;
            }
            Save();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Log in again", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false);
        }
        account.Robux = await SafeRobuxAsync(account);
        return fixedIt;
    }

    /// <summary>Opens the Roblox login for each account whose login expired, one after another.</summary>
    private async void OnReloginExpiredClick(object sender, RoutedEventArgs e)
    {
        if (_busy || _accounts.Count == 0) return;
        var expired = _accounts.Where(a => a.Status == "Login expired").ToList();
        if (expired.Count == 0)
        {
            if (MessageBox.Show(this, "No account is marked as expired right now. Check every login first?", "Log in again",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            SetBusy(true);
            try { await RefreshDetailsAsync(_accounts.ToList(), checkLogins: true); }
            finally { SetBusy(false); }
            expired = _accounts.Where(a => a.Status == "Login expired").ToList();
            if (expired.Count == 0)
            {
                MessageBox.Show(this, "Every login is working. Nothing to do.", "Log in again", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
        }

        if (MessageBox.Show(this,
                $"{expired.Count} account(s) need logging in again:\n\n{string.Join("\n", expired.Select(a => "• " + a.Label))}\n\n" +
                "The Roblox login opens for each one in turn, with the username filled in.",
                "Log in again", MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;

        int done = 0, skipped = 0;
        for (var i = 0; i < expired.Count; i++)
        {
            var account = expired[i];
            var result = await ReloginAsync(account, $"Log in again ({i + 1} of {expired.Count}): {account.Username}");
            if (result == true) { done++; continue; }
            if (i < expired.Count - 1)
            {
                var next = MessageBox.Show(this, $"{account.Label} wasn't logged in again.\n\nYes: go on to the next account\nNo: stop here",
                    "Log in again", MessageBoxButton.YesNo, MessageBoxImage.Question);
                skipped++;
                if (next != MessageBoxResult.Yes) break;
            }
            else skipped++;
        }
        SetStatus($"Logged in again: {done} of {expired.Count}." + (skipped > 0 ? $" {skipped} skipped." : ""));
        if (done > 0) AlertBanner.Visibility = Visibility.Collapsed;
    }

    // ----- Friending your own accounts -----

    private async void OnFriendAccountsClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var accounts = SelectedAccounts();
        if (accounts.Count < 2) accounts = _accounts.Where(a => a.Status != "Login expired" && !a.IsBanned).ToList();
        if (accounts.Count < 2)
        {
            MessageBox.Show(this, "You need at least two working accounts.", "Friend my accounts");
            return;
        }
        var pairs = accounts.Count * (accounts.Count - 1) / 2;
        if (MessageBox.Show(this,
                $"Make these {accounts.Count} accounts friends with each other? (Up to {pairs} friend requests; " +
                $"{(SelectedAccounts().Count >= 2 ? "the selected accounts" : "all your working accounts")}.)\n\n" +
                "Each request is sent by one account and accepted by the other. It takes a few seconds per pair. " +
                "Roblox sometimes asks for a captcha, which Reprole can't do for you; those pairs are listed at the end.",
                "Friend my accounts", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;

        SetBusy(true);
        int made = 0, already = 0, failed = 0;
        var captcha = new List<string>();
        var limit = new HashSet<string>();
        try
        {
            for (var i = 0; i < accounts.Count; i++)
            {
                var a = accounts[i];
                var others = accounts.Skip(i + 1).ToList();
                if (others.Count == 0) break;

                Dictionary<long, string> statuses;
                try { statuses = await RobloxApi.GetFriendStatusesAsync(a.UserId, others.Select(o => o.UserId), a.Cookie); }
                catch (Exception) { failed += others.Count; continue; }

                foreach (var b in others)
                {
                    SetStatus($"Friending {a.Label} and {b.Label}…");
                    var status = statuses.GetValueOrDefault(b.UserId, "NotFriends");
                    try
                    {
                        if (status == "Friends") { already++; continue; }

                        FriendResult result;
                        if (status == "RequestReceived")
                            result = await RobloxApi.AcceptFriendRequestAsync(b.UserId, a.Cookie); // b already asked a
                        else
                        {
                            result = status == "RequestSent" ? FriendResult.Done : await RobloxApi.SendFriendRequestAsync(b.UserId, a.Cookie);
                            if (result == FriendResult.Done)
                            {
                                await Task.Delay(800);
                                result = await RobloxApi.AcceptFriendRequestAsync(a.UserId, b.Cookie);
                            }
                        }

                        switch (result)
                        {
                            case FriendResult.Done: made++; break;
                            case FriendResult.AlreadyFriends: already++; break;
                            case FriendResult.Captcha: captcha.Add($"{a.Label} + {b.Label}"); break;
                            case FriendResult.LimitReached: limit.Add($"{a.Label} or {b.Label}"); break;
                            default: failed++; break;
                        }
                    }
                    catch (Exception) { failed++; }
                    await Task.Delay(1500); // go easy on Roblox
                }
            }
        }
        finally
        {
            SetBusy(false);
        }

        var summary = $"New friendships: {made}. Already friends: {already}." + (failed > 0 ? $" Failed: {failed}." : "");
        ActivityLog.Add(ActivityType.Info, "Friend my accounts: " + summary);
        SetStatus(summary);
        MessageBox.Show(this, summary +
            (captcha.Count > 0 ? $"\n\nRoblox asked for a captcha for these (send the request yourself on roblox.com):\n{string.Join("\n", captcha.Take(15))}" : "") +
            (limit.Count > 0 ? $"\n\nFriend limit reached: {string.Join(", ", limit.Take(10))}" : ""),
            "Friend my accounts", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // ----- Account details (avatar, login, Robux) -----

    /// <summary>
    /// Updates the account pictures. Saved pictures show straight away; only changed ones are
    /// downloaded. Pictures Roblox is still making are asked for again a little later.
    /// </summary>
    private async Task RefreshAvatarsAsync(List<Account> accounts)
    {
        var missing = accounts;
        for (var attempt = 0; attempt < 3 && missing.Count > 0; attempt++)
        {
            if (attempt > 0) await Task.Delay(TimeSpan.FromSeconds(attempt * 10));
            try
            {
                var urls = await RobloxApi.GetAvatarUrlsAsync(missing.Select(a => a.UserId), size: 150);
                await Task.WhenAll(missing.Where(a => urls.ContainsKey(a.UserId)).Select(async a =>
                {
                    var url = urls[a.UserId];
                    a.AvatarUrl = url;
                    var image = await AvatarCache.GetAsync(a.UserId, url);
                    if (image != null) a.AvatarImage = image;
                }));
                missing = missing.Where(a => !urls.ContainsKey(a.UserId)).ToList();
            }
            catch (Exception) { /* pictures are optional; try again */ }
        }
    }

    private async Task RefreshDetailsAsync(List<Account> accounts, bool checkLogins)
    {
        if (accounts.Count == 0) return;

        _ = RefreshAvatarsAsync(accounts);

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

            var ban = await RobloxApi.GetModerationAsync(a.Cookie);
            if (ban != null)
            {
                if (a.BanStatus != ban) ActivityLog.Add(ActivityType.Banned, $"Account is banned: {ban}.", a);
                a.BanStatus = ban;
                a.Status = "Banned";
            }
            else a.BanStatus = "";
        }
        catch (InvalidCookieException)
        {
            // A terminated account's login stops working too; tell the two apart.
            if (await RobloxApi.IsTerminatedAsync(a.UserId) == true)
            {
                if (a.BanStatus != "Terminated") ActivityLog.Add(ActivityType.Banned, "Account is terminated (permanently banned).", a);
                a.BanStatus = "Terminated";
                a.Status = "Terminated";
                return;
            }
            if (a.Status != "Login expired")
                ActivityLog.Add(ActivityType.LoginExpired, "The saved login has expired. Right-click → Log in again.", a);
            a.Status = "Login expired";
        }
        catch (Exception) { a.Status = "Couldn't check"; }
    }

    private static async Task<long?> SafeRobuxAsync(Account a)
    {
        try { return await RobloxApi.GetRobuxAsync(a.UserId, a.Cookie); }
        catch (Exception) { return null; }
    }

    // ----- Managing accounts -----

    private void OnEditClick(object sender, RoutedEventArgs e)
    {
        var selected = SelectedAccounts();
        if (selected.Count == 0) return;
        if (new AccountEditWindow(selected) { Owner = this }.ShowDialog() != true) return;
        Save();
        _view.Refresh();
        if (selected.Count > 1) SetStatus($"Updated {selected.Count} accounts.");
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
        if (MessageBox.Show(this, $"Remove {names} from Reprole?\n\nThis doesn't delete the Roblox account. " +
                $"You can get it back from ♻ Recently removed for {Storage.KeepRemovedFor.Days} days.",
                "Remove account", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        MoveToRecentlyRemoved(selected, "Account removed.");
        SetStatus($"Removed {selected.Count} account(s). Changed your mind? Click ♻ Recently removed.");
    }

    /// <summary>Takes accounts out of the list and keeps them in "Recently removed" for a while.</summary>
    private void MoveToRecentlyRemoved(List<Account> accounts, string logMessage)
    {
        foreach (var a in accounts)
        {
            var client = _tracker.FindByAccount(a);
            if (client != null) client.CloseRequested = true; // don't relaunch a removed account
            _accounts.Remove(a);
            a.RemovedAt = DateTime.Now;
            a.Status = "";
            Storage.Removed.RemoveAll(r => r.UserId == a.UserId);
            Storage.Removed.Insert(0, a);
            ActivityLog.Add(ActivityType.Info, logMessage, a);
        }
        if (accounts.Any(a => a.UserId == _settings.MainAccountId))
        {
            _settings.MainAccountId = 0;
            Storage.SaveSettings(_settings);
            UpdateMainBadges();
        }
        Save();
        RefreshGroupFilter();
        UpdateUi();
    }

    private void OnRecentlyRemovedClick(object sender, RoutedEventArgs e)
    {
        if (!_accountsLoaded) return;
        Storage.Removed.RemoveAll(a => a.RemovedAt is { } at && DateTime.Now - at > Storage.KeepRemovedFor);
        if (Storage.Removed.Count == 0)
        {
            MessageBox.Show(this, $"No accounts were removed in the last {Storage.KeepRemovedFor.Days} days.",
                "Recently removed", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        static string Ago(Account a)
        {
            var t = DateTime.Now - (a.RemovedAt ?? DateTime.Now);
            var when = t.TotalDays >= 1 ? $"{(int)t.TotalDays} day(s) ago" : t.TotalHours >= 1 ? $"{(int)t.TotalHours} hour(s) ago" : "just now";
            var left = Storage.KeepRemovedFor - t;
            return $"removed {when}, deleted in {Math.Max(1, (int)Math.Ceiling(left.TotalDays))} day(s)";
        }

        var picker = new AccountPickerWindow(Storage.Removed.ToList(), new List<long>(), "",
            header: "Tick the accounts to put back in Reprole. Their saved logins are kept (still encrypted), " +
                    $"and they're deleted for good {Storage.KeepRemovedFor.Days} days after being removed.",
            okText: "Restore", describe: Ago, extraText: "Delete forever")
        { Owner = this, Title = "Recently removed" };
        if (picker.ShowDialog() != true) return;

        if (picker.ExtraChosen)
        {
            if (MessageBox.Show(this, $"Delete {picker.Picked.Count} account(s) for good? Their saved logins are erased " +
                    "and can't be restored.", "Delete forever", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            foreach (var a in picker.Picked)
            {
                Storage.Removed.Remove(a);
                a.Cookie = "";
                ActivityLog.Add(ActivityType.Info, "Account deleted for good.", a);
            }
            Save();
            SetStatus($"Deleted {picker.Picked.Count} account(s) for good.");
            return;
        }

        var restored = new List<Account>();
        var alreadyThere = 0;
        foreach (var a in picker.Picked)
        {
            Storage.Removed.Remove(a);
            if (_accounts.Any(x => x.UserId == a.UserId)) { alreadyThere++; continue; } // added again since
            a.RemovedAt = null;
            _accounts.Add(a);
            restored.Add(a);
            ActivityLog.Add(ActivityType.Info, "Account restored.", a);
        }
        Save();
        RefreshGroupFilter();
        AccountList.SelectedItems.Clear();
        foreach (var a in restored) AccountList.SelectedItems.Add(a);
        if (restored.Count > 0) AccountList.ScrollIntoView(restored[^1]);
        SetStatus($"Restored {restored.Count} account(s)." +
                  (alreadyThere > 0 ? $" {alreadyThere} were already in the list (added again), so the old copy was dropped." : ""));
        if (restored.Count > 0) _ = RefreshDetailsAsync(restored, checkLogins: true);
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

    private ActivityWindow? _activityWindow;

    private void OnActivityClick(object sender, RoutedEventArgs e)
    {
        if (_activityWindow is { IsLoaded: true })
        {
            _activityWindow.Activate();
            return;
        }
        _activityWindow = new ActivityWindow { Owner = this };
        _activityWindow.Show();
    }

    private async void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        var dlg = new SettingsWindow(_settings, _accounts) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            _perf?.Invalidate();
            _muteState = "";
            ThemeManager.Apply(_settings.Theme, _settings.AccentColor);
            _totalsKey = ""; // redraw the totals in the new theme's colours
            _antiAfk?.Reschedule();
            await RefreshPresenceAsync();
        }
        if (dlg.Imported.Count > 0)
            await RefreshDetailsAsync(dlg.Imported, checkLogins: true);
        if (dlg.RestoreBackup is { } backup) RestoreBackupAndRestart(backup);
    }

    // ----- Search -----

    private void OnSearchChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        _view.Refresh();
        UpdateUi();
    }

    private bool MatchesSearch(object item)
    {
        if (item is not Account a) return true;
        if (_groupFilter != null && !a.Groups.Contains(_groupFilter, StringComparer.OrdinalIgnoreCase)) return false;
        var q = SearchBox?.Text.Trim();
        if (string.IsNullOrEmpty(q)) return !a.IsHidden || _showHidden; // a search finds hidden accounts too
        return a.SearchText.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    // ----- Hidden accounts -----

    private bool _showHidden;

    /// <summary>Account menu: hides the selected accounts, or shows them again if they're all hidden.</summary>
    private void OnHideAccountClick(object sender, RoutedEventArgs e)
    {
        var selected = SelectedAccounts();
        if (selected.Count == 0) return;
        var hide = !selected.All(a => a.IsHidden);

        foreach (var a in selected)
        {
            a.IsHidden = hide;
            var from = _accounts.IndexOf(a);
            if (from < 0) continue;
            // Hidden accounts sit at the bottom of the list; shown ones go just above them.
            int to;
            if (hide) to = _accounts.Count - 1;
            else
            {
                to = _accounts.Count;
                for (var i = 0; i < _accounts.Count; i++)
                    if (_accounts[i].IsHidden && _accounts[i] != a) { to = i; break; }
            }
            if (!hide && to > from) to--; // the account itself is above that spot already
            _accounts.Move(from, Math.Clamp(to, 0, _accounts.Count - 1));
        }
        Save();
        _view.Refresh();
        UpdateUi();

        var n = selected.Count;
        SetStatus(hide
            ? $"Hid {n} account{(n == 1 ? "" : "s")}. They're under \"Show hidden accounts\" below the list, and a search still finds them."
            : $"{n} account{(n == 1 ? " is" : "s are")} back in the list.");
    }

    private void OnShowHiddenClick(object sender, RoutedEventArgs e)
    {
        _showHidden = !_showHidden;
        _view.Refresh();
        UpdateUi();
    }

    private void UpdateHiddenToggle()
    {
        if (HiddenToggle == null) return;
        var hidden = _accounts.Count(a => a.IsHidden);
        if (hidden == 0 && _showHidden) _showHidden = false;
        HiddenToggle.Visibility = hidden > 0 ? Visibility.Visible : Visibility.Collapsed;
        HiddenToggle.Content = _showHidden
            ? $"▴  Hide the {hidden} hidden account{(hidden == 1 ? "" : "s")}"
            : $"▾  Show {hidden} hidden account{(hidden == 1 ? "" : "s")}";
    }

    // ----- Account groups -----

    private const string AllAccountsItem = "All accounts";
    private string? _groupFilter;
    private bool _refreshingGroups;

    private List<string> AllGroups() =>
        _accounts.SelectMany(a => a.Groups).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g, StringComparer.OrdinalIgnoreCase).ToList();

    private void RefreshGroupFilter()
    {
        _refreshingGroups = true;
        var groups = AllGroups();
        if (_groupFilter != null && !groups.Contains(_groupFilter, StringComparer.OrdinalIgnoreCase)) _groupFilter = null;
        GroupFilter.ItemsSource = new[] { AllAccountsItem }.Concat(groups).ToList();
        GroupFilter.SelectedItem = _groupFilter ?? AllAccountsItem;
        GroupFilter.Visibility = groups.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DeleteGroupButton.Visibility = _groupFilter != null ? Visibility.Visible : Visibility.Collapsed;
        _refreshingGroups = false;
    }

    private void OnGroupFilterChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_refreshingGroups) return;
        var chosen = GroupFilter.SelectedItem as string;
        _groupFilter = chosen == null || chosen == AllAccountsItem ? null : chosen;
        DeleteGroupButton.Visibility = _groupFilter != null ? Visibility.Visible : Visibility.Collapsed;
        _view.Refresh();

        // Select the whole group, ready to Launch or Join.
        if (_groupFilter != null) AccountList.SelectAll();
        else AccountList.UnselectAll();
        UpdateUi();
        if (_groupFilter != null)
            SetStatus($"Group \"{_groupFilter}\": {AccountList.SelectedItems.Count} account(s) selected. Press Launch selected or Join.");
    }

    private void OnDeleteGroupClick(object sender, RoutedEventArgs e)
    {
        if (_groupFilter is not { } group) return;
        if (MessageBox.Show(this, $"Delete the group \"{group}\"? The accounts in it are kept.", "Delete group",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        foreach (var a in _accounts)
            if (a.Groups.Contains(group, StringComparer.OrdinalIgnoreCase))
                a.SetGroups(a.Groups.Where(g => !g.Equals(group, StringComparison.OrdinalIgnoreCase)));
        _groupFilter = null;
        Save();
        RefreshGroupFilter();
        _view.Refresh();
        UpdateUi();
    }

    private void OnAccountMenuOpening(object sender, System.Windows.Controls.ContextMenuEventArgs e)
    {
        var selected = SelectedAccounts();
        ShowWindowMenuItem.IsEnabled = selected.Any(a => _tracker.FindByAccount(a) != null);
        LowGfxMenuItem.IsChecked = selected.Count > 0 && selected.All(a => a.LowGraphics);
        PinMenuItem.IsChecked = selected.Count > 0 && selected.All(a => a.PinOnTop);
        HideMenuItem.Header = selected.Count > 0 && selected.All(a => a.IsHidden) ? "Show in the list again" : "Hide from the list";
        MainMenuItem.IsChecked = selected.Count == 1 && selected[0].UserId == _settings.MainAccountId;
        MainMenuItem.IsEnabled = selected.Count == 1;
        var hasMain = _accounts.Any(a => a.UserId == _settings.MainAccountId);
        FollowMenuItem.IsEnabled = hasMain && selected.Count > 0 && selected.All(a => a.UserId != _settings.MainAccountId);
        FollowMenuItem.IsChecked = selected.Count > 0 && selected.All(a => a.FollowMain);
        FollowMenuItem.ToolTip = hasMain ? "This account joins whatever server your main account joins" : "Set a main account first (right-click it → Main account)";

        JoinServerOfMenu.Items.Clear();
        foreach (var other in _accounts.Where(a => a.ServerJobId != null && !selected.Contains(a)))
        {
            var item = new System.Windows.Controls.MenuItem
            {
                Header = $"{other.Label}  ({other.PresenceText.Replace("In game: ", "")})".Replace("  ()", ""),
                ToolTip = other.ServerTooltip,
            };
            item.Click += async (_, _) => await JoinServerOfAsync(other);
            JoinServerOfMenu.Items.Add(item);
        }
        JoinServerOfMenu.IsEnabled = selected.Count > 0 && JoinServerOfMenu.Items.Count > 0;
        JoinServerOfMenu.ToolTip = JoinServerOfMenu.Items.Count > 0
            ? "Send the selected accounts into the exact server one of your other accounts is in"
            : "None of your other accounts is in a server Reprole can see";

        FpsMenu.Items.Clear();
        foreach (var fps in new[] { 0, 60, 120, 144, 240 })
        {
            var item = new System.Windows.Controls.MenuItem
            {
                Header = fps == 0 ? "Don't change" : $"{fps} FPS",
                IsCheckable = true,
                IsChecked = selected.Count > 0 && selected.All(a => a.FpsCap == fps),
            };
            item.Click += (_, _) => SetFpsCap(fps);
            FpsMenu.Items.Add(item);
        }
        FpsMenu.IsEnabled = selected.Count > 0;

        GfxLevelMenu.Items.Clear();
        for (var level = 0; level <= 10; level++)
        {
            var lvl = level;
            var item = new System.Windows.Controls.MenuItem
            {
                Header = lvl == 0 ? "Don't change" : lvl switch { 1 => "1 (lowest)", 10 => "10 (best)", _ => lvl.ToString() },
                IsCheckable = true,
                IsChecked = selected.Count > 0 && selected.All(a => !a.LowGraphics && a.GraphicsLevel == lvl),
            };
            item.Click += (_, _) => SetGraphicsLevel(lvl);
            GfxLevelMenu.Items.Add(item);
            if (lvl == 0) GfxLevelMenu.Items.Add(new System.Windows.Controls.Separator());
        }
        GfxLevelMenu.IsEnabled = selected.Count > 0;

        GroupsMenu.Items.Clear();
        var newGroup = new System.Windows.Controls.MenuItem { Header = "New group with selected…" };
        newGroup.Click += (_, _) => AddToNewGroup();
        GroupsMenu.Items.Add(newGroup);

        var groups = AllGroups();
        if (groups.Count > 0) GroupsMenu.Items.Add(new System.Windows.Controls.Separator());
        foreach (var group in groups)
        {
            var inGroup = selected.Count > 0 && selected.All(a => a.Groups.Contains(group, StringComparer.OrdinalIgnoreCase));
            var item = new System.Windows.Controls.MenuItem { Header = group, IsCheckable = true, IsChecked = inGroup,
                ToolTip = inGroup ? "Remove the selected accounts from this group" : "Add the selected accounts to this group" };
            item.Click += (_, _) => SetGroupMembership(group, add: !inGroup);
            GroupsMenu.Items.Add(item);
        }
        GroupsMenu.IsEnabled = selected.Count > 0;
    }

    private void AddToNewGroup()
    {
        var name = InputDialog.Ask(this, "New group", "Name for the group (like \"Farm alts\"):")?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        SetGroupMembership(name, add: true);
    }

    private void SetGroupMembership(string group, bool add)
    {
        var selected = SelectedAccounts();
        foreach (var a in selected)
        {
            if (add) a.SetGroups(a.Groups.Append(group));
            else a.SetGroups(a.Groups.Where(g => !g.Equals(group, StringComparison.OrdinalIgnoreCase)));
        }
        Save();
        RefreshGroupFilter();
        _view.Refresh();
        UpdateUi();
        SetStatus(add ? $"Added {selected.Count} account(s) to \"{group}\"." : $"Removed {selected.Count} account(s) from \"{group}\".");
    }

    private void SetFpsCap(int fps)
    {
        var selected = SelectedAccounts();
        foreach (var a in selected) a.FpsCap = fps;
        Save();
        var alts = selected.Count(a => a.LowGraphics);
        SetStatus((fps == 0 ? $"{selected.Count} account(s) will launch with your own frame rate setting."
                            : $"{selected.Count} account(s) will launch at up to {fps} FPS.") +
                  (alts > 0 ? $" {alts} of them use low graphics, so the alt cap from Settings applies instead." : "") +
                  " Open clients change next time they launch.");
    }

    private void SetGraphicsLevel(int level)
    {
        var selected = SelectedAccounts();
        if (selected.Count == 0) return;
        var wereLow = selected.Count(a => a.LowGraphics);
        foreach (var a in selected)
        {
            a.GraphicsLevel = level;
            if (level > 0) a.LowGraphics = false; // a chosen level replaces low graphics
        }
        Save();
        UpdateReproleCaps();
        SetStatus((level == 0 ? $"{selected.Count} account(s) will launch with your own graphics level."
                              : $"{selected.Count} account(s) will launch at graphics level {level}.") +
                  (level > 0 && wereLow > 0 ? $" Low graphics was turned off for {wereLow} of them." : "") +
                  (level == 0 && wereLow > 0 ? $" {wereLow} of them still use low graphics." : "") +
                  " Open clients change next time they launch.");
    }

    private void OnPinClick(object sender, RoutedEventArgs e)
    {
        var selected = SelectedAccounts();
        if (selected.Count == 0) return;
        var on = !selected.All(a => a.PinOnTop);
        foreach (var a in selected) a.PinOnTop = on;
        Save();
        ApplyPins();
        SetStatus(on ? $"Pinned {selected.Count} account(s)' Roblox window on top." : $"Unpinned {selected.Count} account(s)' Roblox window.");
    }

    /// <summary>Keeps pinned accounts' windows on top (re-applied, since Roblox can reset it).</summary>
    private void ApplyPins()
    {
        var alive = new HashSet<int>();
        foreach (var c in _tracker.Clients)
        {
            alive.Add(c.Pid);
            var want = c.Account.PinOnTop;
            var had = _pinned.TryGetValue(c.Pid, out var h) && h;
            if (!want && !had) continue;
            var hwnd = Native.FindMainWindow(c.Pid);
            if (hwnd == IntPtr.Zero) continue;
            Native.SetTopmost(hwnd, want);
            _pinned[c.Pid] = want;
        }
        foreach (var pid in _pinned.Keys.Where(p => !alive.Contains(p)).ToList()) _pinned.Remove(pid);
    }

    // ----- Main account and followers -----

    private void UpdateMainBadges()
    {
        foreach (var a in _accounts) a.IsMain = a.UserId == _settings.MainAccountId && a.UserId != 0;
    }

    private void OnMainAccountClick(object sender, RoutedEventArgs e)
    {
        if (SelectedAccounts() is not [var account]) return;
        var on = _settings.MainAccountId != account.UserId;
        _settings.MainAccountId = on ? account.UserId : 0;
        if (on) account.FollowMain = false;
        Storage.SaveSettings(_settings);
        Save();
        UpdateMainBadges();
        _lastFollowedJob = _pendingMainJob = null;
        SetStatus(on
            ? $"{account.Label} is your main account. Right-click other accounts → Follow main account to have them join its server."
            : $"{account.Label} is no longer your main account.");
    }

    private void OnFollowMainClick(object sender, RoutedEventArgs e)
    {
        var selected = SelectedAccounts().Where(a => a.UserId != _settings.MainAccountId).ToList();
        if (selected.Count == 0) return;
        var on = !selected.All(a => a.FollowMain);
        foreach (var a in selected) a.FollowMain = on;
        Save();
        _lastFollowedJob = _pendingMainJob = null; // check again straight away
        var main = _accounts.FirstOrDefault(a => a.UserId == _settings.MainAccountId);
        SetStatus(on
            ? $"{selected.Count} account(s) will join whatever server {main?.Label ?? "your main"} joins (checked every 10 seconds)."
            : $"{selected.Count} account(s) no longer follow your main account.");
    }

    /// <summary>
    /// Every 10 seconds: if the main account has moved to a new server, sends every "follow main"
    /// account there (closing their old client first).
    /// </summary>
    private async Task FollowMainAsync()
    {
        if (_following || _busy || _locked || _closing) return;
        var main = _accounts.FirstOrDefault(a => a.UserId == _settings.MainAccountId);
        var followers = _accounts.Where(a => a.FollowMain && a != main && !a.IsBanned).ToList();
        if (main == null || followers.Count == 0) return;

        _following = true;
        try
        {
            var server = await GetServerAsync(main);
            if (server == null) { _pendingMainJob = null; return; }
            if (server.Value.JobId == _lastFollowedJob) return;

            // Wait for it to stay in the same server for one more check (it may be teleporting).
            if (_pendingMainJob != server.Value.JobId) { _pendingMainJob = server.Value.JobId; return; }
            _lastFollowedJob = server.Value.JobId;

            var toMove = new List<Account>();
            foreach (var f in followers)
                if ((await GetServerAsync(f))?.JobId != server.Value.JobId) toMove.Add(f);
            if (toMove.Count == 0 || _busy) return;

            ActivityLog.Add(ActivityType.Info, $"Following {main.Label}: sending {toMove.Count} account(s) to its server in place {server.Value.PlaceId}.");
            SetStatus($"Following {main.Label} into its new server…");
            await CloseClientsAndWaitAsync(toMove);
            await LaunchAsync(toMove, new JoinTarget { PlaceId = server.Value.PlaceId, JobId = server.Value.JobId }, interactive: false);
        }
        catch (Exception) { /* try again next time */ }
        finally
        {
            _following = false;
        }
    }

    /// <summary>Sends the selected accounts into the server another of your accounts is in.</summary>
    private async Task JoinServerOfAsync(Account host)
    {
        var selected = SelectedAccounts().Where(a => a != host).ToList();
        if (selected.Count == 0 || _busy) return;

        var server = await GetServerAsync(host);
        if (server == null && host.ServerJobId != null) server = (host.ServerPlaceId, host.ServerJobId);
        if (server == null)
        {
            MessageBox.Show(this, $"{host.Label} isn't in a server Reprole can see any more.", "Join server");
            return;
        }

        // Accounts already open somewhere else have to leave first (one account can't be in two servers).
        var moving = new List<Account>();
        foreach (var a in selected)
            if (_tracker.FindByAccount(a) != null && (await GetServerAsync(a))?.JobId != server.Value.JobId) moving.Add(a);
        var toLaunch = selected.Where(a => _tracker.FindByAccount(a) == null || moving.Contains(a)).ToList();
        if (toLaunch.Count == 0)
        {
            SetStatus($"The selected account(s) are already in {host.Label}'s server.");
            return;
        }

        ActivityLog.Add(ActivityType.Info, $"Sending {toLaunch.Count} account(s) into {host.Label}'s server ({server.Value.JobId}).");
        await CloseClientsAndWaitAsync(moving);
        await LaunchAsync(toLaunch, new JoinTarget { PlaceId = server.Value.PlaceId, JobId = server.Value.JobId });
    }

    // ----- Rejoin and server hop -----

    /// <summary>
    /// Which server an account is in: from its client's log when Reprole is tracking it, otherwise
    /// from Roblox's online status (seen with the account's own login). Null if it isn't in a game.
    /// </summary>
    private async Task<(long PlaceId, string JobId)?> GetServerAsync(Account account)
    {
        if (_tracker.FindByAccount(account) is { } client &&
            _logs.GetJobId(client.Pid) is { } job && _logs.GetPlaceId(client.Pid) is > 0 and var place)
            return (place, job);
        try
        {
            var p = (await RobloxApi.GetPresencesAsync(new[] { account.UserId }, account.Cookie)).GetValueOrDefault(account.UserId);
            if (p is { CanJoinServer: true }) return (p.PlaceId, p.GameId!);
        }
        catch (Exception) { }
        return null;
    }

    /// <summary>Closes these accounts' Roblox windows (without auto-relaunch) and waits for them to exit.</summary>
    private async Task CloseClientsAndWaitAsync(IEnumerable<Account> accounts)
    {
        var clients = accounts.Select(a => _tracker.FindByAccount(a)).OfType<TrackedClient>().ToList();
        if (clients.Count == 0) return;
        foreach (var c in clients) ClientTracker.Close(c);
        var pids = clients.Select(c => c.Pid).ToHashSet();
        for (var i = 0; i < 30 && RunningClientIds().Overlaps(pids); i++) await Task.Delay(500);
        await Task.Delay(1500); // let Roblox notice the old session has ended
    }

    private async void OnRejoinClick(object sender, RoutedEventArgs e)
    {
        var selected = SelectedAccounts();
        if (selected.Count == 0 || _busy) return;
        SetStatus("Finding which server each account is in…");

        var plan = new List<(Account Account, (long PlaceId, string JobId) Server)>();
        var notInGame = new List<string>();
        foreach (var a in selected)
        {
            if (await GetServerAsync(a) is { } server) plan.Add((a, server));
            else notInGame.Add(a.Label);
        }
        if (plan.Count == 0)
        {
            MessageBox.Show(this, "None of the selected accounts is in a game that Reprole can see.", "Rejoin");
            SetStatus("Ready");
            return;
        }
        if (notInGame.Count > 0) SetStatus($"Not in a game (skipped): {string.Join(", ", notInGame)}");

        await CloseClientsAndWaitAsync(plan.Select(p => p.Account));
        foreach (var group in plan.GroupBy(p => p.Server))
        {
            ActivityLog.Add(ActivityType.Info, $"Rejoining server {group.Key.JobId} in place {group.Key.PlaceId}.", group.First().Account);
            await LaunchAsync(group.Select(p => p.Account).ToList(),
                new JoinTarget { PlaceId = group.Key.PlaceId, JobId = group.Key.JobId });
        }
    }

    private async void OnServerHopClick(object sender, RoutedEventArgs e)
    {
        var selected = SelectedAccounts();
        if (selected.Count == 0 || _busy) return;
        SetStatus("Finding a different server…");

        var current = new List<(long PlaceId, string JobId)>();
        foreach (var a in selected)
            if (await GetServerAsync(a) is { } server) current.Add(server);
        if (current.Count == 0)
        {
            MessageBox.Show(this, "None of the selected accounts is in a game that Reprole can see, so there's nothing to hop from.\n\n" +
                                  "Use ☷ Servers to pick a server instead.", "Server hop");
            SetStatus("Ready");
            return;
        }

        // The game most of them are in; a server none of them is in, with room for all of them.
        var placeId = current.GroupBy(c => c.PlaceId).OrderByDescending(g => g.Count()).First().Key;
        var avoid = current.Select(c => c.JobId).ToHashSet();
        ServerInfo? next = null;
        try
        {
            string? cursor = null;
            var candidates = new List<ServerInfo>();
            for (var page = 0; page < 3 && candidates.Count < 10; page++)
            {
                var (servers, more) = await RobloxApi.GetServersAsync(placeId, selected[0].Cookie, cursor);
                candidates.AddRange(servers.Where(s => !avoid.Contains(s.JobId) && s.FreeSlots >= selected.Count));
                if (more == null) break;
                cursor = more;
            }
            // Pick one of the lowest-ping ones at random, so hopping again gives a different server.
            next = candidates.OrderBy(s => s.Ping ?? double.MaxValue).Take(8)
                .OrderBy(_ => Random.Shared.Next()).FirstOrDefault();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Server hop", MessageBoxButton.OK, MessageBoxImage.Warning);
            SetStatus("Ready");
            return;
        }

        if (next == null)
        {
            MessageBox.Show(this, $"Couldn't find another public server with room for {selected.Count} account(s).", "Server hop");
            SetStatus("Ready");
            return;
        }

        ActivityLog.Add(ActivityType.Info, $"Server hop: moving {selected.Count} account(s) to server {next.ShortId} ({next.PlayersText} players, {next.PingText}).");
        await CloseClientsAndWaitAsync(selected);
        await LaunchAsync(selected, new JoinTarget { PlaceId = placeId, JobId = next.JobId });
    }

    // ----- Clean-up -----

    private async void OnCleanUpClick(object sender, RoutedEventArgs e)
    {
        if (_busy || _accounts.Count == 0) return;
        var check = MessageBox.Show(this,
            "Check every account's login and ban status first? This finds accounts whose login has expired or that are banned.\n\n" +
            "Yes: check now (takes a moment)\nNo: use what Reprole already knows",
            "Clean up accounts", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (check == MessageBoxResult.Cancel) return;
        if (check == MessageBoxResult.Yes)
        {
            SetBusy(true);
            try { await RefreshDetailsAsync(_accounts.ToList(), checkLogins: true); }
            finally { SetBusy(false); }
        }

        var candidates = _accounts.Where(a => a.Status == "Login expired" || a.IsBanned).ToList();
        if (candidates.Count == 0)
        {
            MessageBox.Show(this, "Every account is logged in and none is banned. Nothing to clean up.", "Clean up accounts",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var picker = new AccountPickerWindow(candidates, candidates.Select(a => a.UserId).ToList(), "",
            header: $"{candidates.Count} account(s) have an expired login or are banned. Tick the ones to remove from Reprole " +
                    "(this doesn't delete the Roblox accounts):",
            okText: "Remove", describe: a => a.IsBanned ? "banned" : "login expired") { Owner = this, Title = "Clean up accounts" };
        if (picker.ShowDialog() != true) return;

        foreach (var a in picker.Picked)
            MoveToRecentlyRemoved(new List<Account> { a }, $"Account removed in clean-up ({(a.IsBanned ? "banned" : "login expired")}).");
        SetStatus($"Removed {picker.Picked.Count} account(s). They're in ♻ Recently removed for {Storage.KeepRemovedFor.Days} days.");
    }

    private void OnLowGraphicsClick(object sender, RoutedEventArgs e)
    {
        var selected = SelectedAccounts();
        if (selected.Count == 0) return;
        var on = !selected.All(a => a.LowGraphics);
        foreach (var a in selected) a.LowGraphics = on;
        Save();
        SetStatus(on
            ? $"{selected.Count} account(s) will launch with low graphics. Already-open clients change next time they launch."
            : $"{selected.Count} account(s) will launch with your normal graphics.");
    }

    // ----- Helpers -----

    private List<Account> SelectedAccounts() =>
        AccountList.SelectedItems.Cast<Account>().OrderBy(a => _accounts.IndexOf(a)).ToList();

    private void OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => UpdateUi();

    private void Save()
    {
        if (!_accountsLoaded) return; // don't overwrite accounts that couldn't be opened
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
        if (busy) _stopLaunch = false;
        else ShowStopButton(false);
        Cursor = busy ? Cursors.AppStarting : null;
        UpdateUi();
    }

    private void UpdateUi()
    {
        var count = AccountList.SelectedItems.Count;
        EmptyHint.Visibility = _accounts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateHiddenToggle();
        LaunchButton.IsEnabled = !_busy && count > 0;
        LaunchButton.Content = count > 1 ? $"▶  Launch {count} accounts" : "▶  Launch selected";
        JoinButton.IsEnabled = !_busy && _accounts.Count > 0;
        JoinButton.Content = count > 1 ? $"▶  Join with {count} accounts"
                           : count == 1 ? "▶  Join with selected"
                           : "▶  Join…";
        EditButton.IsEnabled = !_busy && count > 0;
        EditButton.Content = count > 1 ? $"✎  Edit {count} accounts" : "✎  Edit details";
        VerifyButton.IsEnabled = !_busy && count > 0;
        RemoveButton.IsEnabled = !_busy && count > 0;

        var shown = _view.Cast<object>().Count();
        CountText.Text = shown == _accounts.Count
            ? $"{_accounts.Count} account(s)"
            : $"{shown} of {_accounts.Count}";
    }

    private void SetStatus(string text) => StatusText.Text = text;
}
