using Reprole.Models;

namespace Reprole.Services;

/// <summary>
/// Roblox disconnects players after 20 minutes without input. This keeps idle clients alive by
/// pressing a harmless key in them, but only when they need it:
///
/// - Each client has its own timer, which restarts whenever you use that client, so a client you
///   played in recently isn't touched.
/// - The exact time is a little random (between 75% and 100% of the interval), so the presses
///   don't look machine-timed.
/// - The window you're playing in right now is always skipped.
///
/// "Quiet" posts the key to the window without changing focus. "Reliable" briefly brings each
/// window to the front, presses the key with real input, and switches straight back; it waits
/// while you're typing.
/// </summary>
public sealed class AntiAfk
{
    /// <summary>A client you used within this time counts as "playing", so it's never nudged.</summary>
    private static readonly TimeSpan PlayingWindow = TimeSpan.FromMinutes(2);

    /// <summary>Clients due within this time are nudged in the same round (fewer window switches).</summary>
    private static readonly TimeSpan BatchWindow = TimeSpan.FromSeconds(60);

    private readonly AppSettings _settings;
    private readonly Dictionary<int, DateTime> _due = new();
    private readonly Random _random = new();
    private DateTime _retryAt = DateTime.MinValue;

    public AntiAfk(AppSettings settings) => _settings = settings;

    /// <summary>True while a round is running (focus may move between windows).</summary>
    public bool IsBusy { get; private set; }

    /// <summary>When the last round of key presses finished (its input isn't you using the PC).</summary>
    public DateTime LastRunEnded { get; private set; } = DateTime.MinValue;

    /// <summary>When the next client is due a key press (MaxValue if none).</summary>
    public DateTime NextRun => _due.Count == 0 ? DateTime.MaxValue : _due.Values.Min();

    /// <summary>
    /// Applies a changed interval (after the settings change). Timers only ever move earlier, so a
    /// client that's nearly due isn't left idle for longer.
    /// </summary>
    public void Reschedule()
    {
        foreach (var pid in _due.Keys.ToList())
        {
            var next = NextDue();
            if (next < _due[pid]) _due[pid] = next;
        }
    }

    private DateTime NextDue()
    {
        var minutes = Math.Clamp(_settings.AntiAfkIntervalMinutes, 1, 19);
        return DateTime.Now.AddMinutes(minutes * (0.75 + _random.NextDouble() * 0.25));
    }

    private ushort Key => _settings.AntiAfkKey switch
    {
        "Right" => 0x27, // right arrow: turns the camera a little
        _ => 0x20        // space: jump
    };

    /// <summary>
    /// Call about once a second with the running clients and the process that owns the foreground
    /// window. Returns how many clients were nudged (0 if none were due).
    /// </summary>
    public async Task<int> TickAsync(IReadOnlyCollection<int> pids, int foregroundPid)
    {
        if (IsBusy) return 0;

        // New clients start a fresh timer; closed ones are forgotten.
        foreach (var pid in pids)
            if (!_due.ContainsKey(pid)) _due[pid] = NextDue();
        foreach (var pid in _due.Keys.Where(pid => !pids.Contains(pid)).ToList())
            _due.Remove(pid);

        if (!_settings.AntiAfkEnabled || pids.Count == 0) return 0;

        // You're using this client right now (and the input isn't our own key press): its timer restarts.
        var idle = Native.IdleTime();
        if (pids.Contains(foregroundPid) && idle < TimeSpan.FromSeconds(3) &&
            DateTime.Now - LastRunEnded > TimeSpan.FromSeconds(3))
        {
            _due[foregroundPid] = NextDue();
        }

        var now = DateTime.Now;
        if (now < _retryAt || !_due.Values.Any(d => d <= now)) return 0;

        var reliable = _settings.AntiAfkMethod == "Reliable";
        if (reliable && idle < TimeSpan.FromSeconds(2))
        {
            _retryAt = now.AddSeconds(5); // you're typing or moving the mouse: try again shortly
            return 0;
        }

        // Everything due now or soon, minus the window you're playing in.
        var batch = _due.Where(kv => kv.Value <= now + BatchWindow).Select(kv => kv.Key).ToList();
        var playing = idle < PlayingWindow ? foregroundPid : 0;

        IsBusy = true;
        var nudged = 0;
        try
        {
            var foreground = Native.GetForegroundWindow();
            foreach (var pid in batch)
            {
                if (pid == playing)
                {
                    _due[pid] = NextDue(); // you're in it: no press needed
                    continue;
                }

                var hwnd = Native.FindMainWindow(pid);
                if (hwnd == IntPtr.Zero)
                {
                    _due[pid] = DateTime.Now.AddSeconds(30); // no window yet (still starting)
                    continue;
                }

                if (nudged > 0) await Task.Delay(_random.Next(150, 700)); // not all at the same instant
                if (reliable) await PressWithFocusAsync(hwnd);
                else await PressQuietAsync(hwnd);
                _due[pid] = NextDue();
                nudged++;
            }

            if (reliable && foreground != IntPtr.Zero && Native.GetForegroundWindow() != foreground)
                Native.ForceForeground(foreground);
        }
        finally
        {
            IsBusy = false;
            LastRunEnded = DateTime.Now;
        }
        return nudged;
    }

    private async Task PressQuietAsync(IntPtr hwnd)
    {
        Native.PostKey(hwnd, Key, down: true);
        await Task.Delay(_random.Next(60, 140));
        Native.PostKey(hwnd, Key, down: false);
    }

    private async Task PressWithFocusAsync(IntPtr hwnd)
    {
        var minimized = Native.IsIconic(hwnd);
        if (minimized) Native.ShowWindowCmd(hwnd, 9); // SW_RESTORE
        Native.ForceForeground(hwnd);
        await Task.Delay(150);

        Native.SendKey(Key, down: true);
        await Task.Delay(_random.Next(60, 140));
        Native.SendKey(Key, down: false);
        await Task.Delay(100);

        if (minimized) Native.ShowWindowCmd(hwnd, Native.SW_SHOWMINNOACTIVE);
    }
}
