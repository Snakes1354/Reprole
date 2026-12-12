using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Reprole.Models;

namespace Reprole.Services;

/// <summary>
/// Keeps the Roblox client you're using fast by turning the others down, using standard Windows
/// process controls only: CPU priority, efficiency mode (EcoQoS), working-set trimming and an
/// optional CPU limit through a job object. Roblox itself is never modified.
///
/// The "active" client is the Roblox window you last clicked on. Background clients are only
/// throttled while two or more clients are running.
/// </summary>
public sealed class PerformanceManager : IDisposable
{
    private const string ProcessName = "RobloxPlayerBeta";
    private static readonly TimeSpan TrimInterval = TimeSpan.FromSeconds(60);

    private readonly AppSettings _settings;
    private readonly Dictionary<int, ClientState> _clients = new();
    private int _activePid;
    private bool _dirty = true;

    public int ClientCount { get; private set; }
    public long TotalMemoryBytes { get; private set; }
    public int ThrottledCount { get; private set; }

    public PerformanceManager(AppSettings settings) => _settings = settings;

    /// <summary>Call after the performance settings change, so they are applied again.</summary>
    public void Invalidate() => _dirty = true;

    /// <summary>Call about once a second.</summary>
    public void Tick()
    {
        var processes = Process.GetProcessesByName(ProcessName);
        try
        {
            var foregroundPid = GetForegroundPid();
            if (processes.Any(p => p.Id == foregroundPid)) _activePid = foregroundPid;
            if (processes.All(p => p.Id != _activePid)) _activePid = 0;

            var optimize = _settings.OptimizeEnabled && processes.Length >= 2;
            long memory = 0;
            var throttled = 0;
            var alive = new HashSet<int>();

            foreach (var p in processes)
            {
                alive.Add(p.Id);
                if (!_clients.TryGetValue(p.Id, out var state))
                    _clients[p.Id] = state = new ClientState(p.Id);

                var mode = !_settings.OptimizeEnabled ? Mode.Default
                         : !optimize || p.Id == _activePid ? Mode.Active
                         : Mode.Background;
                if (mode == Mode.Background) throttled++;

                if (_dirty || state.Mode != mode) Apply(state, mode);

                if (mode == Mode.Background && _settings.TrimBackgroundMemory &&
                    DateTime.UtcNow - state.LastTrim > TrimInterval)
                {
                    Trim(state);
                }

                try { memory += p.WorkingSet64; } catch (InvalidOperationException) { }
            }

            foreach (var pid in _clients.Keys.Where(pid => !alive.Contains(pid)).ToList())
            {
                _clients[pid].Dispose();
                _clients.Remove(pid);
            }

            _dirty = false;
            ClientCount = processes.Length;
            TotalMemoryBytes = memory;
            ThrottledCount = throttled;
        }
        finally
        {
            foreach (var p in processes) p.Dispose();
        }
    }

    /// <summary>Puts every client back to normal (used when Reprole closes).</summary>
    public void Dispose()
    {
        foreach (var state in _clients.Values)
        {
            Apply(state, Mode.Default);
            state.Dispose();
        }
        _clients.Clear();
    }

    private enum Mode { Unset, Default, Active, Background }

    private void Apply(ClientState state, Mode mode)
    {
        using var h = OpenProcess(PROCESS_SET_INFORMATION | PROCESS_SET_QUOTA | PROCESS_TERMINATE |
                                  PROCESS_QUERY_LIMITED_INFORMATION, false, state.Pid);
        state.Mode = mode;
        if (h.IsInvalid) return;

        var bg = mode == Mode.Background;

        uint priority = mode switch
        {
            Mode.Background when _settings.LowerBackgroundPriority => BELOW_NORMAL_PRIORITY_CLASS,
            Mode.Active when _settings.BoostActiveClient => ABOVE_NORMAL_PRIORITY_CLASS,
            _ => NORMAL_PRIORITY_CLASS
        };
        SetPriorityClass(h, priority);

        // Efficiency mode: on for background clients, back to Windows' default otherwise.
        var throttle = new PowerThrottlingState
        {
            Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION,
            ControlMask = bg && _settings.BackgroundEfficiencyMode ? PROCESS_POWER_THROTTLING_EXECUTION_SPEED : 0,
            StateMask = bg && _settings.BackgroundEfficiencyMode ? PROCESS_POWER_THROTTLING_EXECUTION_SPEED : 0
        };
        SetProcessInformation(h, ProcessPowerThrottling, ref throttle, (uint)Marshal.SizeOf<PowerThrottlingState>());

        // CPU limit through a job object (a process can't leave a job, so it's switched off instead).
        var limit = bg ? Math.Clamp(_settings.BackgroundCpuLimitPercent, 0, 100) : 0;
        if (limit > 0 && state.Job == IntPtr.Zero && !state.JobFailed)
        {
            var job = CreateJobObject(IntPtr.Zero, null);
            if (job != IntPtr.Zero && AssignProcessToJobObject(job, h)) state.Job = job;
            else
            {
                if (job != IntPtr.Zero) CloseHandle(job);
                state.JobFailed = true;
            }
        }
        if (state.Job != IntPtr.Zero)
        {
            var rate = limit > 0
                ? new CpuRateControl { ControlFlags = JOB_OBJECT_CPU_RATE_CONTROL_ENABLE | JOB_OBJECT_CPU_RATE_CONTROL_HARD_CAP, CpuRate = (uint)(limit * 100) }
                : new CpuRateControl { ControlFlags = 0, CpuRate = 0 };
            SetInformationJobObject(state.Job, JobObjectCpuRateControlInformation, ref rate,
                (uint)Marshal.SizeOf<CpuRateControl>());
        }
    }

    private static void Trim(ClientState state)
    {
        state.LastTrim = DateTime.UtcNow;
        using var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_SET_QUOTA, false, state.Pid);
        if (!h.IsInvalid) K32EmptyWorkingSet(h);
    }

    private static int GetForegroundPid()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return 0;
        GetWindowThreadProcessId(hwnd, out var pid);
        return (int)pid;
    }

    private sealed class ClientState(int pid) : IDisposable
    {
        public int Pid { get; } = pid;
        public Mode Mode { get; set; } = Mode.Unset;
        public DateTime LastTrim { get; set; } = DateTime.UtcNow;
        public IntPtr Job { get; set; }
        public bool JobFailed { get; set; }

        public void Dispose()
        {
            if (Job != IntPtr.Zero) CloseHandle(Job);
            Job = IntPtr.Zero;
        }
    }

    // ----- Win32 -----

    private const uint PROCESS_TERMINATE = 0x0001;
    private const uint PROCESS_SET_QUOTA = 0x0100;
    private const uint PROCESS_SET_INFORMATION = 0x0200;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    private const uint NORMAL_PRIORITY_CLASS = 0x0020;
    private const uint BELOW_NORMAL_PRIORITY_CLASS = 0x4000;
    private const uint ABOVE_NORMAL_PRIORITY_CLASS = 0x8000;

    private const int ProcessPowerThrottling = 4;
    private const uint PROCESS_POWER_THROTTLING_CURRENT_VERSION = 1;
    private const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 0x1;

    private const int JobObjectCpuRateControlInformation = 15;
    private const uint JOB_OBJECT_CPU_RATE_CONTROL_ENABLE = 0x1;
    private const uint JOB_OBJECT_CPU_RATE_CONTROL_HARD_CAP = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CpuRateControl
    {
        public uint ControlFlags;
        public uint CpuRate; // 1/100ths of a percent of total CPU
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetPriorityClass(SafeProcessHandle process, uint priorityClass);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(SafeProcessHandle process, int infoClass,
        ref PowerThrottlingState info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool K32EmptyWorkingSet(SafeProcessHandle process);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateJobObject(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr job, SafeProcessHandle process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref CpuRateControl info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
}
