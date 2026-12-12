using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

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

    /// <summary>Robux balance (loaded when the login is checked, not saved).</summary>
    [JsonIgnore]
    public long? Robux
    {
        get => _robux;
        set { _robux = value; OnChanged(); OnChanged(nameof(RobuxText)); }
    }

    [JsonIgnore]
    public string RobuxText => Robux?.ToString("N0") ?? "—";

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

    /// <summary>Place the account is playing, when it's in a game (not saved).</summary>
    [JsonIgnore]
    public long? CurrentPlaceId { get; set; }

    /// <summary>Server (JobId) the account is in, when Roblox shares it (not saved).</summary>
    [JsonIgnore]
    public string? CurrentGameId { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
