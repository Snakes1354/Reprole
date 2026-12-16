namespace Reprole.Services;

/// <summary>What changed in each version, shown in the What's new window.</summary>
public static class Changelog
{
    public sealed record Release(Version Version, string[] Changes);

    /// <summary>Newest first. Add an entry here for every release.</summary>
    public static readonly Release[] Releases =
    {
        new(new Version(1, 25, 0), new[]
        {
            "Glass theme: Settings → Appearance → Theme → Glass gives Reprole see-through, frosted windows that blur your desktop behind them. Light or dark follows Windows. Needs Windows 11.",
            "Right-click menus now open their submenus (Graphics level, Frame rate cap, Groups, Join server of) and show a tick next to options that are on.",
        }),
        new(new Version(1, 24, 0), new[]
        {
            "Graphics level per account: right-click accounts → Graphics level to pick a Roblox graphics level from 1 to 10 they launch with, like 10 for your main and 3 for alts. They get a teal GFX badge; Don't change keeps your own setting.",
        }),
        new(new Version(1, 23, 0), new[]
        {
            "Hidden accounts: right-click → Hide from the list moves rarely used accounts under a Show hidden accounts button below the list. A search still finds them.",
            "Confirm big launches: Reprole asks before launching more than 6 accounts at once (change it in Settings → Launching).",
            "Launch progress on the taskbar: Reprole's taskbar button fills up as accounts open, and turns red if one fails.",
        }),
        new(new Version(1, 22, 0), new[]
        {
            "Join a player: right-click accounts → Join a player… and type a username; those accounts join the server that player is in.",
            "Join a friend: right-click an account → Join a friend… lists its friends who are in a game; Join sends that account straight in.",
            "Reorder favourites: drag games on the favourites bar, or right-click one for Move left, Move right and Sort all by most joined.",
        }),
        new(new Version(1, 21, 0), new[]
        {
            "Import Roblox favourites: right-click an account (or the ☆ next to the Game box) → Import Roblox favourites… to add the games it favourited on Roblox to the favourites bar.",
        }),
        new(new Version(1, 20, 0), new[]
        {
            "Smarter anti-AFK: each client has its own timer that restarts when you use it, so only clients left alone get a key press, at slightly random times. The window you're playing in is never touched.",
            "Crash details: when a client crashes, the activity log says why (for example out of memory or the graphics driver) with a tip on what to do.",
            "Settings are split into tabs (Appearance, Launching, Windows, Anti-AFK, Performance, Notifications, Updates, Security, Backup) and reopen on the tab you last used.",
        }),
        new(new Version(1, 19, 0), new[]
        {
            "Restore last session: after your PC restarts, Reprole offers to reopen the accounts that were playing, each back in its game.",
            "🧽 Clean Roblox files: frees disk space by deleting old Roblox log files, leftover update downloads and the web cache.",
        }),
        new(new Version(1, 18, 0), new[]
        {
            "Faster launches: each account opens as soon as the previous client's window is up, instead of waiting a fixed time (Settings → Launching).",
            "Add several in a row: after adding an account, Reprole offers to add another straight away.",
            "Window titles show the game too, for example \"MainAlt - Adopt Me! - Roblox\".",
            "Live previews has a Keep on top switch, so it stays above the Roblox windows.",
        }),
        new(new Version(1, 17, 0), new[]
        {
            "🖼 Live previews: a window with a live picture of every Roblox window. Click one to switch to it.",
            "Colours: pick Reprole's highlight colour in Settings → Appearance.",
            "Getting started guide: a short walkthrough, shown on first start and in Settings → Updates → Getting started.",
        }),
        new(new Version(1, 16, 0), new[]
        {
            "Auto-arrange: after launching, the Roblox windows are tiled side by side by themselves (Settings → Windows).",
            "Name tags: each Roblox window shows its account's name in the corner, even in full screen. Clicks go straight through it.",
            "Show window: right-click an account → Show window, or double-click an account that's already running, to bring its Roblox window to the front.",
            "Arranging windows no longer jumps between them.",
        }),
        new(new Version(1, 15, 1), new[]
        {
            "Several Roblox windows can now stay on screen together: auto-minimize (which minimized every client except the one you clicked) is now off. Turn it back on in Settings → Windows if you want it.",
            "Arrange in grid and Arrange small also bring back minimized windows, and turn auto-minimize off.",
        }),
        new(new Version(1, 15, 0), new[]
        {
            "What's new: this window, shown after each automatic update (also in Settings → Updates).",
            "⟳ Restart all clients: closes every Roblox client and rejoins each one into the game it was in.",
            "Roblox outage warning: when a client crashes or disconnects, Reprole checks whether Roblox (or your internet) is down. If it is, auto-relaunch waits and carries on by itself once it's back.",
            "Automatic backups: a copy of your saved accounts is kept every day (last 7 days, still encrypted). Restore one in Settings → Backup.",
        }),
        new(new Version(1, 14, 0), new[]
        {
            "■ Stop launching: cancel the accounts still waiting in a multi-launch.",
            "Stuck joining fix: a client that hasn't joined a server after 3 minutes is closed and tried again.",
            "Edit several accounts at once: same note, colour or launch order.",
            "Launch order numbers: numbered accounts always open first, in number order.",
        }),
        new(new Version(1, 13, 0), new[]
        {
            "♻ Recently removed: removed accounts can be restored for 30 days.",
            "Frozen client fix: a client that's Not responding for 1 minute is closed and relaunched.",
            "Avatars are saved on your PC so they show instantly, and hovering shows a bigger picture.",
        }),
        new(new Version(1, 12, 0), new[]
        {
            "Join server of: send accounts into the exact server another of your accounts is in.",
            "🔑 Re-login expired: log in again to every expired account, one after another.",
            "🤝 Friend my accounts: makes your accounts friends with each other.",
        }),
        new(new Version(1, 11, 0), new[]
        {
            "Server column: see which server each account is in; accounts in the same server share a colour.",
            "Regular login and ban checks, with a warning banner.",
        }),
        new(new Version(1, 10, 0), new[]
        {
            "Server hop, rejoin same server, and follow my main.",
            "Pin a Roblox window on top, and set a frame rate cap per account.",
            "🧹 Clean up: remove expired and banned accounts in one go.",
        }),
        new(new Version(1, 9, 0), new[]
        {
            "Master password, lock, and sign out everywhere else.",
        }),
    };

    /// <summary>Releases newer than <paramref name="since"/> up to the running version (just the running one if null).</summary>
    public static List<Release> Since(Version? since, Version current) =>
        Releases.Where(r => r.Version <= current && (since == null ? r.Version == current : r.Version > since)).ToList();
}
