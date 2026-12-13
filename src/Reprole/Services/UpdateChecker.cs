using System.Reflection;
using System.Text.Json;

namespace Reprole.Services;

/// <param name="Version">The newer version.</param>
/// <param name="PageUrl">The release page.</param>
/// <param name="ExeUrl">Direct download of Reprole.exe (null if the release has none).</param>
/// <param name="ShaUrl">Download of Reprole.exe.sha256 (null if the release has none).</param>
/// <param name="Digest">GitHub's own "sha256:..." digest of Reprole.exe, if it provides one.</param>
public sealed record UpdateInfo(Version Version, string PageUrl, string? ExeUrl, string? ShaUrl, string? Digest);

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
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Reprole-update-check");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using var doc = JsonDocument.Parse(await http.GetStringAsync(ApiUrl));
            var root = doc.RootElement;

            var tag = root.GetProperty("tag_name").GetString()?.TrimStart('v', 'V');
            var page = root.GetProperty("html_url").GetString() ?? ReleasesUrl;
            if (!Version.TryParse(tag, out var latest)) return null;

            var current = CurrentVersion;
            var currentComparable = new Version(current.Major, current.Minor, Math.Max(current.Build, 0));
            var latestComparable = new Version(latest.Major, latest.Minor, Math.Max(latest.Build, 0));
            if (latestComparable <= currentComparable) return null;

            string? exeUrl = null, shaUrl = null, digest = null;
            if (root.TryGetProperty("assets", out var assets))
            {
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.GetProperty("name").GetString();
                    var url = a.GetProperty("browser_download_url").GetString();
                    if (name == "Reprole.exe")
                    {
                        exeUrl = url;
                        if (a.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String) digest = d.GetString();
                    }
                    else if (name == "Reprole.exe.sha256") shaUrl = url;
                }
            }
            return new UpdateInfo(latestComparable, page, exeUrl, shaUrl, digest);
        }
        catch (Exception)
        {
            return null; // offline, rate-limited or no release yet
        }
    }
}
