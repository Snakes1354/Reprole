using System.Runtime.InteropServices;

namespace Reprole.Services;

/// <summary>
/// Removes Roblox's one-window lock from running clients.
///
/// Each Roblox client holds a named Windows object (an event called ROBLOX_singletonEvent). When a
/// new client starts and finds that object, it tells the old client to close. Closing that handle
/// inside every running client (what Process Explorer's "Close Handle" does) means the next client
/// doesn't find it, so the old one stays open. This works even for clients opened before Reprole.
/// </summary>
public static class SingletonCloser
{
    public sealed record Result(
        List<(int Pid, string Name)> Closed,
        List<(int Pid, string Error)> Failed,
        List<(int Pid, string Name)> RobloxObjects);

    private const int SystemExtendedHandleInformation = 64;
    private const int ObjectNameInformation = 1;
    private const int ObjectTypeInformation = 2;
    private const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);
    private const uint ProcessDupHandle = 0x0040;
    private const uint DuplicateCloseSource = 0x1;
    private const uint DuplicateSameAccess = 0x2;

    [StructLayout(LayoutKind.Sequential)]
    private struct HandleEntry
    {
        public IntPtr Object;
        public IntPtr UniqueProcessId;
        public IntPtr HandleValue;
        public uint GrantedAccess;
        public ushort CreatorBackTraceIndex;
        public ushort ObjectTypeIndex;
        public uint HandleAttributes;
        public uint Reserved;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int infoClass, IntPtr buffer, int length, out int returnLength);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryObject(IntPtr handle, int infoClass, IntPtr buffer, int length, out int returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DuplicateHandle(IntPtr sourceProcess, IntPtr sourceHandle, IntPtr targetProcess,
        out IntPtr targetHandle, uint access, bool inherit, uint options);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private static readonly object Gate = new();

    /// <summary>Type names by type index; the same for every process until Windows restarts.</summary>
    private static readonly Dictionary<ushort, string> TypeNames = new();

    /// <summary>Is this the lock? Matches ROBLOX_singletonEvent / ROBLOX_singletonMutex and renamed versions.</summary>
    public static bool IsSingletonName(string fullName)
    {
        var name = fullName[(fullName.LastIndexOf('\\') + 1)..];
        return name.Contains("singleton", StringComparison.OrdinalIgnoreCase) &&
               name.Contains("roblox", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Closes the lock in each of these processes. Safe to call often.</summary>
    public static Result Close(IReadOnlySet<int> pids)
    {
        var result = new Result(new(), new(), new());
        if (pids.Count == 0) return result;

        lock (Gate)
        {
            var buffer = QueryHandles(out var count);
            if (buffer == IntPtr.Zero)
            {
                foreach (var pid in pids) result.Failed.Add((pid, "couldn't list handles"));
                return result;
            }

            var processes = new Dictionary<int, IntPtr>();
            try
            {
                var entrySize = Marshal.SizeOf<HandleEntry>();
                var first = buffer + 2 * IntPtr.Size;
                var self = GetCurrentProcess();

                for (long i = 0; i < count; i++)
                {
                    var at = first + (int)(i * entrySize);
                    var pid = (int)Marshal.ReadIntPtr(at, IntPtr.Size); // UniqueProcessId
                    if (!pids.Contains(pid)) continue;
                    var entry = Marshal.PtrToStructure<HandleEntry>(at);

                    if (!processes.TryGetValue(pid, out var process))
                    {
                        process = OpenProcess(ProcessDupHandle, false, pid);
                        processes[pid] = process;
                        if (process == IntPtr.Zero)
                            result.Failed.Add((pid, $"couldn't open the client (Windows error {Marshal.GetLastWin32Error()})"));
                    }
                    if (process == IntPtr.Zero) continue;

                    // Only events, mutexes and semaphores can be the lock. (Asking other kinds of
                    // object for their name can hang, so check the type first.)
                    if (TypeNames.TryGetValue(entry.ObjectTypeIndex, out var type) && !IsSyncType(type)) continue;

                    if (!DuplicateHandle(process, entry.HandleValue, self, out var copy, 0, false, DuplicateSameAccess))
                        continue;
                    try
                    {
                        if (type == null)
                        {
                            type = QueryString(copy, ObjectTypeInformation) ?? "";
                            TypeNames[entry.ObjectTypeIndex] = type;
                            if (!IsSyncType(type)) continue;
                        }

                        var name = QueryString(copy, ObjectNameInformation);
                        if (string.IsNullOrEmpty(name)) continue;
                        if (name.Contains("roblox", StringComparison.OrdinalIgnoreCase))
                            result.RobloxObjects.Add((pid, $"{type} {name}"));
                        if (!IsSingletonName(name)) continue;
                    }
                    finally
                    {
                        CloseHandle(copy);
                    }

                    // Close the handle inside the Roblox client itself.
                    if (DuplicateHandle(process, entry.HandleValue, IntPtr.Zero, out _, 0, false, DuplicateCloseSource))
                        result.Closed.Add((pid, result.RobloxObjects[^1].Name));
                    else
                        result.Failed.Add((pid, $"couldn't close the lock (Windows error {Marshal.GetLastWin32Error()})"));
                }
            }
            finally
            {
                foreach (var p in processes.Values) if (p != IntPtr.Zero) CloseHandle(p);
                Marshal.FreeHGlobal(buffer);
            }
        }
        return result;
    }

    private static bool IsSyncType(string type) => type is "Event" or "Mutant" or "Semaphore";

    /// <summary>Every open handle on the system. The caller frees the buffer.</summary>
    private static IntPtr QueryHandles(out long count)
    {
        count = 0;
        var size = 4 * 1024 * 1024;
        while (size <= 512 * 1024 * 1024)
        {
            var buffer = Marshal.AllocHGlobal(size);
            var status = NtQuerySystemInformation(SystemExtendedHandleInformation, buffer, size, out var needed);
            if (status == 0)
            {
                count = (long)Marshal.ReadIntPtr(buffer);
                return buffer;
            }
            Marshal.FreeHGlobal(buffer);
            if (status != StatusInfoLengthMismatch) return IntPtr.Zero;
            size = Math.Max(size * 2, needed + 1024 * 1024);
        }
        return IntPtr.Zero;
    }

    /// <summary>Reads an object's name or type name (both start with a UNICODE_STRING).</summary>
    private static string? QueryString(IntPtr handle, int infoClass)
    {
        const int size = 4096;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (NtQueryObject(handle, infoClass, buffer, size, out _) != 0) return null;
            var length = (ushort)Marshal.ReadInt16(buffer);
            var text = Marshal.ReadIntPtr(buffer, IntPtr.Size);
            return length == 0 || text == IntPtr.Zero ? null : Marshal.PtrToStringUni(text, length / 2);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
