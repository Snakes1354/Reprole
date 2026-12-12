using System.Diagnostics;
using Microsoft.Win32;
using Reprole.Models;

namespace Reprole.Services;

public static class RobloxLauncher
{
    /// <summary>
    /// Opens a Roblox client logged in as the given account: to the Roblox home screen,
    /// or straight into a game when a target is given.
    /// </summary>
    /// <returns>The launch's browser tracker ID, used to recognise the new client process.</returns>
    public static async Task<long> LaunchAsync(Account account, JoinTarget? target = null)
    {
        var ticket = await RobloxApi.GetAuthTicketAsync(account.Cookie);
        var launchTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var trackerId = Random.Shared.NextInt64(100_000_000_000, 999_999_999_999);

        var parts = new List<string>
        {
            "roblox-player:1",
            target == null ? "launchmode:app" : "launchmode:play",
            $"gameinfo:{ticket}",
            $"launchtime:{launchTime}",
        };
        if (target != null)
            parts.Add("placelauncherurl:" + Uri.EscapeDataString(target.PlaceLauncherUrl(trackerId)));
        parts.Add($"browsertrackerid:{trackerId}");
        parts.Add("robloxLocale:en_us");
        parts.Add("gameLocale:en_us");
        var uri = string.Join("+", parts);

        var player = FindPlayerExe();
        var psi = player != null
            ? new ProcessStartInfo(player, uri) { UseShellExecute = false }
            : new ProcessStartInfo(uri) { UseShellExecute = true };

        try
        {
            Process.Start(psi);
            return trackerId;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new InvalidOperationException(
                "Roblox doesn't seem to be installed. Install it from roblox.com and try again.");
        }
    }

    /// <summary>Finds RobloxPlayerBeta.exe through the roblox-player protocol registration.</summary>
    private static string? FindPlayerExe()
    {
        foreach (var root in new[] { Registry.CurrentUser, Registry.ClassesRoot })
        {
            var keyPath = root == Registry.CurrentUser
                ? @"Software\Classes\roblox-player\shell\open\command"
                : @"roblox-player\shell\open\command";
            using var key = root.OpenSubKey(keyPath);
            if (key?.GetValue(null) is not string command) continue;

            // Value looks like: "C:\...\RobloxPlayerBeta.exe" %1
            var exe = command.StartsWith('"')
                ? command[1..command.IndexOf('"', 1)]
                : command.Split(' ')[0];
            if (File.Exists(exe)) return exe;
        }
        return null;
    }
}
