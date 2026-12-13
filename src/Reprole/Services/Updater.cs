using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;

namespace Reprole.Services;

/// <summary>
/// Installs a new version of Reprole in place:
/// 1. downloads the new Reprole.exe next to the current one (as "Reprole.exe.new") and checks its SHA-256
///    against the fingerprint published with the release;
/// 2. renames the running exe to "Reprole.exe.old" (Windows allows renaming a running program) and
///    moves the new one into its place;
/// 3. starts the new version, which waits for this one to exit and then deletes the .old file.
/// Roblox clients keep running throughout.
/// </summary>
public static class Updater
{
    public const string UpdatedFromArg = "--updated-from";

    /// <summary>Added (with <see cref="UpdatedFromArg"/>) when Reprole restarts itself without updating.</summary>
    public const string RestartedArg = "--restarted";
    public const string UnlockPipeArg = "--unlock-pipe";
    public const string StartLockedArg = "--start-locked";

    /// <summary>The running Reprole.exe, or null when it can't update itself (e.g. run through dotnet.exe).</summary>
    public static string? ExePath
    {
        get
        {
            var path = Environment.ProcessPath;
            if (path == null || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
            if (Path.GetFileName(path).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase)) return null;
            return path;
        }
    }

    /// <summary>Deletes the previous version left behind by an update.</summary>
    public static void CleanUpOldVersion()
    {
        if (ExePath is not { } exe) return;
        foreach (var leftover in new[] { exe + ".old", exe + ".new" })
        {
            for (var i = 0; i < 10 && File.Exists(leftover); i++)
            {
                try { File.Delete(leftover); }
                catch (Exception) { Thread.Sleep(500); }
            }
        }
    }

    /// <summary>Downloads and verifies the new version. Returns the path of the downloaded file.</summary>
    public static async Task<string> DownloadAsync(UpdateInfo info, IProgress<double> progress)
    {
        var exe = ExePath ?? throw new InvalidOperationException("This copy of Reprole can't update itself.");
        if (info.ExeUrl == null) throw new InvalidOperationException("The new release has no Reprole.exe to download.");

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Reprole-updater");

        // The expected fingerprint: the .sha256 file published with the release, or GitHub's digest.
        string? expected = null;
        if (info.ShaUrl != null)
        {
            var text = (await http.GetStringAsync(info.ShaUrl)).Trim();
            expected = text.Split(' ', '\t', '\r', '\n')[0];
        }
        else if (info.Digest is { } d && d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            expected = d["sha256:".Length..];
        }
        if (expected is not { Length: 64 })
            throw new InvalidOperationException("The new release has no SHA-256 fingerprint, so it can't be checked. Download it manually.");

        var target = exe + ".new";
        try
        {
            using var res = await http.GetAsync(info.ExeUrl, HttpCompletionOption.ResponseHeadersRead);
            res.EnsureSuccessStatusCode();
            var total = res.Content.Headers.ContentLength ?? 0;

            await using var input = await res.Content.ReadAsStreamAsync();
            await using (var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[81920];
                long done = 0;
                int read;
                while ((read = await input.ReadAsync(buffer)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read));
                    sha.AppendData(buffer, 0, read);
                    done += read;
                    if (total > 0) progress.Report((double)done / total);
                }

                var actual = Convert.ToHexString(sha.GetHashAndReset());
                if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The downloaded file doesn't match the release's fingerprint, so it wasn't installed.");
            }
            return target;
        }
        catch (UnauthorizedAccessException)
        {
            TryDelete(target);
            throw new InvalidOperationException(
                $"Reprole can't write to {Path.GetDirectoryName(exe)}. Move Reprole.exe to a folder you own " +
                "(like Desktop or Documents), or download the update manually.");
        }
        catch
        {
            TryDelete(target);
            throw;
        }
    }

    /// <summary>Swaps in the downloaded version and starts it. The caller must then exit.</summary>
    /// <param name="locked">Reprole is locked: the new version starts locked too.</param>
    public static void InstallAndRestart(string downloaded, bool locked = false)
    {
        var exe = ExePath ?? throw new InvalidOperationException("This copy of Reprole can't update itself.");
        var old = exe + ".old";

        TryDelete(old);
        File.Move(exe, old);
        try
        {
            File.Move(downloaded, exe);
        }
        catch
        {
            File.Move(old, exe); // put the current version back
            throw;
        }

        StartNext(exe, locked, restarted: false);
    }

    /// <summary>Starts Reprole again (same version), for example after restoring a backup. The caller must then exit.</summary>
    public static void Restart(bool locked = false)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Reprole couldn't find its own program file.");
        StartNext(exe, locked, restarted: true);
    }

    /// <summary>
    /// Starts the next copy of Reprole, which waits for this one to close and takes over its Roblox
    /// clients, and hands it the unlocked master key.
    /// </summary>
    private static void StartNext(string exe, bool locked, bool restarted)
    {
        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            ArgumentList = { UpdatedFromArg, Environment.ProcessId.ToString() }
        };
        if (restarted) start.ArgumentList.Add(RestartedArg);
        if (locked) start.ArgumentList.Add(StartLockedArg);

        // With a master password, hand the unlocked key to the new version through a private pipe
        // (never written to disk), so an overnight update doesn't stop at the password prompt.
        var key = Storage.MasterKeyForHandoff;
        AnonymousPipeServerStream? pipe = null;
        if (key != null)
        {
            pipe = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
            start.ArgumentList.Add(UnlockPipeArg);
            start.ArgumentList.Add(pipe.GetClientHandleAsString());
        }

        try
        {
            Process.Start(start);
            if (pipe != null && key != null)
            {
                pipe.DisposeLocalCopyOfClientHandle();
                pipe.Write(key);
                pipe.Flush();
            }
        }
        finally
        {
            pipe?.Dispose();
            if (key != null) CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>Reads the key handed over by the previous version, if any (waits at most 5 seconds).</summary>
    public static byte[]? ReadHandedOverKey(string[] args)
    {
        var i = Array.IndexOf(args, UnlockPipeArg);
        if (i < 0 || i + 1 >= args.Length) return null;
        try
        {
            using var pipe = new AnonymousPipeClientStream(PipeDirection.In, args[i + 1]);
            var read = Task.Run(() =>
            {
                var key = new byte[32];
                var got = 0;
                while (got < key.Length)
                {
                    var n = pipe.Read(key, got, key.Length - got);
                    if (n == 0) return null;
                    got += n;
                }
                return key;
            });
            return read.Wait(TimeSpan.FromSeconds(5)) ? read.Result : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Deletes temporary browser profiles left by the login window (for example if Reprole closed
    /// while logging in), so no login data is left lying around.
    /// </summary>
    public static void DeleteOldLoginProfiles()
    {
        _ = Task.Run(() =>
        {
            var folders = new List<string>();
            try { folders.AddRange(Directory.GetDirectories(Path.GetTempPath(), "Reprole-login-*")); } catch (Exception) { }
            try
            {
                var dir = Views.LoginWindow.ProfilesFolder;
                if (Directory.Exists(dir)) folders.AddRange(Directory.GetDirectories(dir));
            }
            catch (Exception) { }
            foreach (var folder in folders)
            {
                try
                {
                    // Skip a login window that's open right now (its profile is in use).
                    if (DateTime.Now - Directory.GetLastWriteTime(folder) < TimeSpan.FromMinutes(30)) continue;
                    Directory.Delete(folder, recursive: true);
                }
                catch (Exception) { }
            }
        });
    }

    /// <summary>Called by the new version on startup: waits for the old one to finish closing.</summary>
    public static void WaitForPreviousVersion(string[] args)
    {
        var i = Array.IndexOf(args, UpdatedFromArg);
        if (i < 0 || i + 1 >= args.Length || !int.TryParse(args[i + 1], out var pid)) return;
        try
        {
            using var p = Process.GetProcessById(pid);
            p.WaitForExit(20_000);
        }
        catch (Exception) { /* already gone */ }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception) { }
    }
}
