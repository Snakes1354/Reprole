using System.Globalization;
using System.Text.Json;

namespace Reprole.Services;

/// <summary>Checking whether an account is banned or terminated.</summary>
public static partial class RobloxApi
{
    /// <summary>True if the account is terminated (permanently banned), null if it couldn't be checked.</summary>
    public static async Task<bool?> IsTerminatedAsync(long userId)
    {
        try
        {
            using var req = NewRequest(HttpMethod.Get, $"https://users.roblox.com/v1/users/{userId}", null);
            using var res = await Http.SendAsync(req);
            if (!res.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            return doc.RootElement.TryGetProperty("isBanned", out var b) && b.ValueKind is JsonValueKind.True;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// The account's current moderation action (for example "Ban 1 Day until 14 Dec 18:00"),
    /// read from the page Roblox shows banned users. Null if the account isn't banned.
    /// </summary>
    public static async Task<string?> GetModerationAsync(string cookie)
    {
        try
        {
            using var req = NewRequest(HttpMethod.Get, "https://usermoderation.roblox.com/v1/not-approved", cookie);
            using var res = await Http.SendAsync(req);
            if (!res.IsSuccessStatusCode) return null;
            var body = await res.Content.ReadAsStringAsync();
            if (string.IsNullOrWhiteSpace(body)) return null;
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            string? type = null;
            if (root.TryGetProperty("punishmentTypeDescription", out var t) && t.ValueKind == JsonValueKind.String)
                type = t.GetString();
            if (string.IsNullOrWhiteSpace(type)) return null;

            if (root.TryGetProperty("endDate", out var end) && end.ValueKind == JsonValueKind.String &&
                DateTime.TryParse(end.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var until) &&
                until.Year > 2000)
            {
                var local = DateTime.SpecifyKind(until, DateTimeKind.Utc).ToLocalTime();
                if (local < DateTime.Now) return null; // already over
                return $"{type} (until {local:g})";
            }
            return type;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            return null;
        }
    }
}
