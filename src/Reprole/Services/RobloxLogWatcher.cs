using System.Text;
using System.Text.RegularExpressions;

namespace Reprole.Services;

/// <summary>
/// Reads each Roblox client's log file (%LOCALAPPDATA%\Roblox\logs) to learn which game it's in
/// and to notice when it gets disconnected. A client stays open after a disconnect, showing an
/// error dialog, so this is the only way to tell from outside.
///
/// Each client writes its own log, created right after the client starts; logs are matched to
/// clients by creation time.
/// </summary>
public sealed partial class RobloxLogWatcher
{
    /// <summary>How long to wait after a disconnect line in case it was a teleport or the user leaving.</summary>
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(10);

    public static string LogFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "logs");

    private sealed class Watch
    {
        public required string Path { get; init; }
        public long Position { get; set; }
        public string Partial { get; set; } = "";
        public long PlaceId { get; set; }
        public string? JobId { get; set; }
        public bool Leaving { get; set; }
        public DateTime? DisconnectedAt { get; set; }
        public string? Reason { get; set; }
        public bool Reported { get; set; }
    }

    private readonly Dictionary<int, Watch> _watches = new();
    private readonly Dictionary<int, string> _ended = new(); // pid -> log of clients that just closed

    /// <summary>
    /// The log file of a client (running or recently closed), or null if it was never found.
    /// Used to tell why a client crashed.
    /// </summary>
    public string? GetLogPath(int pid) =>
        _watches.TryGetValue(pid, out var w) ? w.Path : _ended.GetValueOrDefault(pid);

    /// <summary>Raised once per disconnect: pid, place ID (0 if unknown), reason text.</summary>
    public event Action<int, long, string>? Disconnected;

    /// <summary>The place a client last joined, from its log (0 if unknown).</summary>
    public long GetPlaceId(int pid) => _watches.TryGetValue(pid, out var w) ? w.PlaceId : 0;

    /// <summary>The server (JobId) this client is in right now, from its log; null if it isn't in one.</summary>
    public string? GetJobId(int pid) =>
        _watches.TryGetValue(pid, out var w) && w.PlaceId > 0 && !w.Leaving && w.DisconnectedAt == null ? w.JobId : null;

    /// <summary>
    /// Whether a client has got into a game (or was taken out of one on purpose) according to its
    /// log. Null if its log hasn't been found, so it can't be told.
    /// </summary>
    public bool? HasJoinedOrLeft(int pid) =>
        _watches.TryGetValue(pid, out var w) ? w.PlaceId > 0 || w.Leaving : null;

    [GeneratedRegex(@"! Joining game '([0-9a-fA-F\-]+)' place (\d+)")]
    private static partial Regex JoinRegex();

    [GeneratedRegex(@"Sending disconnect with reason:\s*(\d+)|Disconnection Notification\. Reason:\s*(\d+)|Lost connection with reason\s*:\s*(.+)|Connection lost - (.+)|Kicked by server|You have been kicked", RegexOptions.IgnoreCase)]
    private static partial Regex DisconnectRegex();

    [GeneratedRegex(@"leaveUGCGameInternal|returnToLuaApp|\[FLog::SingleSurfaceApp\] leave", RegexOptions.IgnoreCase)]
    private static partial Regex LeaveRegex();

    public void Tick(IReadOnlyCollection<(int Pid, DateTime StartTime)> clients)
    {
        var alive = clients.Select(c => c.Pid).ToHashSet();
        foreach (var pid in _watches.Keys.Where(p => !alive.Contains(p)).ToList())
        {
            if (_ended.Count >= 50) _ended.Clear();
            _ended[pid] = _watches[pid].Path;
            _watches.Remove(pid);
        }

        if (!Directory.Exists(LogFolder)) return;

        // Match new clients to their log files.
        var missing = clients.Where(c => !_watches.ContainsKey(c.Pid)).OrderBy(c => c.StartTime).ToList();
        if (missing.Count > 0)
        {
            var claimed = _watches.Values.Select(w => w.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var logs = new DirectoryInfo(LogFolder).GetFiles("*Player*.log")
                .Where(f => !claimed.Contains(f.FullName))
                .OrderBy(f => f.CreationTime)
                .ToList();

            foreach (var (pid, start) in missing)
            {
                var log = logs.FirstOrDefault(f => f.CreationTime >= start.AddSeconds(-5) &&
                                                   f.CreationTime <= start.AddMinutes(2));
                if (log == null) continue;
                logs.Remove(log);
                _watches[pid] = new Watch { Path = log.FullName };
            }
        }

        foreach (var (pid, watch) in _watches)
        {
            foreach (var line in ReadNewLines(watch)) Parse(watch, line);

            if (watch.DisconnectedAt is { } at && !watch.Reported && !watch.Leaving && DateTime.Now - at > Grace)
            {
                watch.Reported = true;
                Disconnected?.Invoke(pid, watch.PlaceId, watch.Reason ?? "Disconnected");
            }
        }
    }

    private static void Parse(Watch w, string line)
    {
        var join = JoinRegex().Match(line);
        if (join.Success)
        {
            w.JobId = join.Groups[1].Value;
            w.PlaceId = long.TryParse(join.Groups[2].Value, out var p) ? p : 0;
            w.Leaving = false;
            w.DisconnectedAt = null;
            w.Reported = false;
            return;
        }

        if (LeaveRegex().IsMatch(line))
        {
            w.Leaving = true;
            return;
        }

        var dc = DisconnectRegex().Match(line);
        if (dc.Success && w.PlaceId > 0 && w.DisconnectedAt == null && !w.Leaving)
        {
            w.DisconnectedAt = DateTime.Now;
            var detail = dc.Groups.Values.Skip(1).FirstOrDefault(g => g.Success)?.Value.Trim();
            w.Reason = detail switch
            {
                null or "" => dc.Value.Trim(),
                _ when int.TryParse(detail, out var code) => $"Disconnected (error {code})",
                _ => detail.Length > 120 ? detail[..120] : detail
            };
        }
    }

    private static List<string> ReadNewLines(Watch w)
    {
        var lines = new List<string>();
        try
        {
            using var fs = new FileStream(w.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length < w.Position) w.Position = 0; // file was replaced
            if (fs.Length == w.Position) return lines;
            fs.Seek(w.Position, SeekOrigin.Begin);
            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
            var text = w.Partial + reader.ReadToEnd();
            w.Position = fs.Length;

            var parts = text.Split('\n');
            w.Partial = parts[^1]; // incomplete last line
            for (var i = 0; i < parts.Length - 1; i++) lines.Add(parts[i].TrimEnd('\r'));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return lines;
    }
}
