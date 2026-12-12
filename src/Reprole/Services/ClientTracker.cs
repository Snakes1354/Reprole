using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;
using Reprole.Models;

namespace Reprole.Services;

/// <summary>A Roblox client that Reprole launched, and the account it belongs to.</summary>
public sealed class TrackedClient : IDisposable
{
    public required int Pid { get; init; }
    public required Account Account { get; init; }
    public JoinTarget? Target { get; init; }

    /// <summary>Kept open so the exit code can be read after the process ends.</summary>
    public SafeProcessHandle? Handle { get; init; }

    /// <summary>Set when Reprole closes the client on purpose, so it isn't treated as a crash.</summary>
    public bool CloseRequested { get; set; }

    public void Dispose() => Handle?.Dispose();
}

/// <summary>
/// Matches Roblox processes to the accounts that launched them. Each launch carries a unique
/// browser tracker ID, which shows up in the new process's command line. If the command line
/// can't be read, the oldest pending launch is used instead.
/// </summary>
public sealed partial class ClientTracker : IDisposable
{
    private sealed record PendingLaunch(Account Account, long TrackerId, JoinTarget? Target, DateTime At);

    private static readonly TimeSpan PendingTimeout = TimeSpan.FromMinutes(2);

    private readonly List<PendingLaunch> _pending = new();
    private readonly Dictionary<int, TrackedClient> _clients = new();
    private readonly HashSet<int> _unmatched = new();

    /// <summary>Raised when a tracked client exits, with its exit code.</summary>
    public event Action<TrackedClient, uint>? ClientExited;

    /// <summary>Raised when a new client is matched to its account.</summary>
    public event Action<TrackedClient>? ClientStarted;

    public IEnumerable<TrackedClient> Clients => _clients.Values;

    public TrackedClient? FindByAccount(Account account) =>
        _clients.Values.FirstOrDefault(c => c.Account == account);

    public void RegisterLaunch(Account account, long trackerId, JoinTarget? target) =>
        _pending.Add(new PendingLaunch(account, trackerId, target, DateTime.UtcNow));

    [GeneratedRegex(@"browsertrackerid:(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex TrackerIdRegex();

    public void Tick(Process[] processes, bool nameWindows)
    {
        var alive = processes.Select(p => p.Id).ToHashSet();

        // Clients that have exited.
        foreach (var client in _clients.Values.Where(c => !alive.Contains(c.Pid)).ToList())
        {
            uint code = 0;
            if (client.Handle is { IsInvalid: false } h) Native.GetExitCodeProcess(h, out code);
            _clients.Remove(client.Pid);
            ClientExited?.Invoke(client, code);
            client.Dispose();
        }

        _unmatched.IntersectWith(alive);
        _pending.RemoveAll(p => DateTime.UtcNow - p.At > PendingTimeout);

        // New clients.
        foreach (var p in processes)
        {
            if (_clients.ContainsKey(p.Id) || _unmatched.Contains(p.Id)) continue;
            if (_pending.Count == 0) { _unmatched.Add(p.Id); continue; }

            PendingLaunch? match = null;
            var commandLine = Native.GetCommandLine(p.Id);
            var m = commandLine == null ? null : TrackerIdRegex().Match(commandLine);
            if (m is { Success: true } && long.TryParse(m.Groups[1].Value, out var trackerId))
                match = _pending.FirstOrDefault(x => x.TrackerId == trackerId); // null: launched from elsewhere
            else
                match = _pending[0];

            if (match == null) { _unmatched.Add(p.Id); continue; }

            _pending.Remove(match);
            var client = new TrackedClient
            {
                Pid = p.Id,
                Account = match.Account,
                Target = match.Target,
                Handle = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION | Native.SYNCHRONIZE, false, p.Id)
            };
            _clients[p.Id] = client;
            ClientStarted?.Invoke(client);
        }

        // Name each window after its account.
        if (nameWindows)
        {
            foreach (var client in _clients.Values)
            {
                var hwnd = Native.FindMainWindow(client.Pid);
                if (hwnd == IntPtr.Zero) continue;
                var title = $"{client.Account.Label} - Roblox";
                if (Native.GetTitle(hwnd) != title) Native.SetTitle(hwnd, title);
            }
        }
    }

    /// <summary>Puts the window titles back to "Roblox" (used when the option is turned off).</summary>
    public void ResetTitles()
    {
        foreach (var client in _clients.Values)
        {
            var hwnd = Native.FindMainWindow(client.Pid);
            if (hwnd != IntPtr.Zero && Native.GetTitle(hwnd) != "Roblox") Native.SetTitle(hwnd, "Roblox");
        }
    }

    /// <summary>Closes the client on purpose (it won't be relaunched).</summary>
    public static void Close(TrackedClient client)
    {
        client.CloseRequested = true;
        try
        {
            using var p = Process.GetProcessById(client.Pid);
            p.Kill();
        }
        catch (Exception) { /* already gone */ }
    }

    public void MarkAllCloseRequested()
    {
        foreach (var c in _clients.Values) c.CloseRequested = true;
    }

    public void Dispose()
    {
        foreach (var c in _clients.Values) c.Dispose();
        _clients.Clear();
    }
}
