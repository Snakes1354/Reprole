using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Reprole.Services;

/// <summary>
/// Keeps account headshots in %LOCALAPPDATA%\Reprole\Avatars, so they show straight away when
/// Reprole starts (and when Roblox's image servers are slow), and only downloads changed ones.
/// </summary>
public static class AvatarCache
{
    private static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Reprole", "Avatars");

    /// <summary>The last saved picture for an account, or null.</summary>
    public static ImageSource? LoadCached(long userId)
    {
        try
        {
            if (!Directory.Exists(Folder)) return null;
            var newest = new DirectoryInfo(Folder).GetFiles($"{userId}_*.png")
                .OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            return newest == null ? null : Decode(File.ReadAllBytes(newest.FullName));
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// The picture at <paramref name="url"/>: from the cache if this exact picture was saved before,
    /// otherwise downloaded and saved (older pictures of the account are deleted). Null if it fails.
    /// </summary>
    public static async Task<ImageSource?> GetAsync(long userId, string url)
    {
        try
        {
            // Roblox puts a hash of the picture in the URL, so a new URL means a changed avatar.
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..16].ToLowerInvariant();
            var path = Path.Combine(Folder, $"{userId}_{hash}.png");
            if (File.Exists(path)) return Decode(await File.ReadAllBytesAsync(path));

            var bytes = await RobloxApi.DownloadImageAsync(url);
            if (bytes == null) return null;
            var image = Decode(bytes); // throws if it isn't a picture, so nothing bad is saved
            if (image == null) return null;

            Directory.CreateDirectory(Folder);
            var tmp = path + ".tmp";
            await File.WriteAllBytesAsync(tmp, bytes);
            File.Move(tmp, path, overwrite: true);
            foreach (var old in Directory.GetFiles(Folder, $"{userId}_*.png"))
                if (!old.Equals(path, StringComparison.OrdinalIgnoreCase))
                    try { File.Delete(old); } catch (IOException) { }
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Deletes saved pictures of accounts that are no longer in Reprole.</summary>
    public static void DeleteOthers(ICollection<long> keepUserIds)
    {
        try
        {
            if (!Directory.Exists(Folder)) return;
            foreach (var file in Directory.GetFiles(Folder, "*.png"))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                var cut = name.IndexOf('_');
                if (cut > 0 && long.TryParse(name[..cut], out var id) && !keepUserIds.Contains(id))
                    try { File.Delete(file); } catch (IOException) { }
            }
        }
        catch (Exception) { }
    }

    private static ImageSource? Decode(byte[] bytes)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad; // read it all now, so no file or stream stays open
        image.StreamSource = new MemoryStream(bytes);
        image.EndInit();
        image.Freeze(); // can be used from any thread
        return image;
    }
}
