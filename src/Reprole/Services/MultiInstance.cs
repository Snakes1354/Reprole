using System.Diagnostics;

namespace Reprole.Services;

public enum MultiInstanceState
{
    /// <summary>Turned off by the user.</summary>
    Off,

    /// <summary>Reprole holds the lock: any number of clients can run.</summary>
    On,

    /// <summary>Turned on, but a Roblox client opened before Reprole holds the lock. Close Roblox to fix.</summary>
    Waiting
}

/// <summary>
/// Roblox allows one client at a time. When it starts, it creates named kernel objects:
/// an event called "ROBLOX_singletonEvent" (current versions) and a mutex called
/// "ROBLOX_singletonMutex" (older versions). If they already exist, a new client tells the
/// old one to close.
///
/// Reprole creates both names first, as mutexes. Roblox then can't create its event (the
/// name is taken by an object of a different type), so it skips the single-instance check,
/// and it can't take ownership of the mutex. Both must stay held while clients are opened, so
/// Reprole keeps them until it closes or multi-instance is turned off.
///
/// This only works if Reprole gets the names before any Roblox client is open.
/// </summary>
public static class MultiInstance
{
    private static readonly string[] Names = { "ROBLOX_singletonEvent", "ROBLOX_singletonMutex" };

    private static readonly List<(Mutex Mutex, bool Owned)> Held = new();
    private static bool _wanted;

    public static MultiInstanceState State =>
        !_wanted ? MultiInstanceState.Off
        : Held.Count == Names.Length ? MultiInstanceState.On
        : MultiInstanceState.Waiting;

    public static bool IsEnabled => State == MultiInstanceState.On;

    /// <summary>
    /// Turns multi-instance on. Returns true if it's working now; false if a Roblox client
    /// already holds the lock (it will keep retrying through <see cref="TryActivate"/>).
    /// </summary>
    public static bool Enable()
    {
        _wanted = true;
        return TryActivate();
    }

    /// <summary>Takes the lock if it's wanted and not held yet. Cheap to call often.</summary>
    public static bool TryActivate()
    {
        if (!_wanted) return false;
        if (Held.Count == Names.Length) return true;

        var taken = new List<(Mutex, bool)>();
        foreach (var name in Names)
        {
            try
            {
                var m = new Mutex(initiallyOwned: true, name, out var createdNew);
                if (!createdNew)
                {
                    // Someone already made this mutex. If it's another multi-instance tool, it is
                    // already doing the job, and keeping a handle keeps the name taken even if
                    // that tool closes. Try to own it too (works if it was abandoned).
                    var owned = false;
                    try { owned = m.WaitOne(0); }
                    catch (AbandonedMutexException) { owned = true; }
                    taken.Add((m, owned));
                }
                else
                {
                    taken.Add((m, true));
                }
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                // The name is a Roblox event: a client opened before Reprole is running.
                Release(taken);
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                Release(taken);
                return false;
            }
        }

        Held.AddRange(taken);
        return true;
    }

    public static void Disable()
    {
        _wanted = false;
        Release(Held);
        Held.Clear();
    }

    private static void Release(List<(Mutex Mutex, bool Owned)> handles)
    {
        foreach (var (m, owned) in handles)
        {
            if (owned)
            {
                try { m.ReleaseMutex(); } catch (ApplicationException) { }
            }
            m.Dispose();
        }
    }

    public static Process[] RunningClients() => Process.GetProcessesByName("RobloxPlayerBeta");
}
