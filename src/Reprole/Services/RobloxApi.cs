using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Reprole.Services;

public sealed record RobloxUser(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("displayName")] string DisplayName);

public sealed class InvalidCookieException : Exception
{
    public InvalidCookieException() : base("The login cookie is invalid or has expired. Add the account again.") { }
}

/// <summary>The few Roblox web endpoints Reprole needs.</summary>
public static class RobloxApi
{
    private static readonly HttpClient Http = new(new HttpClientHandler { UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(20)
    };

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

    private static HttpRequestMessage NewRequest(HttpMethod method, string url, string cookie)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Add("Cookie", $".ROBLOSECURITY={cookie}");
        req.Headers.Referrer = new Uri("https://www.roblox.com/");
        req.Headers.UserAgent.ParseAdd("Reprole/1.0");
        return req;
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

    /// <summary>
    /// Gets a one-time authentication ticket, which the Roblox client exchanges for a session.
    /// Roblox first answers 403 with an x-csrf-token header; the request is then repeated with it.
    /// </summary>
    public static async Task<string> GetAuthTicketAsync(string cookie)
    {
        string? csrf = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var req = NewRequest(HttpMethod.Post, "https://auth.roblox.com/v1/authentication-ticket", cookie);
            req.Headers.Add("RBXAuthenticationNegotiation", "1");
            if (csrf != null) req.Headers.Add("x-csrf-token", csrf);
            req.Content = JsonContent.Create(new { });

            using var res = await Http.SendAsync(req);

            if (res.StatusCode == HttpStatusCode.Unauthorized) throw new InvalidCookieException();

            if (res.StatusCode == HttpStatusCode.Forbidden &&
                res.Headers.TryGetValues("x-csrf-token", out var tokens))
            {
                csrf = tokens.First();
                continue;
            }

            res.EnsureSuccessStatusCode();
            if (res.Headers.TryGetValues("rbx-authentication-ticket", out var tickets))
                return tickets.First();

            throw new InvalidOperationException("Roblox did not return an authentication ticket.");
        }
        throw new InvalidOperationException("Could not get a CSRF token from Roblox.");
    }
}
