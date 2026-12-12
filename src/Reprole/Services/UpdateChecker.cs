using System.Reflection;
using System.Text.Json;

namespace Reprole.Services;

public sealed record UpdateInfo(Version Version, string Url);

/// <summary>Checks GitHub Releases for a newer version of Reprole.</summary>
public static class UpdateChecker
{
    public const string ReleasesUrl = "https://github.com/snakes1354/reprole/releases/latest";
    private const string ApiUrl = "https://api.github.com/repos/snakes1354/reprole/releases/latest";

    public static Version CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);

    /// <summary>Returns the newer release, or null if this is the latest version (or the check failed).</summary>
    public static async Task<UpdateInfo?> CheckAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Reprole-update-check");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using var doc = JsonDocument.Parse(await http.GetStringAsync(ApiUrl));

            var tag = doc.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v', 'V');
            var url = doc.RootElement.GetProperty("html_url").GetString() ?? ReleasesUrl;
            if (!Version.TryParse(tag, out var latest)) return null;

            var current = CurrentVersion;
            var currentComparable = new Version(current.Major, current.Minor, Math.Max(current.Build, 0));
            var latestComparable = new Version(latest.Major, latest.Minor, Math.Max(latest.Build, 0));
            return latestComparable > currentComparable ? new UpdateInfo(latestComparable, url) : null;
        }
        catch (Exception)
        {
            return null; // offline, rate-limited or no release yet
        }
    }
}
