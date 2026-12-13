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

    private const string RepoUrl = "https://github.com/snakes1354/reprole";

    /// <summary>The newer release (null if this is the latest version), or why the check failed.</summary>
    public sealed record Result(UpdateInfo? Update, string? Error);

    /// <summary>
    /// Looks for a newer release. Asks the GitHub API first; if that fails (it allows only 60 checks
    /// an hour per internet connection, which a shared connection can use up), reads the version
    /// from where github.com's "latest release" page redirects to.
    /// </summary>
    public static async Task<Result> CheckAsync()
    {
        string apiError;
        try
        {
            return new Result(await CheckApiAsync(), null);
        }
        catch (Exception ex)
        {
            apiError = ex.Message;
        }

        try
        {
            return new Result(await CheckRedirectAsync(), null);
        }
        catch (Exception ex)
        {
            return new Result(null, $"Couldn't reach GitHub to check for updates ({ex.Message}; {apiError}).");
        }
    }

    private static bool IsNewer(Version latest) => Normalize(latest) > Normalize(CurrentVersion);

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    private static async Task<UpdateInfo?> CheckApiAsync()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Reprole-update-check");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        using var res = await http.GetAsync(ApiUrl);
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"GitHub API answered {(int)res.StatusCode}");
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        var root = doc.RootElement;

        var tag = root.GetProperty("tag_name").GetString()?.TrimStart('v', 'V');
        var page = root.GetProperty("html_url").GetString() ?? ReleasesUrl;
        if (!Version.TryParse(tag, out var latest)) throw new FormatException($"unexpected release name \"{tag}\"");
        if (!IsNewer(latest)) return null;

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
        return new UpdateInfo(Normalize(latest), page, exeUrl, shaUrl, digest);
    }

    private static async Task<UpdateInfo?> CheckRedirectAsync()
    {
        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Reprole-update-check");
        using var res = await http.GetAsync($"{RepoUrl}/releases/latest");
        var location = res.Headers.Location?.ToString() ?? "";
        var i = location.LastIndexOf("/tag/", StringComparison.Ordinal);
        if (i < 0) throw new HttpRequestException($"github.com answered {(int)res.StatusCode}");

        var tag = Uri.UnescapeDataString(location[(i + 5)..]);
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var latest)) throw new FormatException($"unexpected release name \"{tag}\"");
        if (!IsNewer(latest)) return null;

        var download = $"{RepoUrl}/releases/download/{Uri.EscapeDataString(tag)}";
        return new UpdateInfo(Normalize(latest), $"{RepoUrl}/releases/tag/{Uri.EscapeDataString(tag)}",
            $"{download}/Reprole.exe", $"{download}/Reprole.exe.sha256", null);
    }
}
