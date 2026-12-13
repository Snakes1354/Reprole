using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Reprole.Services;

/// <summary>Switches between the light and dark themes, including the windows' title bars.</summary>
public static class ThemeManager
{
    public static bool IsDark { get; private set; }

    /// <summary>Highlight colours to choose from. Blue is the themes' own colour.</summary>
    public static readonly (string Name, string Hex)[] Accents =
    {
        ("Blue", "#4C7DFF"), ("Purple", "#8B5CF6"), ("Green", "#16A34A"), ("Orange", "#EA580C"),
        ("Pink", "#DB2777"), ("Teal", "#0D9488"), ("Red", "#DC2626"),
    };

    /// <param name="setting">"System", "Light" or "Dark".</param>
    /// <param name="accent">A name from <see cref="Accents"/>.</param>
    public static void Apply(string setting, string accent = "Blue")
    {
        IsDark = setting switch
        {
            "Dark" => true,
            "Light" => false,
            _ => SystemUsesDarkTheme()
        };

        var dictionaries = Application.Current.Resources.MergedDictionaries;
        var theme = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/Themes/{(IsDark ? "Dark" : "Light")}.xaml")
        };
        ApplyAccent(theme, accent);
        if (dictionaries.Count > 0) dictionaries[0] = theme;
        else dictionaries.Add(theme);

        foreach (Window w in Application.Current.Windows) ApplyTitleBar(w);
    }

    /// <summary>Replaces the theme's blue with the chosen colour (buttons, highlights and selection).</summary>
    private static void ApplyAccent(ResourceDictionary theme, string accent)
    {
        var hex = Accents.FirstOrDefault(a => a.Name == accent).Hex;
        if (hex == null || accent == "Blue") return; // the theme's own blue
        var color = (Color)ColorConverter.ConvertFromString(hex);
        var selection = IsDark ? Mix(color, Color.FromRgb(0x1C, 0x1F, 0x26), 0.35) : Mix(color, Colors.White, 0.18);

        theme["Accent"] = Frozen(color);
        theme["AccentHover"] = Frozen(Mix(color, Colors.Black, 0.85));
        theme["SelectionBg"] = Frozen(selection);
        theme[SystemColors.HighlightBrushKey] = Frozen(selection);
        theme[SystemColors.InactiveSelectionHighlightBrushKey] = Frozen(selection);
    }

    /// <summary>Mixes <paramref name="a"/> into <paramref name="b"/>: amount 1 is all a, 0 is all b.</summary>
    private static Color Mix(Color a, Color b, double amount) => Color.FromRgb(
        (byte)Math.Round(a.R * amount + b.R * (1 - amount)),
        (byte)Math.Round(a.G * amount + b.G * (1 - amount)),
        (byte)Math.Round(a.B * amount + b.B * (1 - amount)));

    private static SolidColorBrush Frozen(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }

    /// <summary>Makes the window's title bar dark or light to match (Windows 10 20H1+ and 11).</summary>
    public static void ApplyTitleBar(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        var value = IsDark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int));
    }

    private static bool SystemUsesDarkTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
    }

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
