using System.Runtime.InteropServices;
using System.Text;

namespace Reprole.Services;

/// <summary>
/// Works out why a Roblox client crashed, from its exit code, the end of its log file and how
/// much memory the PC had left, and suggests what to do about it.
///
/// Only fixed descriptions are returned, never lines from the log, so nothing from the log ends
/// up in the activity log or in Discord messages.
/// </summary>
public static class CrashInfo
{
    public sealed record Explanation(string Reason, string Tip);

    /// <summary>How much of the end of the log to read.</summary>
    private const int TailBytes = 96 * 1024;

    private static readonly Explanation OutOfMemory = new(
        "the PC ran out of memory",
        "Run fewer clients at once, turn on Low graphics for alts, or turn on memory trimming in Settings → Performance.");

    private static readonly Explanation Graphics = new(
        "the graphics driver stopped responding",
        "Update your graphics driver, turn on Low graphics for alts, or run fewer clients at once.");

    private static readonly Explanation AntiCheat = new(
        "Roblox's anti-cheat closed it",
        "Close programs that hook into games (overlays, FPS unlockers, macro or injector tools) and try again.");

    private static readonly Explanation EndedOutside = new(
        "it was ended from outside (Task Manager or another program) or quit on an error",
        "If you didn't close it, check for a game booster or clean-up tool that ends background programs.");

    private static readonly Explanation WindowsClosing = new(
        "Windows closed it (signing out or shutting down)",
        "Nothing to fix.");

    private static readonly Explanation CouldNotStart = new(
        "Windows couldn't start another client",
        "Too many windows may be open: close some clients or other programs, then try again.");

    private static readonly Explanation Corrupt = new(
        "Roblox stopped itself after an internal error",
        "Try Clean Roblox files. If it keeps happening, reinstall Roblox.");

    private static readonly Explanation Internal = new(
        "Roblox hit an internal error",
        "Usually a one-off Roblox bug. If it keeps happening, update your graphics driver and turn off overlays (Discord, Steam, MSI Afterburner).");

    // Text in the log that points at a cause, most specific first.
    private static readonly (string[] Needles, Explanation Why)[] LogPatterns =
    {
        (new[] { "DXGI_ERROR_DEVICE_REMOVED", "DXGI_ERROR_DEVICE_HUNG", "DXGI_ERROR_DEVICE_RESET", "DEVICE_REMOVED",
                 "VK_ERROR_DEVICE_LOST", "GPU hang" }, Graphics),
        (new[] { "out of memory", "outofmemory", "bad_alloc", "failed to allocate", "allocation failed",
                 "E_OUTOFMEMORY", "not enough memory" }, OutOfMemory),
        (new[] { "unexpected client behavior", "unexpected client behaviour" }, AntiCheat),
    };

    /// <summary>Explains a crash, or returns null if the cause can't be told.</summary>
    public static Explanation? Explain(uint exitCode, string? logPath)
    {
        // An exact cause from the exit code first.
        switch (exitCode)
        {
            case 0x887A0005: // DXGI_ERROR_DEVICE_REMOVED
            case 0x887A0006: // DXGI_ERROR_DEVICE_HUNG
            case 0x887A0007: // DXGI_ERROR_DEVICE_RESET
            case 0x887A0020: // DXGI_ERROR_DRIVER_INTERNAL_ERROR
                return Graphics;
            case 0xC0000017: // STATUS_NO_MEMORY
            case 0xC000012D: // STATUS_COMMITMENT_LIMIT
            case 0xC000009A: // STATUS_INSUFFICIENT_RESOURCES
            case 0x8007000E: // E_OUTOFMEMORY
                return OutOfMemory;
            case 0xC000013A: // STATUS_CONTROL_C_EXIT
                return WindowsClosing;
            case 0xC0000142: // STATUS_DLL_INIT_FAILED (desktop heap full)
                return CouldNotStart;
            case 1:          // what TerminateProcess / Task Manager's "End task" leaves
                return EndedOutside;
        }

        // Then clues in the log (a driver crash often surfaces as a plain access violation).
        var fromLog = ExplainFromLog(logPath);
        if (fromLog != null) return fromLog;

        // Little memory left right now is a strong hint, whatever the code says.
        if (IsMemoryLow()) return OutOfMemory;

        return exitCode switch
        {
            0xC0000409 => Corrupt,   // STATUS_STACK_BUFFER_OVERRUN (fail-fast)
            0xC0000005 => Internal,  // STATUS_ACCESS_VIOLATION
            0xC00000FD => Internal,  // STATUS_STACK_OVERFLOW
            0xC000001D => Internal,  // STATUS_ILLEGAL_INSTRUCTION
            0x80000003 => Internal,  // STATUS_BREAKPOINT
            _ => null
        };
    }

    /// <summary>The activity log text for a crash.</summary>
    public static string Describe(uint exitCode, string? logPath)
    {
        var code = $"exit code 0x{exitCode:X}";
        var why = Explain(exitCode, logPath);
        return why == null
            ? $"Client crashed ({code})."
            : $"Client crashed: {why.Reason} ({code}). Tip: {why.Tip}";
    }

    internal static Explanation? ExplainFromLog(string? logPath)
    {
        var tail = ReadTail(logPath);
        if (tail == null) return null;
        foreach (var (needles, why) in LogPatterns)
            if (needles.Any(n => tail.Contains(n, StringComparison.OrdinalIgnoreCase)))
                return why;
        return null;
    }

    private static string? ReadTail(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var start = Math.Max(0, fs.Length - TailBytes);
            fs.Seek(start, SeekOrigin.Begin);
            var buffer = new byte[fs.Length - start];
            var read = 0;
            while (read < buffer.Length)
            {
                var n = fs.Read(buffer, read, buffer.Length - read);
                if (n == 0) break;
                read += n;
            }
            return Encoding.UTF8.GetString(buffer, 0, read);
        }
        catch (Exception)
        {
            return null; // missing, locked or unreadable: no clue from the log
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile,
                     ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);

    /// <summary>True when nearly all memory (including the page file) is in use.</summary>
    private static bool IsMemoryLow()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (!GlobalMemoryStatusEx(ref status) || status.ullTotalPageFile == 0) return false;
            return status.dwMemoryLoad >= 95 || status.ullAvailPageFile < status.ullTotalPageFile / 20;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
