namespace Reprole.Models;

public sealed class AppSettings
{
    /// <summary>Hold Roblox's single-instance lock so several clients can run at once.</summary>
    public bool MultiInstanceEnabled { get; set; } = true;

    /// <summary>Pause between launches when several accounts are launched together.</summary>
    public int LaunchDelaySeconds { get; set; } = 5;

    /// <summary>Ask before launching more than this many accounts at once (0 = never ask).</summary>
    public int ConfirmLaunchAbove { get; set; } = 6;

    /// <summary>Check every saved login (and load Robux) when Reprole starts.</summary>
    public bool CheckLoginsOnStartup { get; set; } = true;

    /// <summary>Check every login and ban status in the background this often (0 = never).</summary>
    public int LoginCheckHours { get; set; } = 6;

    /// <summary>When logins were last checked.</summary>
    public DateTime LastLoginCheck { get; set; }

    // ----- Performance -----

    /// <summary>Turn down Roblox clients you aren't using (only while 2+ clients are running).</summary>
    public bool OptimizeEnabled { get; set; } = true;

    /// <summary>Give background clients below-normal CPU priority.</summary>
    public bool LowerBackgroundPriority { get; set; } = true;

    /// <summary>Put background clients in Windows efficiency mode (EcoQoS).</summary>
    public bool BackgroundEfficiencyMode { get; set; } = true;

    /// <summary>Free unused memory from background clients every minute.</summary>
    public bool TrimBackgroundMemory { get; set; } = true;

    /// <summary>Hard CPU limit for each background client, in % of the whole CPU. 0 = no limit.</summary>
    public int BackgroundCpuLimitPercent { get; set; } = 0;

    /// <summary>Give the client you're using above-normal priority.</summary>
    public bool BoostActiveClient { get; set; } = true;

    // ----- Clients -----

    /// <summary>Rename each Roblox window to "{account} - Roblox".</summary>
    public bool NameClientWindows { get; set; } = true;

    /// <summary>Mute every client except the one you're using (while 2+ are running).</summary>
    public bool MuteBackgroundClients { get; set; } = true;

    /// <summary>Reopen a client for the same account and game if it crashes.</summary>
    public bool AutoRelaunchOnCrash { get; set; } = true;

    /// <summary>Close and relaunch a client whose window has been "Not responding" for <see cref="FrozenSeconds"/>.</summary>
    public bool RestartFrozenClients { get; set; } = true;

    /// <summary>How long a client must be frozen before it's restarted.</summary>
    public int FrozenSeconds { get; set; } = 60;

    /// <summary>Close and retry a client that still hasn't got into its game after <see cref="StuckMinutes"/>.</summary>
    public bool RestartStuckClients { get; set; } = true;

    /// <summary>How long a client may take to get into its game before it counts as stuck.</summary>
    public int StuckMinutes { get; set; } = 3;

    /// <summary>Reopen a client in the same game when it gets disconnected (detected from Roblox's logs).</summary>
    public bool AutoRejoinOnDisconnect { get; set; } = true;

    /// <summary>
    /// Minimize the other Roblox clients when you switch to one (while 2+ are running). Off by
    /// default: it stops you having several clients on screen at once.
    /// </summary>
    public bool AutoMinimizeBackground { get; set; }

    /// <summary>Reprole's highlight colour (a name from ThemeManager.Accents).</summary>
    public string AccentColor { get; set; } = "Blue";

    /// <summary>Whether the getting started guide has been shown (it opens by itself once).</summary>
    public bool SeenGuide { get; set; }

    /// <summary>Open the next account as soon as the previous client's window is up, instead of a fixed wait.</summary>
    public bool SmartLaunchWait { get; set; } = true;

    /// <summary>Add the game's name to each Roblox window's title (with window naming on).</summary>
    public bool ShowGameInTitle { get; set; } = true;

    /// <summary>After a PC restart, offer to reopen the accounts that were running.</summary>
    public bool OfferRestoreSession { get; set; } = true;

    /// <summary>Keep the Live previews window above other windows.</summary>
    public bool PreviewsOnTop { get; set; }

    /// <summary>Tile the Roblox windows side by side after launching accounts.</summary>
    public bool AutoArrangeOnLaunch { get; set; } = true;

    /// <summary>Show the account's name in the corner of each Roblox window.</summary>
    public bool ShowNameTags { get; set; } = true;

    /// <summary>For one-off changes to saved settings when Reprole updates.</summary>
    public int SettingsVersion { get; set; }

    // ----- Anti-AFK -----

    /// <summary>Press a key in idle clients every few minutes so Roblox doesn't kick them after 20 minutes.</summary>
    public bool AntiAfkEnabled { get; set; } = true;

    /// <summary>Minutes between key presses (1–19).</summary>
    public int AntiAfkIntervalMinutes { get; set; } = 10;

    /// <summary>"Quiet" (no focus change) or "Reliable" (briefly focuses each window).</summary>
    public string AntiAfkMethod { get; set; } = "Quiet";

    /// <summary>"Space" (jump) or "Right" (turn camera).</summary>
    public string AntiAfkKey { get; set; } = "Space";

    // ----- Appearance -----

    /// <summary>"System", "Light" or "Dark".</summary>
    public string Theme { get; set; } = "System";

    // ----- Discord -----

    public string DiscordWebhookUrl { get; set; } = "";
    public bool NotifyCrashes { get; set; } = true;
    public bool NotifyDisconnects { get; set; } = true;
    public bool NotifyExpiredLogins { get; set; } = true;

    // ----- Other -----

    /// <summary>Show each account's online status (refreshed every 30 seconds).</summary>
    public bool ShowOnlineStatus { get; set; } = true;

    /// <summary>Check GitHub for a newer version of Reprole on startup.</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>Download and install new versions automatically (Reprole restarts; clients keep running).</summary>
    public bool AutoInstallUpdates { get; set; } = true;

    // ----- Security -----

    /// <summary>Lock Reprole after this many minutes without using the PC (0 = never). Needs a master password.</summary>
    public int AutoLockMinutes { get; set; }

    /// <summary>The one-time "set a master password?" question has been asked.</summary>
    public bool OfferedMasterPassword { get; set; }

    // ----- Joining -----

    /// <summary>Favourite games, shown as one-click buttons above the Game box.</summary>
    public List<GameInfo> FavoriteGames { get; set; } = new();

    /// <summary>The last player typed into "Join a player", offered next time.</summary>
    public string LastJoinedPlayer { get; set; } = "";

    /// <summary>Accounts picked last time Join was used with nothing selected.</summary>
    public List<long> LastJoinAccountIds { get; set; } = new();

    /// <summary>Fill in the Game box when a Roblox game link is copied.</summary>
    public bool FillGameFromClipboard { get; set; } = true;

    /// <summary>Games joined recently, newest first.</summary>
    public List<RecentPlace> RecentPlaces { get; set; } = new();

    /// <summary>Put every account that joins together into the same server.</summary>
    public bool SameServerForAll { get; set; }

    // ----- Low graphics for alts -----

    /// <summary>Frame rate cap for accounts marked "low graphics" (0 = don't change).</summary>
    public int AltFpsCap { get; set; } = 30;

    /// <summary>The user's own Roblox graphics settings, put back for accounts that aren't alts.</summary>
    public Dictionary<string, string>? NormalGraphics { get; set; }

    /// <summary>The graphics values Reprole last wrote (null when the file has the user's own).</summary>
    public Dictionary<string, string>? LastWrittenGraphics { get; set; }

    /// <summary>The main account that "follow main" accounts follow (0 = none).</summary>
    public long MainAccountId { get; set; }

    /// <summary>The version that ran last time, to show what's new after an update.</summary>
    public string LastRunVersion { get; set; } = "";
}

public sealed class RecentPlace
{
    /// <summary>What the user typed: a Place ID or a link.</summary>
    public string Input { get; set; } = "";

    public string Name { get; set; } = "";

    /// <summary>The place joined (0 if not known).</summary>
    public long PlaceId { get; set; }
}
