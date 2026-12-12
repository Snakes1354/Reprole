using System.Diagnostics;

namespace Reprole.Services;

/// <summary>
/// Roblox allows one client at a time by creating a named mutex/event when it starts.
/// If Reprole creates and holds those objects first, every Roblox client can run side by side.
/// They must be held for as long as you want to open new clients, so Reprole keeps them
/// until it is closed or multi-instance is turned off.
/// </summary>
public static class MultiInstance
{
    private const string MutexName = "ROBLOX_singletonMutex";
    private const string EventName = "ROBLOX_singletonEvent";

    private static Mutex? _mutex;
    private static bool _ownsMutex;
    private static EventWaitHandle? _event;

    public static bool IsEnabled => _mutex != null;

    /// <summary>Returns false if a Roblox client already held the lock (close Roblox and retry).</summary>
    public static bool Enable()
    {
        if (IsEnabled) return true;

        _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        _ownsMutex = createdNew;
        if (!createdNew)
        {
            // Roblox already owns it. Release our handle so we don't pretend to work.
            _mutex.Dispose();
            _mutex = null;
            return false;
        }

        try { _event = new EventWaitHandle(false, EventResetMode.ManualReset, EventName); }
        catch (Exception) { _event = null; } // older clients don't use the event

        return true;
    }

    public static void Disable()
    {
        if (_mutex != null)
        {
            if (_ownsMutex)
            {
                try { _mutex.ReleaseMutex(); } catch (ApplicationException) { }
            }
            _mutex.Dispose();
            _mutex = null;
            _ownsMutex = false;
        }
        _event?.Dispose();
        _event = null;
    }

    public static Process[] RunningClients() => Process.GetProcessesByName("RobloxPlayerBeta");
}
