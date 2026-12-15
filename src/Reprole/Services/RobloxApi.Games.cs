using System.Text.Json;
using Reprole.Models;

namespace Reprole.Services;

/// <summary>Finding games: search by name, details, player counts and icons.</summary>
public static partial class RobloxApi
{
    /// <summary>Searches Roblox for games by name (the same search as the website).</summary>
    public static async Task<List<GameInfo>> SearchGamesAsync(string query, string? cookie)
    {
        var url = "https://apis.roblox.com/search-api/omni-search" +
                  $"?searchQuery={Uri.EscapeDataString(query)}&pageToken=&sessionId={Guid.NewGuid()}&pageType=all";
        using var req = NewRequest(HttpMethod.Get, url, cookie);
        using var res = await Http.SendAsync(req);
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());

        var games = new List<GameInfo>();
        if (!doc.RootElement.TryGetProperty("searchResults", out var groups)) return games;
        foreach (var group in groups.EnumerateArray())
        {
            if (!group.TryGetProperty("contents", out var contents) || contents.ValueKind != JsonValueKind.Array) continue;
            foreach (var g in contents.EnumerateArray())
            {
                if (!g.TryGetProperty("rootPlaceId", out var place) || place.ValueKind != JsonValueKind.Number) continue;
                if (!g.TryGetProperty("universeId", out var universe) || universe.ValueKind != JsonValueKind.Number) continue;
                games.Add(new GameInfo
                {
                    PlaceId = place.GetInt64(),
                    UniverseId = universe.GetInt64(),
                    Name = g.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                    Playing = g.TryGetProperty("playerCount", out var pc) && pc.ValueKind == JsonValueKind.Number
                        ? pc.GetInt64() : null
                });
            }
        }
        return games.DistinctBy(g => g.UniverseId).Take(40).ToList();
    }

    /// <summary>The universe (game) a place belongs to, or 0.</summary>
    public static async Task<long> GetUniverseIdAsync(long placeId)
    {
        try
        {
            using var req = NewRequest(HttpMethod.Get, $"https://apis.roblox.com/universes/v1/places/{placeId}/universe", null);
            using var res = await Http.SendAsync(req);
            if (!res.IsSuccessStatusCode) return 0;
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            return doc.RootElement.TryGetProperty("universeId", out var u) && u.ValueKind == JsonValueKind.Number
                ? u.GetInt64() : 0;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            return 0;
        }
    }

    /// <summary>Looks up a game from a place ID: name, icon and player count. Null if not found.</summary>
    public static async Task<GameInfo?> GetGameAsync(long placeId)
    {
        var universeId = await GetUniverseIdAsync(placeId);
        if (universeId == 0) return null;
        var game = new GameInfo { PlaceId = placeId, UniverseId = universeId, Name = $"Place {placeId}" };
        await FillGameDetailsAsync(new[] { game });
        return game;
    }

    /// <summary>Fills in names, player counts and icons for games that have a universe ID.</summary>
    public static async Task FillGameDetailsAsync(IEnumerable<GameInfo> games)
    {
        var byUniverse = games.Where(g => g.UniverseId > 0).GroupBy(g => g.UniverseId)
            .ToDictionary(g => g.Key, g => g.ToList());
        foreach (var batch in byUniverse.Keys.Chunk(50))
        {
            var ids = string.Join(',', batch);
            try
            {
                using (var req = NewRequest(HttpMethod.Get, $"https://games.roblox.com/v1/games?universeIds={ids}", null))
                using (var res = await Http.SendAsync(req))
                {
                    if (res.IsSuccessStatusCode)
                    {
                        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                        foreach (var d in doc.RootElement.GetProperty("data").EnumerateArray())
                        {
                            if (!byUniverse.TryGetValue(d.GetProperty("id").GetInt64(), out var list)) continue;
                            foreach (var g in list)
                            {
                                if (d.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } name) g.Name = name;
                                if (d.TryGetProperty("playing", out var p) && p.ValueKind == JsonValueKind.Number) g.Playing = p.GetInt64();
                            }
                        }
                    }
                }

                var iconUrl = $"https://thumbnails.roblox.com/v1/games/icons?universeIds={ids}&size=150x150&format=Png&isCircular=false";
                using (var req = NewRequest(HttpMethod.Get, iconUrl, null))
                using (var res = await Http.SendAsync(req))
                {
                    if (res.IsSuccessStatusCode)
                    {
                        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                        foreach (var d in doc.RootElement.GetProperty("data").EnumerateArray())
                        {
                            if (!byUniverse.TryGetValue(d.GetProperty("targetId").GetInt64(), out var list)) continue;
                            if (d.TryGetProperty("imageUrl", out var img) && img.ValueKind == JsonValueKind.String)
                                foreach (var g in list) g.IconUrl = img.GetString();
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or KeyNotFoundException)
            {
                // details are optional
            }
        }
    }

    /// <summary>
    /// The games a user has favourited on Roblox, newest first (at most <paramref name="max"/>).
    /// Uses the account's own login, so it works even if its inventory is private.
    /// </summary>
    public static async Task<List<GameInfo>> GetFavoriteGamesAsync(long userId, string? cookie, int max = 200)
    {
        var games = new List<GameInfo>();
        string? cursor = null;
        do
        {
            var url = $"https://games.roblox.com/v2/users/{userId}/favorite/games?limit=50&sortOrder=Desc" +
                      (cursor != null ? $"&cursor={Uri.EscapeDataString(cursor)}" : "");
            using var req = NewRequest(HttpMethod.Get, url, cookie);
            using var res = await Http.SendAsync(req);
            res.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());

            if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            {
                foreach (var g in data.EnumerateArray())
                {
                    if (!g.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number) continue;
                    if (!g.TryGetProperty("rootPlace", out var root) || root.ValueKind != JsonValueKind.Object ||
                        !root.TryGetProperty("id", out var place) || place.ValueKind != JsonValueKind.Number) continue;
                    games.Add(new GameInfo
                    {
                        UniverseId = id.GetInt64(),
                        PlaceId = place.GetInt64(),
                        Name = g.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
                            ? n.GetString() ?? "" : $"Place {place.GetInt64()}"
                    });
                }
            }

            cursor = doc.RootElement.TryGetProperty("nextPageCursor", out var next) && next.ValueKind == JsonValueKind.String
                ? next.GetString() : null;
        } while (!string.IsNullOrEmpty(cursor) && games.Count < max);

        return games.DistinctBy(g => g.UniverseId).Take(max).ToList();
    }
}
