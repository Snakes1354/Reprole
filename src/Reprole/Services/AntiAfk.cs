using Reprole.Models;

namespace Reprole.Services;

/// <summary>
/// Roblox disconnects players after 20 minutes without input. Every few minutes this presses a
/// harmless key in each Roblox client you aren't using.
///
/// "Quiet" posts the key to the window without changing focus. "Reliable" briefly brings each
/// window to the front, presses the key with real input, and switches straight back; it waits
/// while you're typing.
/// </summary>
public sealed class AntiAfk
{
    private readonly AppSettings _settings;
    private DateTime _next;

    public AntiAfk(AppSettings settings)
    {
        _settings = settings;
        Reschedule();
    }

    /// <summary>True while a round is running (focus may move between windows).</summary>
    public bool IsBusy { get; private set; }

    /// <summary>When the last round of key presses finished (its input isn't you using the PC).</summary>
    public DateTime LastRunEnded { get; private set; } = DateTime.MinValue;

    public DateTime NextRun => _next;

    public void Reschedule() =>
        _next = DateTime.Now.AddMinutes(Math.Clamp(_settings.AntiAfkIntervalMinutes, 1, 19));

    private ushort Key => _settings.AntiAfkKey switch
    {
        "Right" => 0x27, // right arrow: turns the camera a little
        _ => 0x20        // space: jump
    };

    /// <summary>Call about once a second. Returns how many clients were nudged (0 if it wasn't time yet).</summary>
    public async Task<int> TickAsync(IReadOnlyCollection<int> pids, int activePid)
    {
        if (!_settings.AntiAfkEnabled || IsBusy || pids.Count == 0 || DateTime.Now < _next) return 0;

        var reliable = _settings.AntiAfkMethod == "Reliable";
        if (reliable && Native.IdleTime() < TimeSpan.FromSeconds(2))
        {
            _next = DateTime.Now.AddSeconds(5); // you're typing or moving the mouse: try again shortly
            return 0;
        }

        IsBusy = true;
        var nudged = 0;
        try
        {
            var foreground = Native.GetForegroundWindow();
            foreach (var pid in pids)
            {
                var hwnd = Native.FindMainWindow(pid);
                if (hwnd == IntPtr.Zero) continue;

                // Skip the client you're playing right now: you're giving it input already.
                if (pid == activePid && hwnd == foreground && Native.IdleTime() < TimeSpan.FromMinutes(1)) continue;

                if (reliable) await PressWithFocusAsync(hwnd);
                else await PressQuietAsync(hwnd);
                nudged++;
            }

            if (reliable && foreground != IntPtr.Zero && Native.GetForegroundWindow() != foreground)
                Native.ForceForeground(foreground);
        }
        finally
        {
            IsBusy = false;
            LastRunEnded = DateTime.Now;
            Reschedule();
        }
        return nudged;
    }

    private async Task PressQuietAsync(IntPtr hwnd)
    {
        Native.PostKey(hwnd, Key, down: true);
        await Task.Delay(80);
        Native.PostKey(hwnd, Key, down: false);
    }

    private async Task PressWithFocusAsync(IntPtr hwnd)
    {
        var minimized = Native.IsIconic(hwnd);
        if (minimized) Native.ShowWindowCmd(hwnd, 9); // SW_RESTORE
        Native.ForceForeground(hwnd);
        await Task.Delay(150);

        Native.SendKey(Key, down: true);
        await Task.Delay(80);
        Native.SendKey(Key, down: false);
        await Task.Delay(100);

        if (minimized) Native.ShowWindowCmd(hwnd, Native.SW_SHOWMINNOACTIVE);
    }
}
