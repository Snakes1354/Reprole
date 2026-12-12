namespace Reprole.Models;

public sealed class AppSettings
{
    /// <summary>Hold Roblox's single-instance lock so several clients can run at once.</summary>
    public bool MultiInstanceEnabled { get; set; } = true;

    /// <summary>Pause between launches when several accounts are launched together.</summary>
    public int LaunchDelaySeconds { get; set; } = 5;

    /// <summary>Check every saved login (and load Robux) when Reprole starts.</summary>
    public bool CheckLoginsOnStartup { get; set; } = true;

    /// <summary>Games joined recently, newest first.</summary>
    public List<RecentPlace> RecentPlaces { get; set; } = new();
}

public sealed class RecentPlace
{
    /// <summary>What the user typed: a Place ID or a link.</summary>
    public string Input { get; set; } = "";

    public string Name { get; set; } = "";
}
