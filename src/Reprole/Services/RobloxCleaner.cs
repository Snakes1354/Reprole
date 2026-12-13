namespace Reprole.Services;

/// <summary>
/// Finds and deletes files Roblox leaves behind: old log files (every client writes its own, so
/// they pile up fast with several accounts), leftover update downloads and the web cache.
/// Nothing Roblox needs to run is touched: it makes them again when needed.
/// </summary>
public static class RobloxCleaner
{
    public sealed record Group(string Name, string Description, List<FileInfo> Files, bool NeedsRobloxClosed)
    {
        public long Bytes => Files.Sum(f => f.Length);
    }

    private static readonly string LocalRoblox =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox");

    /// <summary>Don't follow links out of these folders, and skip what can't be read.</summary>
    private static readonly EnumerationOptions Walk = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
    };

    /// <summary>Looks for files that can go. Doesn't delete anything.</summary>
    public static List<Group> Scan()
    {
        var dayAgo = DateTime.Now.AddDays(-1);
        return new List<Group>
        {
            // Logs still being written are newer than a day, so they're left alone.
            new("Old log files", "Roblox's log files older than a day",
                Files(Path.Combine(LocalRoblox, "logs")).Where(f => f.LastWriteTime < dayAgo).ToList(), false),
            new("Update downloads", "files left over from Roblox updates",
                Files(Path.Combine(LocalRoblox, "Downloads")), true),
            new("Web cache", "pictures and other game files Roblox downloads again when needed",
                Files(Path.Combine(Path.GetTempPath(), "Roblox")), true),
        };
    }

    private static List<FileInfo> Files(string folder)
    {
        try
        {
            return Directory.Exists(folder) ? new DirectoryInfo(folder).EnumerateFiles("*", Walk).ToList() : new();
        }
        catch (Exception)
        {
            return new();
        }
    }

    /// <summary>Deletes the files. Returns how many were deleted, the space freed, and how many were in use.</summary>
    public static (int Deleted, long Freed, int Skipped) Clean(IEnumerable<Group> groups)
    {
        int deleted = 0, skipped = 0;
        long freed = 0;
        foreach (var file in groups.SelectMany(g => g.Files))
        {
            try
            {
                var size = file.Length;
                file.Delete();
                deleted++;
                freed += size;
            }
            catch (Exception)
            {
                skipped++; // in use or already gone
            }
        }
        return (deleted, freed, skipped);
    }

    public static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0} MB",
        >= 1L << 10 => $"{bytes / (double)(1L << 10):0} KB",
        _ => $"{bytes} bytes"
    };
}
