using System.Collections.ObjectModel;
using System.Windows;
using Reprole.Models;

namespace Reprole.Services;

public enum ActivityType { Info, Launch, Crash, Disconnect, Relaunch, LoginExpired, Error, Banned }

public sealed record ActivityEntry(DateTime Time, ActivityType Kind, string? Account, string Message)
{
    public string TimeText => Time.ToString(Time.Date == DateTime.Today ? "HH:mm:ss" : "MMM d HH:mm");

    public string KindText => Kind switch
    {
        ActivityType.Launch => "Launch",
        ActivityType.Crash => "Crash",
        ActivityType.Disconnect => "Disconnect",
        ActivityType.Relaunch => "Relaunch",
        ActivityType.LoginExpired => "Login expired",
        ActivityType.Banned => "Banned",
        ActivityType.Error => "Error",
        _ => "Info"
    };
}

/// <summary>
/// What happened and when: kept in memory for the Activity log window (newest first)
/// and appended to %APPDATA%\Reprole\activity.log.
/// </summary>
public static class ActivityLog
{
    private const int MaxEntries = 1000;
    private const long MaxFileBytes = 2 * 1024 * 1024;

    public static ObservableCollection<ActivityEntry> Entries { get; } = new();

    /// <summary>Raised for every new entry (used for Discord notifications).</summary>
    public static event Action<ActivityEntry>? Added;

    public static string FilePath => Path.Combine(Storage.Folder, "activity.log");

    public static void Add(ActivityType kind, string message, Account? account = null)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(() => Add(kind, message, account));
            return;
        }

        var entry = new ActivityEntry(DateTime.Now, kind, account?.Label, message);
        Entries.Insert(0, entry);
        while (Entries.Count > MaxEntries) Entries.RemoveAt(Entries.Count - 1);

        WriteToFile(entry);
        Added?.Invoke(entry);
    }

    public static void Clear() => Entries.Clear();

    private static void WriteToFile(ActivityEntry e)
    {
        try
        {
            Directory.CreateDirectory(Storage.Folder);
            var info = new FileInfo(FilePath);
            if (info.Exists && info.Length > MaxFileBytes)
                File.Move(FilePath, Path.Combine(Storage.Folder, "activity.old.log"), overwrite: true);

            var who = e.Account != null ? $" [{e.Account}]" : "";
            File.AppendAllText(FilePath, $"{e.Time:yyyy-MM-dd HH:mm:ss} {e.KindText,-13}{who} {e.Message}{Environment.NewLine}");
        }
        catch (IOException) { /* logging must never break the app */ }
        catch (UnauthorizedAccessException) { }
    }
}
