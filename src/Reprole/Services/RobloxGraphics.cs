using System.Text.RegularExpressions;
using Reprole.Models;

namespace Reprole.Services;

/// <summary>
/// What a client should launch with: lowest graphics, a graphics level (1-10, 0 = don't change)
/// and/or a frame rate cap.
/// </summary>
public sealed record GraphicsProfile(bool Low, int FpsCap, int Level = 0)
{
    public static readonly GraphicsProfile Normal = new(false, 0);
    public bool IsNormal => !Low && FpsCap <= 0 && Level <= 0;

    /// <summary>The graphics level written to Roblox's settings (0 = keep the user's own).</summary>
    public int QualityLevel => Low ? 1 : Level is >= 1 and <= 10 ? Level : 0;

    public static GraphicsProfile For(Account account, AppSettings settings) =>
        account.LowGraphics ? new(true, settings.AltFpsCap) : new(false, account.FpsCap, account.GraphicsLevel);

    public override string ToString() =>
        IsNormal ? "normal graphics" : string.Join(", ",
            new[] { Low ? "low graphics" : null, !Low && QualityLevel > 0 ? $"graphics level {QualityLevel}" : null,
                    FpsCap > 0 ? $"{FpsCap} FPS" : null }.Where(x => x != null));
}

/// <summary>
/// Per-account graphics ("low graphics for alts" and frame rate caps). Roblox keeps its graphics
/// settings in one file shared by every client (%LOCALAPPDATA%\Roblox\GlobalBasicSettings_NN.xml)
/// and reads it when a client starts. Just before a client launches, Reprole writes that account's
/// settings into the file; afterwards it puts the user's own settings back.
/// </summary>
public static class RobloxGraphics
{
    private static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox");

    // name -> XML element type in the settings file
    private static readonly (string Name, string Type)[] Keys =
    {
        ("SavedQualityLevel", "token"),
        ("GraphicsQualityLevel", "int"),
        ("FramerateCap", "int"),
    };

    private static readonly object Gate = new();

    /// <summary>Frame rate caps Reprole gives accounts, so a client writing one back isn't taken as your own setting.</summary>
    public static HashSet<int> ReproleCaps { get; set; } = new();

    /// <summary>Graphics levels Reprole gives accounts, for the same reason.</summary>
    public static HashSet<int> ReproleLevels { get; set; } = new();

    public static string? FindSettingsFile()
    {
        try
        {
            if (!Directory.Exists(Folder)) return null;
            return Directory.GetFiles(Folder, "GlobalBasicSettings_*.xml")
                .Where(f => !Path.GetFileName(f).Contains("Studio", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
        }
        catch (Exception) { return null; }
    }

    /// <summary>Writes the settings for the client about to launch. Returns an error message, or null.</summary>
    public static string? Prepare(GraphicsProfile profile, AppSettings settings)
    {
        lock (Gate)
        {
            var file = FindSettingsFile();
            if (file == null) return profile.IsNormal ? null : "Roblox's settings file wasn't found (open Roblox once first).";
            try
            {
                var text = File.ReadAllText(file);
                Remember(text, settings);

                Dictionary<string, string> values;
                if (profile.IsNormal)
                {
                    if (settings.NormalGraphics == null || settings.LastWrittenGraphics == null && !IsLow(text)) return null;
                    values = settings.NormalGraphics;
                }
                else
                {
                    // Start from the user's own settings, then change what this account needs.
                    values = new Dictionary<string, string>(settings.NormalGraphics ?? new());
                    if (profile.QualityLevel > 0)
                    {
                        // Both settings use the same 1-10 scale (low graphics writes 1 to both).
                        // A manual level also turns off Roblox's "Automatic" graphics.
                        values["SavedQualityLevel"] = profile.QualityLevel.ToString();
                        values["GraphicsQualityLevel"] = profile.QualityLevel.ToString();
                    }
                    if (profile.FpsCap > 0) values["FramerateCap"] = profile.FpsCap.ToString();
                }

                var updated = Apply(text, values);
                if (updated != text)
                {
                    if (File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly))
                        return "Roblox's settings file is read-only, so graphics can't be changed.";
                    File.WriteAllText(file, updated);
                }
                settings.LastWrittenGraphics = profile.IsNormal ? null : values;
                Storage.SaveSettings(settings);
                return null;
            }
            catch (Exception ex)
            {
                return $"Couldn't change Roblox's graphics settings: {ex.Message}";
            }
        }
    }

    /// <summary>Puts the user's own graphics settings back if Reprole changed them.</summary>
    public static void RestoreNormal(AppSettings settings) => Prepare(GraphicsProfile.Normal, settings);

    /// <summary>Saves the user's own settings, unless the file has settings Reprole wrote.</summary>
    private static void Remember(string text, AppSettings settings)
    {
        if (IsLow(text)) return;
        var current = Keys.Select(k => (k.Name, Value: Read(text, k.Name, k.Type)))
            .Where(k => k.Value != null)
            .ToDictionary(k => k.Name, k => k.Value!);
        if (current.Count == 0) return;

        static bool Same(IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b) =>
            a.Where(kv => b.ContainsKey(kv.Key)).All(kv => b[kv.Key] == kv.Value);

        if (settings.LastWrittenGraphics != null && Same(current, settings.LastWrittenGraphics)) return; // still Reprole's

        // A client Reprole launched with a frame rate cap or graphics level wrote it back when it
        // closed: still Reprole's.
        if (settings.NormalGraphics is { } normal && WrittenByReprole(current, normal))
        {
            settings.LastWrittenGraphics = current;
            return;
        }
        if (settings.NormalGraphics != null && settings.LastWrittenGraphics == null &&
            settings.NormalGraphics.Count == current.Count && Same(current, settings.NormalGraphics)) return; // unchanged

        settings.NormalGraphics = current;
        settings.LastWrittenGraphics = null;
        Storage.SaveSettings(settings);
    }

    /// <summary>
    /// True when the file differs from the user's own settings only in values Reprole gives
    /// accounts (a frame rate cap, or a graphics level written to both quality settings).
    /// </summary>
    private static bool WrittenByReprole(IReadOnlyDictionary<string, string> current, IReadOnlyDictionary<string, string> normal)
    {
        var changed = current.Where(kv => normal.GetValueOrDefault(kv.Key) != kv.Value).ToList();
        if (changed.Count == 0) return false;

        // The level counts as Reprole's only when the saved level itself changed to one Reprole uses.
        var levelIsOurs = changed.Any(kv => kv.Key == "SavedQualityLevel" &&
                                            int.TryParse(kv.Value, out var level) && ReproleLevels.Contains(level));
        foreach (var (name, value) in changed)
        {
            var ours = name switch
            {
                "FramerateCap" => int.TryParse(value, out var cap) && ReproleCaps.Contains(cap),
                "SavedQualityLevel" or "GraphicsQualityLevel" => levelIsOurs,
                _ => false,
            };
            if (!ours) return false;
        }
        return true;
    }

    private static bool IsLow(string text) =>
        Read(text, "SavedQualityLevel", "token") == "1" && Read(text, "GraphicsQualityLevel", "int") is null or "1";

    private static string? Read(string text, string name, string type)
    {
        var m = Regex.Match(text, $"<{type} name=\"{name}\">(-?\\d+)</{type}>");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>Changes only settings that are already in the file.</summary>
    private static string Apply(string text, IReadOnlyDictionary<string, string> values)
    {
        foreach (var (name, type) in Keys)
        {
            if (!values.TryGetValue(name, out var value)) continue;
            text = Regex.Replace(text, $"(<{type} name=\"{name}\">)-?\\d+(</{type}>)", m => m.Groups[1].Value + value + m.Groups[2].Value);
        }
        return text;
    }
}
