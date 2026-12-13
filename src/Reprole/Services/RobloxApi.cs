using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Reprole.Services;

public sealed record RobloxUser(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("displayName")] string DisplayName);

public sealed class InvalidCookieException : Exception
{
    public InvalidCookieException() : base("The login cookie is invalid or has expired. Add the account again.") { }
}

/// <summary>The Roblox web endpoints Reprole uses.</summary>
public static partial class RobloxApi
{
    private static readonly HttpClient Http = new(new HttpClientHandler { UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(20)
    };

    /// <summary>Last CSRF token per cookie, so most POSTs need only one request.</summary>
    private static readonly ConcurrentDictionary<string, string> CsrfTokens = new();

    /// <summary>Accepts a raw cookie value, or a pasted ".ROBLOSECURITY=..." string.</summary>
    public static string NormalizeCookie(string input)
    {
        var c = input.Trim().Trim('"');
        const string prefix = ".ROBLOSECURITY=";
        if (c.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) c = c[prefix.Length..];
        var semi = c.IndexOf(';');
        if (semi >= 0) c = c[..semi];
        return c.Trim();
    }

    private static HttpRequestMessage NewRequest(HttpMethod method, string url, string? cookie)
    {
        var req = new HttpRequestMessage(method, url);
        if (cookie != null) req.Headers.Add("Cookie", $".ROBLOSECURITY={cookie}");
        req.Headers.Referrer = new Uri("https://www.roblox.com/");
        req.Headers.UserAgent.ParseAdd("Reprole/1.1");
        return req;
    }

    /// <summary>
    /// Sends a POST that needs a CSRF token. Roblox first answers 403 with an
    /// x-csrf-token header; the request is then repeated with that token.
    /// </summary>
    private static async Task<HttpResponseMessage> PostWithCsrfAsync(
        string url, string cookie, object body, Action<HttpRequestMessage>? configure = null)
    {
        CsrfTokens.TryGetValue(cookie, out var csrf);
        for (var attempt = 0; ; attempt++)
        {
            var req = NewRequest(HttpMethod.Post, url, cookie);
            configure?.Invoke(req);
            if (csrf != null) req.Headers.Add("x-csrf-token", csrf);
            req.Content = JsonContent.Create(body);

            var res = await Http.SendAsync(req);
            if (res.StatusCode == HttpStatusCode.Unauthorized)
            {
                res.Dispose();
                throw new InvalidCookieException();
            }
            if (attempt == 0 && res.StatusCode == HttpStatusCode.Forbidden &&
                res.Headers.TryGetValues("x-csrf-token", out var tokens))
            {
                csrf = tokens.First();
                CsrfTokens[cookie] = csrf;
                res.Dispose();
                continue;
            }
            return res;
        }
    }

    /// <summary>Returns the user the cookie belongs to.</summary>
    public static async Task<RobloxUser> GetAuthenticatedUserAsync(string cookie)
    {
        using var req = NewRequest(HttpMethod.Get, "https://users.roblox.com/v1/users/authenticated", cookie);
        using var res = await Http.SendAsync(req);
        if (res.StatusCode == HttpStatusCode.Unauthorized) throw new InvalidCookieException();
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadFromJsonAsync<RobloxUser>()
               ?? throw new InvalidOperationException("Roblox returned an empty response.");
    }

    /// <summary>Gets a one-time ticket that the Roblox client exchanges for a session.</summary>
    public static async Task<string> GetAuthTicketAsync(string cookie)
    {
        using var res = await PostWithCsrfAsync(
            "https://auth.roblox.com/v1/authentication-ticket", cookie, new { },
            r => r.Headers.Add("RBXAuthenticationNegotiation", "1"));
        res.EnsureSuccessStatusCode();
        if (res.Headers.TryGetValues("rbx-authentication-ticket", out var tickets))
            return tickets.First();
        throw new InvalidOperationException("Roblox did not return an authentication ticket.");
    }

    /// <summary>
    /// The account's own online status, read with its own login so the game it's in is visible.
    /// Type: 0 offline, 1 online, 2 in game, 3 in Studio, 4 invisible.
    /// </summary>
    public static async Task<(int Type, string? Location)?> GetPresenceAsync(long userId, string cookie)
    {
        using var res = await PostWithCsrfAsync("https://presence.roblox.com/v1/presence/users", cookie,
            new { userIds = new[] { userId } });
        if (!res.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        foreach (var p in doc.RootElement.GetProperty("userPresences").EnumerateArray())
        {
            var type = p.GetProperty("userPresenceType").GetInt32();
            var location = p.TryGetProperty("lastLocation", out var l) && l.ValueKind == JsonValueKind.String
                ? l.GetString() : null;
            return (type, string.IsNullOrWhiteSpace(location) ? null : location);
        }
        return null;
    }

    /// <summary>The account's Robux balance.</summary>
    public static async Task<long?> GetRobuxAsync(long userId, string cookie)
    {
        using var req = NewRequest(HttpMethod.Get, $"https://economy.roblox.com/v1/users/{userId}/currency", cookie);
        using var res = await Http.SendAsync(req);
        if (!res.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return doc.RootElement.TryGetProperty("robux", out var r) ? r.GetInt64() : null;
    }

    /// <summary>Headshot image URLs, keyed by user ID.</summary>
    public static async Task<Dictionary<long, string>> GetAvatarUrlsAsync(IEnumerable<long> userIds, int size = 48)
    {
        var result = new Dictionary<long, string>();
        foreach (var batch in userIds.Distinct().Chunk(100))
        {
            var url = "https://thumbnails.roblox.com/v1/users/avatar-headshot" +
                      $"?userIds={string.Join(',', batch)}&size={size}x{size}&format=Png&isCircular=false";
            using var req = NewRequest(HttpMethod.Get, url, null);
            using var res = await Http.SendAsync(req);
            if (!res.IsSuccessStatusCode) continue;
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            foreach (var item in doc.RootElement.GetProperty("data").EnumerateArray())
            {
                // "Pending" pictures are still being made by Roblox; ask again later.
                if (item.TryGetProperty("state", out var state) && state.GetString() is { } st && st != "Completed") continue;
                if (item.TryGetProperty("imageUrl", out var img) && img.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrEmpty(img.GetString()))
                    result[item.GetProperty("targetId").GetInt64()] = img.GetString()!;
            }
        }
        return result;
    }

    /// <summary>Downloads a picture from Roblox's image servers (https *.rbxcdn.com only, at most 2 MB).</summary>
    public static async Task<byte[]?> DownloadImageAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !uri.Host.EndsWith(".rbxcdn.com", StringComparison.OrdinalIgnoreCase))
            return null;
        using var req = new HttpRequestMessage(HttpMethod.Get, uri);
        using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        if (!res.IsSuccessStatusCode || res.Content.Headers.ContentLength > 2_000_000) return null;
        var bytes = await res.Content.ReadAsByteArrayAsync();
        return bytes.Length is > 0 and <= 2_000_000 ? bytes : null;
    }

    /// <summary>The name of the game a place belongs to, or null if it can't be found.</summary>
    public static async Task<string?> GetPlaceNameAsync(long placeId)
    {
        try
        {
            using var req1 = NewRequest(HttpMethod.Get, $"https://apis.roblox.com/universes/v1/places/{placeId}/universe", null);
            using var res1 = await Http.SendAsync(req1);
            if (!res1.IsSuccessStatusCode) return null;
            using var u = JsonDocument.Parse(await res1.Content.ReadAsStringAsync());
            if (!u.RootElement.TryGetProperty("universeId", out var uid) || uid.ValueKind != JsonValueKind.Number)
                return null;

            using var req2 = NewRequest(HttpMethod.Get, $"https://games.roblox.com/v1/games?universeIds={uid.GetInt64()}", null);
            using var res2 = await Http.SendAsync(req2);
            if (!res2.IsSuccessStatusCode) return null;
            using var g = JsonDocument.Parse(await res2.Content.ReadAsStringAsync());
            var data = g.RootElement.GetProperty("data");
            return data.GetArrayLength() > 0 ? data[0].GetProperty("name").GetString() : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or KeyNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Fills in what a join target needs before launching: resolves roblox.com/share links,
    /// and looks up the access code for a private server link.
    /// </summary>
    public static async Task ResolveJoinTargetAsync(JoinTarget target, string cookie)
    {
        if (!string.IsNullOrEmpty(target.ShareCode))
        {
            using var res = await PostWithCsrfAsync(
                "https://apis.roblox.com/sharelinks/v1/resolve-link", cookie,
                new { linkId = target.ShareCode, linkType = target.ShareType ?? "Server" });
            if (!res.IsSuccessStatusCode)
                throw new InvalidOperationException("Roblox couldn't open that share link. It may have expired.");

            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            if (root.TryGetProperty("privateServerInviteData", out var ps) && ps.ValueKind == JsonValueKind.Object)
            {
                if (ps.TryGetProperty("status", out var st) && st.GetString() is { } s && s != "Valid")
                    throw new InvalidOperationException($"That private server link isn't valid ({s}).");
                target.PlaceId = ps.GetProperty("placeId").GetInt64();
                target.LinkCode = ps.GetProperty("linkCode").GetString();
            }
            else if (root.TryGetProperty("experienceDetailsInviteData", out var ex) && ex.ValueKind == JsonValueKind.Object)
            {
                target.PlaceId = ex.GetProperty("placeId").GetInt64();
            }
            else
            {
                throw new InvalidOperationException("That share link doesn't point to a game or server.");
            }
            target.ShareCode = null;
        }

        if (target.LinkCode != null && target.AccessCode == null)
            target.AccessCode = await GetPrivateServerAccessCodeAsync(target.PlaceId, target.LinkCode, cookie);
    }

    private static readonly Regex AccessCodeRegex = new(
        @"joinPrivateGame\(\s*\d+\s*,\s*'([0-9a-fA-F\-]{36})'", RegexOptions.Compiled);

    /// <summary>
    /// The private server's access code, read from the game page the link opens.
    /// Returns null if it can't be found; Roblox can often still join with the link code alone.
    /// </summary>
    private static async Task<string?> GetPrivateServerAccessCodeAsync(long placeId, string linkCode, string cookie)
    {
        try
        {
            var url = $"https://www.roblox.com/games/{placeId}/?privateServerLinkCode={Uri.EscapeDataString(linkCode)}";
            using var req = NewRequest(HttpMethod.Get, url, cookie);
            using var res = await Http.SendAsync(req);
            if (!res.IsSuccessStatusCode) return null;
            var match = AccessCodeRegex.Match(await res.Content.ReadAsStringAsync());
            return match.Success ? match.Groups[1].Value : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }
}
