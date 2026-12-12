namespace Reprole.Models;

public sealed class AppSettings
{
    /// <summary>Hold Roblox's single-instance lock so several clients can run at once.</summary>
    public bool MultiInstanceEnabled { get; set; } = true;

    /// <summary>Pause between launches when several accounts are launched together.</summary>
    public int LaunchDelaySeconds { get; set; } = 5;
}
