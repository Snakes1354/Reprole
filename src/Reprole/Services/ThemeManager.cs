using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Reprole.Services;

/// <summary>
/// Switches between the light, dark and glass themes, including the windows' title bars. Glass is
/// the light or dark theme (whichever Windows uses) with see-through backgrounds over Windows 11's
/// frosted "acrylic" window backdrop.
/// </summary>
public static class ThemeManager
{
    public static bool IsDark { get; private set; }

    /// <summary>True while the glass theme is on (and Windows supports it).</summary>
    public static bool IsGlass { get; private set; }

    /// <summary>Window backdrops need Windows 11 22H2 (build 22621) or later.</summary>
    public static bool GlassSupported => Environment.OSVersion.Version.Build >= 22621;

    /// <summary>Windows that currently have the glass backdrop, so turning it off only touches those.</summary>
    private static readonly HashSet<IntPtr> GlassWindows = new();

    /// <summary>Highlight colours to choose from. Blue is the themes' own colour.</summary>
    public static readonly (string Name, string Hex)[] Accents =
    {
        ("Blue", "#4C7DFF"), ("Purple", "#8B5CF6"), ("Green", "#16A34A"), ("Orange", "#EA580C"),
        ("Pink", "#DB2777"), ("Teal", "#0D9488"), ("Red", "#DC2626"),
    };

    /// <param name="setting">"System", "Light", "Dark" or "Glass".</param>
    /// <param name="accent">A name from <see cref="Accents"/>.</param>
    public static void Apply(string setting, string accent = "Blue")
    {
        IsDark = setting switch
        {
            "Dark" => true,
            "Light" => false,
            _ => SystemUsesDarkTheme()
        };
        IsGlass = setting == "Glass" && GlassSupported;

        var dictionaries = Application.Current.Resources.MergedDictionaries;
        var theme = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/Themes/{(IsDark ? "Dark" : "Light")}.xaml")
        };
        ApplyAccent(theme, accent);
        if (IsGlass) MakeSeeThrough(theme);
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

    /// <summary>
    /// Glass: the window background becomes clear so the frosted backdrop shows, and panels, inputs
    /// and buttons become partly see-through. Menus, drop-downs and tooltips (PopupBg) stay solid,
    /// because Windows doesn't blur behind them.
    /// </summary>
    private static void MakeSeeThrough(ResourceDictionary theme)
    {
        theme["WindowBg"] = Frozen(Colors.Transparent);
        foreach (var (key, alpha) in new (object Key, int Alpha)[]
        {
            ("Surface", 0x8C), ("Panel", 0x8C), (SystemColors.ControlBrushKey, 0x8C),
            ("InputBg", 0xB3), ("ButtonBg", 0xB3), ("AvatarBg", 0xB3), (SystemColors.WindowBrushKey, 0xB3),
            ("HoverBg", 0xA6), ("ButtonHover", 0xCC),
            ("SelectionBg", 0xCC), (SystemColors.HighlightBrushKey, 0xCC), (SystemColors.InactiveSelectionHighlightBrushKey, 0xCC),
        })
        {
            if (theme[key] is SolidColorBrush brush)
                theme[key] = Frozen(Color.FromArgb((byte)alpha, brush.Color.R, brush.Color.G, brush.Color.B));
        }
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
        ApplyBackdrop(window, hwnd);
    }

    /// <summary>Turns the frosted glass backdrop on or off for one window.</summary>
    private static void ApplyBackdrop(Window window, IntPtr hwnd)
    {
        if (window.AllowsTransparency) return; // overlays like name tags draw their own background
        var glass = IsGlass;
        if (!glass && !GlassWindows.Contains(hwnd)) return; // never had it: leave the window alone
        try
        {
            var source = HwndSource.FromHwnd(hwnd);
            if (source?.CompositionTarget == null) return;

            // The backdrop shows through wherever WPF draws nothing, so the window's own
            // background must be clear and its frame extended over the whole window.
            source.CompositionTarget.BackgroundColor = glass ? Colors.Transparent : SystemColors.WindowColor;
            var margins = glass ? new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 } : new Margins();
            DwmExtendFrameIntoClientArea(hwnd, ref margins);
            var backdrop = glass ? DWMSBT_TRANSIENTWINDOW : DWMSBT_NONE;
            DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));

            if (glass)
            {
                if (GlassWindows.Add(hwnd)) window.Closed += (_, _) => GlassWindows.Remove(hwnd);
            }
            else GlassWindows.Remove(hwnd);
        }
        catch (Exception) { } // the window keeps the theme's colours, just without the blur
    }

    private static bool SystemUsesDarkTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
    }

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int DWMSBT_NONE = 1;
    private const int DWMSBT_TRANSIENTWINDOW = 3; // acrylic: the frosted, see-through look

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
