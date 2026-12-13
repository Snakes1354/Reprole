using System.Net.Http.Json;
using Reprole.Models;

namespace Reprole.Services;

/// <summary>Posts selected activity-log events to a Discord webhook.</summary>
public sealed class DiscordNotifier
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly AppSettings _settings;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public DiscordNotifier(AppSettings settings)
    {
        _settings = settings;
        ActivityLog.Added += OnActivity;
    }

    public static bool IsWebhookUrl(string url) =>
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) && u.Scheme == "https" &&
        (u.Host is "discord.com" or "discordapp.com" or "canary.discord.com" or "ptb.discord.com") &&
        u.AbsolutePath.StartsWith("/api/webhooks/", StringComparison.Ordinal);

    private bool ShouldSend(ActivityType kind) => kind switch
    {
        ActivityType.Crash or ActivityType.Relaunch => _settings.NotifyCrashes,
        ActivityType.Disconnect => _settings.NotifyDisconnects,
        ActivityType.LoginExpired or ActivityType.Banned => _settings.NotifyExpiredLogins,
        _ => false
    };

    private async void OnActivity(ActivityEntry entry)
    {
        var url = _settings.DiscordWebhookUrl;
        if (string.IsNullOrWhiteSpace(url) || !IsWebhookUrl(url) || !ShouldSend(entry.Kind)) return;
        try { await SendAsync(url, entry); }
        catch (Exception) { /* notifications are best-effort */ }
    }

    /// <summary>Sends a test message; returns an error message, or null on success.</summary>
    public static async Task<string?> SendTestAsync(string url)
    {
        if (!IsWebhookUrl(url)) return "That doesn't look like a Discord webhook link (https://discord.com/api/webhooks/...).";
        try
        {
            using var res = await Http.PostAsJsonAsync(url.Trim(), Payload(
                new ActivityEntry(DateTime.Now, ActivityType.Info, null, "Test message: Reprole notifications are working.")));
            return res.IsSuccessStatusCode ? null : $"Discord answered {(int)res.StatusCode} {res.ReasonPhrase}.";
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    private async Task SendAsync(string url, ActivityEntry entry)
    {
        // One message at a time, spaced out to stay well inside Discord's rate limits.
        await _gate.WaitAsync();
        try
        {
            using var res = await Http.PostAsJsonAsync(url.Trim(), Payload(entry));
            await Task.Delay(1000);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static object Payload(ActivityEntry e)
    {
        var color = e.Kind switch
        {
            ActivityType.Crash => 0xE5484D,
            ActivityType.Disconnect => 0xF59E0B,
            ActivityType.Relaunch => 0x3B6FF5,
            ActivityType.LoginExpired => 0xA855F7,
            ActivityType.Banned => 0x991B1B,
            _ => 0x22C55E
        };
        return new
        {
            username = "Reprole",
            embeds = new[]
            {
                new
                {
                    title = e.Account != null ? $"{e.KindText}: {e.Account}" : e.KindText,
                    description = e.Message,
                    color,
                    timestamp = e.Time.ToUniversalTime().ToString("o")
                }
            }
        };
    }
}
