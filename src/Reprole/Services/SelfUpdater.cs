using System.Diagnostics;
using System.Text.Json;

namespace Reprole.Services;

/// <summary>
/// Downloads a new Reprole.exe from GitHub Releases in the background and swaps it in
/// when Reprole closes (or straight away with "Restart now").
/// </summary>
public static class SelfUpdater
{
    private const string ApiUrl = "https://api.github.com/repos/snakes1354/reprole/releases/latest";
    private const string AssetName = "Reprole.exe";

    private static string UpdateDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Reprole", "update");

    /// <summary>The downloaded exe, ready to swap in, or null.</summary>
    public static string? PendingExe { get; private set; }

    /// <summary>True when Reprole runs as a single exe it can replace (not from `dotnet run`).</summary>
    public static bool CanSelfUpdate
    {
        get
        {
            var path = Environment.ProcessPath;
            return path != null &&
                   Path.GetFileName(path).Equals(AssetName, StringComparison.OrdinalIgnoreCase) &&
                   File.Exists(path);
        }
    }

    /// <summary>Downloads the release's Reprole.exe. Returns true if it's ready to install.</summary>
    public static async Task<bool> DownloadAsync(Version version)
    {
        if (!CanSelfUpdate) return false;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Reprole-updater");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using var doc = JsonDocument.Parse(await http.GetStringAsync(ApiUrl));

            string? url = null;
            long size = 0;
            foreach (var asset in doc.RootElement.GetProperty("assets").EnumerateArray())
            {
                if (!string.Equals(asset.GetProperty("name").GetString(), AssetName, StringComparison.OrdinalIgnoreCase))
                    continue;
                url = asset.GetProperty("browser_download_url").GetString();
                size = asset.GetProperty("size").GetInt64();
                break;
            }
            if (url == null) return false;

            Directory.CreateDirectory(UpdateDir);
            var target = Path.Combine(UpdateDir, $"Reprole-{version.ToString(3)}.exe");
            if (!(File.Exists(target) && new FileInfo(target).Length == size))
            {
                var partial = target + ".part";
                await using (var src = await http.GetStreamAsync(url))
                await using (var dst = File.Create(partial))
                    await src.CopyToAsync(dst);
                File.Move(partial, target, overwrite: true);
            }

            // Only accept a complete Windows program.
            var info = new FileInfo(target);
            if (info.Length != size || info.Length < 1_000_000 || !StartsWithMz(target))
            {
                File.Delete(target);
                return false;
            }

            PendingExe = target;
            return true;
        }
        catch (Exception)
        {
            return false; // offline or rate-limited: try again next start
        }
    }

    /// <summary>
    /// Starts a small helper that waits for Reprole to exit, replaces Reprole.exe with the
    /// downloaded one (keeping Reprole.exe.bak), and reopens it if <paramref name="restart"/>.
    /// </summary>
    public static bool Install(bool restart)
    {
        var current = Environment.ProcessPath;
        if (PendingExe == null || current == null || !File.Exists(PendingExe)) return false;

        try
        {
            var script = Path.Combine(UpdateDir, "install-update.cmd");
            var pid = Environment.ProcessId;
            var lines = new List<string>
            {
                "@echo off",
                // Wait (up to about 60 s) for this Reprole to close.
                "set /a tries=0",
                ":wait",
                $"tasklist /FI \"PID eq {pid}\" | find \"{pid}\" >nul",
                "if not errorlevel 1 (",
                "  set /a tries+=1",
                "  if %tries% geq 60 goto end",
                "  timeout /t 1 /nobreak >nul",
                "  goto wait",
                ")",
                $"copy /y \"{current}\" \"{current}.bak\" >nul",
                $"copy /y \"{PendingExe}\" \"{current}\" >nul",
                $"if not errorlevel 1 del \"{PendingExe}\"",
            };
            if (restart) lines.Add($"start \"\" \"{current}\"");
            lines.Add(":end");
            lines.Add("(goto) 2>nul & del \"%~f0\"");
            File.WriteAllLines(script, lines);

            Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{script}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            PendingExe = null;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool StartsWithMz(string path)
    {
        using var f = File.OpenRead(path);
        return f.ReadByte() == 'M' && f.ReadByte() == 'Z';
    }
}
