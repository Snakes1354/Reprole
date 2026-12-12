using System.Diagnostics;
using Microsoft.Win32;
using Reprole.Models;

namespace Reprole.Services;

public static class RobloxLauncher
{
    /// <summary>Opens a Roblox client logged in as the given account.</summary>
    public static async Task LaunchAsync(Account account)
    {
        var ticket = await RobloxApi.GetAuthTicketAsync(account.Cookie);
        var launchTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var trackerId = Random.Shared.NextInt64(100_000_000_000, 999_999_999_999);

        var uri = "roblox-player:1+launchmode:app" +
                  $"+gameinfo:{ticket}" +
                  $"+launchtime:{launchTime}" +
                  $"+browsertrackerid:{trackerId}" +
                  "+robloxLocale:en_us+gameLocale:en_us";

        var player = FindPlayerExe();
        var psi = player != null
            ? new ProcessStartInfo(player, uri) { UseShellExecute = false }
            : new ProcessStartInfo(uri) { UseShellExecute = true };

        try
        {
            Process.Start(psi);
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
