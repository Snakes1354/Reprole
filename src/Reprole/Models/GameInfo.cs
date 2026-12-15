using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace Reprole.Models;

/// <summary>A Roblox game shown in search results, favourites or recent games.</summary>
public sealed class GameInfo : INotifyPropertyChanged
{
    private string _name = "";
    private string? _iconUrl;
    private long? _playing;
    private bool _isFavorite;
    private int _joinCount;

    public long PlaceId { get; set; }
    public long UniverseId { get; set; }

    /// <summary>
    /// What to join with, if not just the place: a private server or share link.
    /// Empty means "any server of PlaceId".
    /// </summary>
    public string Input { get; set; } = "";

    /// <summary>How many times this favourite was joined (for "Sort by most joined").</summary>
    public int JoinCount
    {
        get => _joinCount;
        set { _joinCount = value; OnChanged(); OnChanged(nameof(FavoriteButtonTip)); }
    }

    /// <summary>Tooltip on the favourites bar.</summary>
    [JsonIgnore]
    public string FavoriteButtonTip =>
        $"Join {Name}" + (JoinCount > 0 ? $" (joined {JoinCount} time{(JoinCount == 1 ? "" : "s")})" : "") +
        "\nDrag to reorder. Right-click for more.";

    public string Name
    {
        get => _name;
        set { _name = value; OnChanged(); OnChanged(nameof(FavoriteButtonTip)); }
    }

    public string? IconUrl
    {
        get => _iconUrl;
        set { _iconUrl = value; OnChanged(); }
    }

    [JsonIgnore]
    public long? Playing
    {
        get => _playing;
        set { _playing = value; OnChanged(); OnChanged(nameof(PlayingText)); }
    }

    [JsonIgnore]
    public string PlayingText => Playing is { } p ? $"{p:N0} playing" : "";

    [JsonIgnore]
    public bool IsFavorite
    {
        get => _isFavorite;
        set { _isFavorite = value; OnChanged(); OnChanged(nameof(FavoriteGlyph)); OnChanged(nameof(FavoriteTip)); }
    }

    [JsonIgnore] public string FavoriteGlyph => IsFavorite ? "★" : "☆";
    [JsonIgnore] public string FavoriteTip => IsFavorite ? "Remove from favourites" : "Add to favourites";

    /// <summary>Extra line in lists: the private server link, if any.</summary>
    [JsonIgnore]
    public string Subtitle => !string.IsNullOrEmpty(Input) && Input != PlaceId.ToString() ? "Private server / link" : "";

    /// <summary>The text to put in the Game box to join this game.</summary>
    [JsonIgnore]
    public string JoinInput => string.IsNullOrEmpty(Input) ? PlaceId.ToString() : Input;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
