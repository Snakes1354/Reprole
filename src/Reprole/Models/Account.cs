using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Windows.Media;

namespace Reprole.Models;

/// <summary>A saved Roblox account.</summary>
public sealed class Account : INotifyPropertyChanged
{
    private string _alias = "";
    private string _username = "";
    private string _displayName = "";
    private DateTime? _lastLaunched;
    private string _status = "";
    private string? _avatarUrl;
    private long? _robux;
    private string _note = "";
    private string _color = "";
    private DateTime? _sessionStart;
    private string _banStatus = "";
    private int _presenceType = -1;
    private string _presenceText = "";

    public long UserId { get; set; }

    public string Username
    {
        get => _username;
        set { _username = value; OnChanged(); OnChanged(nameof(Label)); }
    }

    public string DisplayName
    {
        get => _displayName;
        set { _displayName = value; OnChanged(); OnChanged(nameof(Label)); }
    }

    /// <summary>Optional nickname set by the user.</summary>
    public string Alias
    {
        get => _alias;
        set { _alias = value ?? ""; OnChanged(); OnChanged(nameof(Label)); }
    }

    /// <summary>Free-text note set by the user.</summary>
    public string Note
    {
        get => _note;
        set { _note = value ?? ""; OnChanged(); OnChanged(nameof(HasNote)); }
    }

    [JsonIgnore]
    public bool HasNote => !string.IsNullOrWhiteSpace(Note);

    private List<string> _groups = new();
    private bool _lowGraphics;

    /// <summary>Account groups this account is in (like "Farm alts").</summary>
    public List<string> Groups
    {
        get => _groups;
        set { _groups = value ?? new(); OnChanged(); OnChanged(nameof(GroupsText)); OnChanged(nameof(HasGroups)); }
    }

    [JsonIgnore]
    public string GroupsText => string.Join(", ", _groups);

    [JsonIgnore]
    public bool HasGroups => _groups.Count > 0;

    /// <summary>Launch this account with Roblox's lowest graphics settings.</summary>
    public bool LowGraphics
    {
        get => _lowGraphics;
        set { _lowGraphics = value; OnChanged(); OnChanged(nameof(HasFpsCap)); }
    }

    private bool _pinOnTop;
    private int _fpsCap;
    private bool _followMain;
    private bool _isMain;

    private int _launchOrder;

    /// <summary>
    /// Position in multi-account launches (1 opens first). 0 = no number: these open after the
    /// numbered ones, in list order.
    /// </summary>
    public int LaunchOrder
    {
        get => _launchOrder;
        set { _launchOrder = Math.Max(0, value); OnChanged(); OnChanged(nameof(HasLaunchOrder)); OnChanged(nameof(LaunchOrderText)); }
    }

    [JsonIgnore] public bool HasLaunchOrder => _launchOrder > 0;
    [JsonIgnore] public string LaunchOrderText => $"#{_launchOrder}";

    /// <summary>Keep this account's Roblox window above other windows.</summary>
    public bool PinOnTop
    {
        get => _pinOnTop;
        set { _pinOnTop = value; OnChanged(); }
    }

    /// <summary>Frame rate cap to launch with (0 = don't change). Low-graphics alts use the alt cap instead.</summary>
    public int FpsCap
    {
        get => _fpsCap;
        set { _fpsCap = value; OnChanged(); OnChanged(nameof(HasFpsCap)); OnChanged(nameof(FpsCapText)); }
    }

    [JsonIgnore] public bool HasFpsCap => _fpsCap > 0 && !_lowGraphics;
    [JsonIgnore] public string FpsCapText => $"{_fpsCap} FPS";

    /// <summary>Automatically join whatever server the main account joins.</summary>
    public bool FollowMain
    {
        get => _followMain;
        set { _followMain = value; OnChanged(); }
    }

    /// <summary>This is the main account (saved in settings, set by the main window).</summary>
    [JsonIgnore]
    public bool IsMain
    {
        get => _isMain;
        set { _isMain = value; OnChanged(); }
    }

    // ----- Which server it's in (shown in the Server column) -----

    private string _serverText = "";
    private string _serverTooltip = "";
    private string _serverColor = "Transparent";

    [JsonIgnore] public string? ServerJobId { get; set; }
    [JsonIgnore] public long ServerPlaceId { get; set; }

    [JsonIgnore]
    public string ServerText
    {
        get => _serverText;
        set { _serverText = value; OnChanged(); }
    }

    [JsonIgnore]
    public string ServerTooltip
    {
        get => _serverTooltip;
        set { _serverTooltip = value; OnChanged(); }
    }

    /// <summary>Accounts in the same server share a colour.</summary>
    [JsonIgnore]
    public string ServerColor
    {
        get => _serverColor;
        set { _serverColor = value; OnChanged(); }
    }

    public void SetGroups(IEnumerable<string> groups) =>
        Groups = groups.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(g => g, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Colour tag as a hex colour ("#E5484D"), or empty for none.</summary>
    public string Color
    {
        get => _color;
        set { _color = value ?? ""; OnChanged(); OnChanged(nameof(HasColor)); }
    }

    [JsonIgnore]
    public bool HasColor => !string.IsNullOrWhiteSpace(Color);

    // ----- Playtime (time with a client open) -----

    public double PlaytimeTotalSeconds { get; set; }

    private int _dailyLimitMinutes;

    /// <summary>Most minutes this account may play per day; 0 = no limit.</summary>
    public int DailyLimitMinutes
    {
        get => _dailyLimitMinutes;
        set { _dailyLimitMinutes = Math.Max(0, value); RefreshPlaytime(); }
    }

    [JsonIgnore]
    public double TodaySeconds => PlaytimeDay == DateTime.Today ? PlaytimeTodaySeconds : 0;

    /// <summary>True when the account has a daily limit and has used it up today.</summary>
    [JsonIgnore]
    public bool LimitReached => DailyLimitMinutes > 0 && TodaySeconds >= DailyLimitMinutes * 60;

    /// <summary>Time left today under the daily limit, or null when there is no limit.</summary>
    [JsonIgnore]
    public TimeSpan? TimeLeftToday => DailyLimitMinutes > 0
        ? TimeSpan.FromSeconds(Math.Max(0, DailyLimitMinutes * 60 - TodaySeconds))
        : null;
    public double PlaytimeTodaySeconds { get; set; }
    public DateTime PlaytimeDay { get; set; } = DateTime.Today;

    /// <summary>When the current client was opened (not saved).</summary>
    [JsonIgnore]
    public DateTime? SessionStart
    {
        get => _sessionStart;
        set { _sessionStart = value; RefreshPlaytime(); }
    }

    /// <summary>Adds time with a client open to today's and the overall total.</summary>
    public void AddPlaytime(TimeSpan time)
    {
        if (PlaytimeDay != DateTime.Today)
        {
            PlaytimeDay = DateTime.Today;
            PlaytimeTodaySeconds = 0;
        }
        PlaytimeTodaySeconds += time.TotalSeconds;
        PlaytimeTotalSeconds += time.TotalSeconds;
        RefreshPlaytime();
    }

    [JsonIgnore]
    public string PlaytimeText
    {
        get
        {
            var todayText = $"today {FormatDuration(TimeSpan.FromSeconds(TodaySeconds))}";
            if (DailyLimitMinutes > 0) todayText += $" / {FormatDuration(TimeSpan.FromMinutes(DailyLimitMinutes))}";
            return SessionStart is { } start
                ? $"▶ {FormatDuration(DateTime.Now - start)} · {todayText}"
                : todayText;
        }
    }

    [JsonIgnore]
    public string PlaytimeTooltip =>
        $"Current session: {(SessionStart is { } s ? FormatDuration(DateTime.Now - s) : "not running")}\n" +
        $"Today: {FormatDuration(TimeSpan.FromSeconds(PlaytimeDay == DateTime.Today ? PlaytimeTodaySeconds : 0))}\n" +
        $"Total: {FormatDuration(TimeSpan.FromSeconds(PlaytimeTotalSeconds))}" +
        (TimeLeftToday is { } left ? $"\nDaily limit: {FormatDuration(TimeSpan.FromMinutes(DailyLimitMinutes))} ({FormatDuration(left)} left)" : "");

    public void RefreshPlaytime()
    {
        OnChanged(nameof(PlaytimeText));
        OnChanged(nameof(PlaytimeTooltip));
    }

    private static string FormatDuration(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:00}m" : $"{t.Minutes}m";

    /// <summary>The .ROBLOSECURITY cookie. Stored encrypted on disk.</summary>
    public string Cookie { get; set; } = "";

    public DateTime AddedAt { get; set; } = DateTime.Now;

    public DateTime? LastLaunched
    {
        get => _lastLaunched;
        set { _lastLaunched = value; OnChanged(); OnChanged(nameof(LastLaunchedText)); }
    }

    [JsonIgnore]
    public string Label => !string.IsNullOrWhiteSpace(Alias) ? Alias
                         : !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName
                         : Username;

    [JsonIgnore]
    public string SearchText => $"{Alias} {DisplayName} {Username} {UserId} {Note} {GroupsText}";

    [JsonIgnore]
    public string LastLaunchedText => LastLaunched?.ToString("g") ?? "Never";

    /// <summary>Transient status shown in the list (not saved).</summary>
    [JsonIgnore]
    public string Status
    {
        get => _status;
        set { _status = value; OnChanged(); }
    }

    /// <summary>Headshot image URL (loaded at startup, not saved).</summary>
    [JsonIgnore]
    public string? AvatarUrl
    {
        get => _avatarUrl;
        set { _avatarUrl = value; OnChanged(); }
    }

    private ImageSource? _avatarImage;

    /// <summary>Headshot picture, from the local cache or freshly downloaded (not saved).</summary>
    [JsonIgnore]
    public ImageSource? AvatarImage
    {
        get => _avatarImage;
        set { _avatarImage = value; OnChanged(); OnChanged(nameof(HasAvatar)); OnChanged(nameof(HasNoAvatar)); }
    }

    [JsonIgnore] public bool HasAvatar => _avatarImage != null;
    [JsonIgnore] public bool HasNoAvatar => _avatarImage == null;

    /// <summary>First letter of the name, shown when there's no picture.</summary>
    [JsonIgnore]
    public string Initial
    {
        get
        {
            var label = Label.TrimStart();
            return label.Length == 0 ? "?" : char.ToUpperInvariant(label[0]).ToString();
        }
    }

    /// <summary>When the account was removed (it stays in "Recently removed" for a while). Null for normal accounts.</summary>
    public DateTime? RemovedAt { get; set; }

    /// <summary>Robux balance (loaded when the login is checked, not saved).</summary>
    [JsonIgnore]
    public long? Robux
    {
        get => _robux;
        set { _robux = value; OnChanged(); OnChanged(nameof(RobuxText)); }
    }

    [JsonIgnore]
    public string RobuxText => Robux?.ToString("N0") ?? "—";

    /// <summary>Why the account can't play: "Terminated" or a ban like "Ban 1 Day (until ...)". Empty if fine (not saved).</summary>
    [JsonIgnore]
    public string BanStatus
    {
        get => _banStatus;
        set { _banStatus = value ?? ""; OnChanged(); OnChanged(nameof(IsBanned)); }
    }

    [JsonIgnore]
    public bool IsBanned => !string.IsNullOrEmpty(BanStatus);

    /// <summary>-1 unknown, 0 offline, 1 online, 2 in game, 3 in Studio, 4 invisible (not saved).</summary>
    [JsonIgnore]
    public int PresenceType
    {
        get => _presenceType;
        set { _presenceType = value; OnChanged(); }
    }

    [JsonIgnore]
    public string PresenceText
    {
        get => _presenceText;
        set { _presenceText = value; OnChanged(); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnChanged([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        if (name == nameof(Label)) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Initial)));
    }
}
