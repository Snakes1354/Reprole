using System.Web;

namespace Reprole.Services;

/// <summary>Where to send an account when it launches.</summary>
public sealed class JoinTarget
{
    public long PlaceId { get; set; }

    /// <summary>A specific server (its JobId / game instance ID).</summary>
    public string? JobId { get; set; }

    /// <summary>Private server link code, from ?privateServerLinkCode=...</summary>
    public string? LinkCode { get; set; }

    /// <summary>Private server access code, looked up from the link code.</summary>
    public string? AccessCode { get; set; }

    /// <summary>Code from a roblox.com/share link, resolved before launching.</summary>
    public string? ShareCode { get; set; }
    public string? ShareType { get; set; }

    public bool IsPrivateServer => LinkCode != null || AccessCode != null;

    public string PlaceLauncherUrl(long browserTrackerId)
    {
        static string E(string v) => Uri.EscapeDataString(v);
        const string Base = "https://www.roblox.com/Game/PlaceLauncher.ashx?";

        if (IsPrivateServer)
            return Base + $"request=RequestPrivateGame&placeId={PlaceId}" +
                   $"&accessCode={E(AccessCode ?? "")}&linkCode={E(LinkCode ?? "")}";

        if (!string.IsNullOrEmpty(JobId))
            return Base + $"request=RequestGameJob&browserTrackerId={browserTrackerId}&placeId={PlaceId}" +
                   $"&gameId={E(JobId)}&isPlayTogetherGame=false";

        return Base + $"request=RequestGame&browserTrackerId={browserTrackerId}&placeId={PlaceId}" +
               "&isPlayTogetherGame=false";
    }
}

public static class GameLink
{
    /// <summary>
    /// Understands: a Place ID ("606849621"), a game link (roblox.com/games/606849621/...),
    /// a private server link (...?privateServerLinkCode=...), a server link
    /// (games/start?placeId=...&amp;gameInstanceId=...) and roblox.com/share?code=... links.
    /// </summary>
    public static JoinTarget Parse(string input, string? jobId = null)
    {
        input = input.Trim();
        var target = new JoinTarget();

        if (long.TryParse(input, out var id))
        {
            target.PlaceId = id;
        }
        else
        {
            var text = input.Contains("://") ? input : "https://" + input;
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) ||
                !(uri.Host == "roblox.com" || uri.Host.EndsWith(".roblox.com")))
                throw new FormatException("Enter a Place ID or a roblox.com game link.");

            var query = HttpUtility.ParseQueryString(uri.Query);
            var segments = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            var first = segments.Length > 0 ? segments[0].ToLowerInvariant() : "";

            if (first == "share")
            {
                target.ShareCode = query["code"];
                target.ShareType = query["type"] ?? "Server";
            }
            else if (first == "games" && segments.Length > 1 && long.TryParse(segments[1], out var pid))
            {
                target.PlaceId = pid;
            }
            else if (long.TryParse(query["placeId"], out var qpid))
            {
                target.PlaceId = qpid; // games/start?placeId=...
            }

            target.LinkCode = NullIfEmpty(query["privateServerLinkCode"]);
            target.JobId = NullIfEmpty(query["gameInstanceId"]) ?? NullIfEmpty(query["gameId"]);
        }

        if (!string.IsNullOrWhiteSpace(jobId)) target.JobId = jobId.Trim();

        if (target.PlaceId <= 0 && string.IsNullOrEmpty(target.ShareCode))
            throw new FormatException("Couldn't find a game in that link. Paste a Place ID or a roblox.com game link.");

        return target;
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
