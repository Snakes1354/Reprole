using System.Text.RegularExpressions;
using Reprole.Models;

namespace Reprole.Services;

/// <summary>
/// "Low graphics for alts". Roblox keeps its graphics settings in one file shared by every client
/// (%LOCALAPPDATA%\Roblox\GlobalBasicSettings_NN.xml) and reads it when a client starts. Just before
/// an alt launches, Reprole sets the lowest graphics quality (and an optional frame rate cap) in that
/// file; afterwards it puts the user's own settings back, so their normal clients aren't affected.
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

    /// <summary>The settings Reprole last wrote: true = low, false = normal, null = unknown.</summary>
    public static bool? LastApplied { get; private set; }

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

    /// <summary>Sets low or normal graphics for the client about to launch. Returns an error message, or null.</summary>
    public static string? Prepare(bool low, AppSettings settings)
    {
        lock (Gate)
        {
            var file = FindSettingsFile();
            if (file == null) return low ? "Roblox's settings file wasn't found (open Roblox once first)." : null;
            try
            {
                var text = File.ReadAllText(file);
                Remember(text, settings);

                string updated;
                if (low)
                {
                    var values = new Dictionary<string, string> { ["SavedQualityLevel"] = "1", ["GraphicsQualityLevel"] = "1" };
                    if (settings.AltFpsCap > 0) values["FramerateCap"] = settings.AltFpsCap.ToString();
                    updated = Apply(text, values);
                }
                else
                {
                    if (!IsLow(text) || settings.NormalGraphics == null) { LastApplied = false; return null; }
                    updated = Apply(text, settings.NormalGraphics);
                }

                if (updated != text)
                {
                    if (File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly))
                        return "Roblox's settings file is read-only, so graphics can't be changed.";
                    File.WriteAllText(file, updated);
                }
                LastApplied = low;
                return null;
            }
            catch (Exception ex)
            {
                return $"Couldn't change Roblox's graphics settings: {ex.Message}";
            }
        }
    }

    /// <summary>Puts the user's own graphics settings back if the file still has the low ones.</summary>
    public static void RestoreNormal(AppSettings settings) => Prepare(low: false, settings);

    /// <summary>Saves the user's own settings, unless the file currently has Reprole's low ones.</summary>
    private static void Remember(string text, AppSettings settings)
    {
        if (IsLow(text)) return;
        var current = Keys.Select(k => (k.Name, Value: Read(text, k.Name, k.Type)))
            .Where(k => k.Value != null)
            .ToDictionary(k => k.Name, k => k.Value!);
        if (current.Count == 0) return;
        if (settings.NormalGraphics != null && settings.NormalGraphics.Count == current.Count &&
            settings.NormalGraphics.All(kv => current.TryGetValue(kv.Key, out var v) && v == kv.Value)) return;
        settings.NormalGraphics = current;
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
