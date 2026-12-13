using System.Text.RegularExpressions;
using Reprole.Models;

namespace Reprole.Services;

/// <summary>What a client should launch with: lowest graphics, and/or a frame rate cap.</summary>
public sealed record GraphicsProfile(bool Low, int FpsCap)
{
    public static readonly GraphicsProfile Normal = new(false, 0);
    public bool IsNormal => !Low && FpsCap <= 0;

    public static GraphicsProfile For(Account account, AppSettings settings) =>
        account.LowGraphics ? new(true, settings.AltFpsCap) : new(false, account.FpsCap);

    public override string ToString() =>
        IsNormal ? "normal graphics" : string.Join(", ",
            new[] { Low ? "low graphics" : null, FpsCap > 0 ? $"{FpsCap} FPS" : null }.Where(x => x != null));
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
                    if (profile.Low)
                    {
                        values["SavedQualityLevel"] = "1";
                        values["GraphicsQualityLevel"] = "1";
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

        // A client Reprole launched with a frame rate cap wrote it back when it closed: still Reprole's.
        if (settings.NormalGraphics is { } normal && current.TryGetValue("FramerateCap", out var cap) &&
            int.TryParse(cap, out var capValue) && ReproleCaps.Contains(capValue) &&
            normal.GetValueOrDefault("FramerateCap") != cap &&
            current.Where(kv => kv.Key != "FramerateCap").All(kv => normal.GetValueOrDefault(kv.Key) == kv.Value))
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
