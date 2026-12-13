using System.Net;
using System.Text.Json;

namespace Reprole.Services;

/// <summary>A public server of a game.</summary>
public sealed class ServerInfo
{
    public required string JobId { get; init; }
    public int Playing { get; init; }
    public int MaxPlayers { get; init; }
    public double? Ping { get; init; }
    public double? Fps { get; init; }

    public int FreeSlots => Math.Max(0, MaxPlayers - Playing);
    public bool IsFull => FreeSlots == 0;
    public string PlayersText => $"{Playing} / {MaxPlayers}";
    public double FillPercent => MaxPlayers > 0 ? 100.0 * Playing / MaxPlayers : 0;
    public string PingText => Ping is { } p ? $"{p:0} ms" : "—";
    public string FpsText => Fps is { } f ? $"{f:0}" : "—";
    public string ShortId => JobId.Length > 8 ? JobId[..8] + "…" : JobId;
}

/// <summary>What a user is doing right now.</summary>
public sealed record UserPresence(long UserId, int Type, string? Location, long PlaceId, long RootPlaceId, string? GameId, long UniverseId)
{
    public bool InGame => Type == 2;
    public bool CanJoinServer => InGame && PlaceId > 0 && !string.IsNullOrEmpty(GameId);
}

public sealed record RobloxUserName(long Id, string Name, string DisplayName);

public static partial class RobloxApi
{
    /// <summary>One page of a game's public servers (most players first).</summary>
    public static async Task<(List<ServerInfo> Servers, string? NextCursor)> GetServersAsync(
        long placeId, string? cookie, string? cursor = null)
    {
        var url = $"https://games.roblox.com/v1/games/{placeId}/servers/Public?sortOrder=Desc&excludeFullGames=false&limit=100";
        if (!string.IsNullOrEmpty(cursor)) url += "&cursor=" + Uri.EscapeDataString(cursor);

        for (var attempt = 0; ; attempt++)
        {
            using var req = NewRequest(HttpMethod.Get, url, cookie);
            using var res = await Http.SendAsync(req);
            if (res.StatusCode == HttpStatusCode.TooManyRequests)
            {
                if (attempt < 2) { await Task.Delay(TimeSpan.FromSeconds(3 * (attempt + 1))); continue; }
                throw new InvalidOperationException("Roblox is limiting how fast servers can be listed. Wait a few seconds and try again.");
            }
            if (!res.IsSuccessStatusCode)
                throw new InvalidOperationException($"Roblox couldn't list the servers ({(int)res.StatusCode}).");

            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            var list = new List<ServerInfo>();
            foreach (var s in doc.RootElement.GetProperty("data").EnumerateArray())
            {
                if (s.TryGetProperty("id", out var id) && id.GetString() is { } jobId)
                {
                    list.Add(new ServerInfo
                    {
                        JobId = jobId,
                        Playing = s.TryGetProperty("playing", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : 0,
                        MaxPlayers = s.TryGetProperty("maxPlayers", out var m) && m.ValueKind == JsonValueKind.Number ? m.GetInt32() : 0,
                        Ping = s.TryGetProperty("ping", out var pi) && pi.ValueKind == JsonValueKind.Number ? pi.GetDouble() : null,
                        Fps = s.TryGetProperty("fps", out var f) && f.ValueKind == JsonValueKind.Number ? f.GetDouble() : null,
                    });
                }
            }
            var next = doc.RootElement.TryGetProperty("nextPageCursor", out var c) && c.ValueKind == JsonValueKind.String
                ? c.GetString() : null;
            return (list, next);
        }
    }

    /// <summary>
    /// Picks a public server with room for <paramref name="count"/> players: the lowest ping among
    /// those, then the busiest. Null if none of the first few pages has enough room.
    /// </summary>
    public static async Task<ServerInfo?> FindServerWithRoomAsync(long placeId, int count, string? cookie)
    {
        string? cursor = null;
        for (var page = 0; page < 3; page++)
        {
            var (servers, next) = await GetServersAsync(placeId, cookie, cursor);
            var best = servers.Where(s => s.FreeSlots >= count)
                .OrderBy(s => s.Ping ?? double.MaxValue).ThenByDescending(s => s.Playing).FirstOrDefault();
            if (best != null) return best;
            if (next == null) break;
            cursor = next;
        }
        return null;
    }

    /// <summary>Finds a user by username. Null if there's no such user.</summary>
    public static async Task<RobloxUserName?> FindUserAsync(string username, string cookie)
    {
        username = username.Trim().TrimStart('@');
        using var res = await PostWithCsrfAsync("https://users.roblox.com/v1/usernames/users", cookie,
            new { usernames = new[] { username }, excludeBannedUsers = false });
        if (!res.IsSuccessStatusCode)
            throw new InvalidOperationException($"Roblox couldn't look up that username ({(int)res.StatusCode}).");
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        foreach (var u in doc.RootElement.GetProperty("data").EnumerateArray())
            return new RobloxUserName(u.GetProperty("id").GetInt64(), u.GetProperty("name").GetString() ?? username,
                u.TryGetProperty("displayName", out var d) ? d.GetString() ?? "" : "");
        return null;
    }

    /// <summary>Usernames and display names for user IDs.</summary>
    public static async Task<Dictionary<long, RobloxUserName>> GetUserNamesAsync(IEnumerable<long> userIds, string cookie)
    {
        var result = new Dictionary<long, RobloxUserName>();
        foreach (var batch in userIds.Distinct().Chunk(100))
        {
            using var res = await PostWithCsrfAsync("https://users.roblox.com/v1/users", cookie,
                new { userIds = batch, excludeBannedUsers = false });
            if (!res.IsSuccessStatusCode) continue;
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            foreach (var u in doc.RootElement.GetProperty("data").EnumerateArray())
            {
                var id = u.GetProperty("id").GetInt64();
                result[id] = new RobloxUserName(id, u.GetProperty("name").GetString() ?? "",
                    u.TryGetProperty("displayName", out var d) ? d.GetString() ?? "" : "");
            }
        }
        return result;
    }

    /// <summary>
    /// What these users are doing, as seen by the account the cookie belongs to. The server ID
    /// (GameId) is only included when that account is allowed to join them.
    /// </summary>
    public static async Task<Dictionary<long, UserPresence>> GetPresencesAsync(IEnumerable<long> userIds, string cookie)
    {
        var result = new Dictionary<long, UserPresence>();
        foreach (var batch in userIds.Distinct().Chunk(50))
        {
            using var res = await PostWithCsrfAsync("https://presence.roblox.com/v1/presence/users", cookie,
                new { userIds = batch });
            if (!res.IsSuccessStatusCode) continue;
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            foreach (var p in doc.RootElement.GetProperty("userPresences").EnumerateArray())
            {
                static long L(JsonElement e, string name) =>
                    e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
                static string? S(JsonElement e, string name) =>
                    e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())
                        ? v.GetString() : null;

                var id = L(p, "userId");
                result[id] = new UserPresence(id, (int)L(p, "userPresenceType"), S(p, "lastLocation"),
                    L(p, "placeId"), L(p, "rootPlaceId"), S(p, "gameId"), L(p, "universeId"));
            }
        }
        return result;
    }

    /// <summary>IDs of the account's friends who are online right now (all friends if that list isn't available).</summary>
    public static async Task<List<long>> GetOnlineFriendIdsAsync(long userId, string cookie)
    {
        var ids = new List<long>();
        using (var req = NewRequest(HttpMethod.Get, $"https://friends.roblox.com/v1/users/{userId}/friends/online", cookie))
        using (var res = await Http.SendAsync(req))
        {
            if (res.StatusCode == HttpStatusCode.Unauthorized) throw new InvalidCookieException();
            if (res.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                if (doc.RootElement.TryGetProperty("data", out var data))
                    foreach (var f in data.EnumerateArray())
                        if (f.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number) ids.Add(id.GetInt64());
                return ids;
            }
        }

        // Fall back to the full friends list; presence then shows who's online.
        using (var req = NewRequest(HttpMethod.Get, $"https://friends.roblox.com/v1/users/{userId}/friends", cookie))
        using (var res = await Http.SendAsync(req))
        {
            if (!res.IsSuccessStatusCode)
                throw new InvalidOperationException($"Roblox couldn't load the friends list ({(int)res.StatusCode}).");
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            foreach (var f in doc.RootElement.GetProperty("data").EnumerateArray())
                if (f.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number) ids.Add(id.GetInt64());
        }
        return ids;
    }
}

public static partial class RobloxApi
{
    /// <summary>
    /// Signs the account out of every other device and browser, and returns the new login cookie
    /// Roblox issues for Reprole. Any copy of the old cookie (for example a stolen one) stops working.
    /// </summary>
    public static async Task<string> SignOutOtherSessionsAsync(string cookie)
    {
        using var res = await PostWithCsrfAsync(
            "https://auth.roblox.com/v1/logoutfromallsessionsandreauthenticate", cookie, new { });
        if (!res.IsSuccessStatusCode)
            throw new InvalidOperationException($"Roblox didn't sign out the other sessions ({(int)res.StatusCode}).");

        if (res.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            foreach (var header in setCookies)
            {
                const string prefix = ".ROBLOSECURITY=";
                if (!header.StartsWith(prefix, StringComparison.Ordinal)) continue;
                var value = header[prefix.Length..];
                var end = value.IndexOf(';');
                if (end >= 0) value = value[..end];
                if (value.Length > 100) return value;
            }
        }
        throw new InvalidOperationException("Roblox signed out the other sessions but didn't send a new login.");
    }
}

public enum FriendResult { Done, AlreadyFriends, Captcha, LimitReached, Failed }

public static partial class RobloxApi
{
    /// <summary>
    /// Friendship status of the cookie's account with each of these users:
    /// "Friends", "NotFriends", "RequestSent" or "RequestReceived".
    /// </summary>
    public static async Task<Dictionary<long, string>> GetFriendStatusesAsync(long userId, IEnumerable<long> others, string cookie)
    {
        var result = new Dictionary<long, string>();
        foreach (var batch in others.Distinct().Chunk(50))
        {
            using var req = NewRequest(HttpMethod.Get,
                $"https://friends.roblox.com/v1/users/{userId}/friends/statuses?userIds={string.Join(',', batch)}", cookie);
            using var res = await Http.SendAsync(req);
            if (res.StatusCode == HttpStatusCode.Unauthorized) throw new InvalidCookieException();
            if (!res.IsSuccessStatusCode) continue;
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            foreach (var s in doc.RootElement.GetProperty("data").EnumerateArray())
                result[s.GetProperty("id").GetInt64()] = s.TryGetProperty("status", out var st) ? st.GetString() ?? "" : "";
        }
        return result;
    }

    /// <summary>Sends a friend request from the cookie's account to a user.</summary>
    public static Task<FriendResult> SendFriendRequestAsync(long toUserId, string cookie) =>
        FriendActionAsync($"https://friends.roblox.com/v1/users/{toUserId}/request-friendship", cookie,
            new { friendshipOriginSourceType = "UserProfile" });

    /// <summary>Accepts a friend request the cookie's account received from a user.</summary>
    public static Task<FriendResult> AcceptFriendRequestAsync(long fromUserId, string cookie) =>
        FriendActionAsync($"https://friends.roblox.com/v1/users/{fromUserId}/accept-friend-request", cookie, new { });

    private static async Task<FriendResult> FriendActionAsync(string url, string cookie, object body)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var res = await PostWithCsrfAsync(url, cookie, body);
            if (res.IsSuccessStatusCode) return FriendResult.Done;

            var text = await res.Content.ReadAsStringAsync();
            if (res.StatusCode == HttpStatusCode.TooManyRequests && attempt < 2)
            {
                await Task.Delay(TimeSpan.FromSeconds(10 * (attempt + 1)));
                continue;
            }
            // Roblox asks for a captcha (a "challenge") it won't let an app solve.
            if (res.Headers.Contains("rblx-challenge-id") || text.Contains("challenge", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("captcha", StringComparison.OrdinalIgnoreCase))
                return FriendResult.Captcha;
            if (text.Contains("already", StringComparison.OrdinalIgnoreCase)) return FriendResult.AlreadyFriends;
            if (text.Contains("limit", StringComparison.OrdinalIgnoreCase)) return FriendResult.LimitReached;
            return FriendResult.Failed;
        }
    }
}
