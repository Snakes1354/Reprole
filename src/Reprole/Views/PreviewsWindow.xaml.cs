using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Reprole.Models;
using Reprole.Services;

namespace Reprole.Views;

/// <summary>
/// Live pictures of every Roblox window opened from Reprole. Windows itself (DWM) draws them, so
/// they cost almost nothing. Click one to bring that client to the front.
/// </summary>
public partial class PreviewsWindow : Window
{
    /// <summary>One client's tile: where its picture goes, and the live thumbnail drawn there.</summary>
    private sealed class Cell
    {
        public required int Pid { get; init; }
        public required IntPtr Source { get; init; }
        public required Account Account { get; init; }
        public required Border Screen { get; init; }
        public required TextBlock Name { get; init; }
        public required TextBlock Note { get; init; }
        public required FrameworkElement Root { get; init; }
        public IntPtr Thumbnail { get; set; }
    }

    private readonly Func<IEnumerable<(int Pid, IntPtr Window, Account Account)>> _clients;
    private readonly Action<Account> _show;
    private readonly List<Cell> _cells = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private IntPtr _handle;
    private readonly Action<bool> _saveOnTop;
    private readonly bool _ready;

    /// <param name="clients">The open clients with their game windows, in list order.</param>
    /// <param name="show">Brings an account's client to the front.</param>
    /// <param name="onTop">Start above other windows.</param>
    /// <param name="saveOnTop">Remembers the Keep on top choice.</param>
    public PreviewsWindow(Func<IEnumerable<(int Pid, IntPtr Window, Account Account)>> clients, Action<Account> show,
        bool onTop, Action<bool> saveOnTop)
    {
        InitializeComponent();
        _clients = clients;
        _show = show;
        _saveOnTop = saveOnTop;
        OnTopBox.IsChecked = onTop;
        Topmost = onTop;
        _ready = true;
        SourceInitialized += (_, _) => _handle = new WindowInteropHelper(this).Handle;
        Loaded += (_, _) => { Refresh(); _timer.Start(); };
        _timer.Tick += (_, _) => Refresh();
        SizeChanged += (_, _) => Dispatcher.BeginInvoke(PlaceThumbnails, DispatcherPriority.Render);
        Closed += (_, _) =>
        {
            _timer.Stop();
            foreach (var c in _cells) Unregister(c);
            _cells.Clear();
        };
    }

    private void OnTopChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        Topmost = OnTopBox.IsChecked == true;
        _saveOnTop(Topmost);
    }

    /// <summary>Adds tiles for new clients, removes closed ones, and keeps the pictures in place.</summary>
    private void Refresh()
    {
        if (_handle == IntPtr.Zero) return;
        var clients = _clients().Where(c => c.Window != IntPtr.Zero && Native.IsWindow(c.Window)).ToList();
        var same = clients.Count == _cells.Count &&
                   clients.Zip(_cells).All(p => p.First.Pid == p.Second.Pid && p.First.Window == p.Second.Source);
        if (!same) Rebuild(clients);

        foreach (var c in _cells)
        {
            if (c.Name.Text != c.Account.Label) c.Name.Text = c.Account.Label;
            var minimized = Native.IsIconic(c.Source);
            c.Note.Text = minimized ? "Minimized. Click to show it." : "";
            c.Note.Visibility = minimized ? Visibility.Visible : Visibility.Collapsed;
        }
        PlaceThumbnails();
    }

    private void Rebuild(List<(int Pid, IntPtr Window, Account Account)> clients)
    {
        foreach (var c in _cells) Unregister(c);
        _cells.Clear();
        Cells.Children.Clear();
        EmptyText.Visibility = clients.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (clients.Count == 0) return;

        Cells.Columns = (int)Math.Ceiling(Math.Sqrt(clients.Count));
        foreach (var (pid, window, account) in clients)
        {
            var screen = new Border { Background = Brushes.Black, CornerRadius = new CornerRadius(4) };
            var note = new TextBlock
            {
                Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8)
            };
            screen.Child = note;
            var name = new TextBlock { FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 6, 2, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            var panel = new DockPanel();
            DockPanel.SetDock(name, Dock.Bottom);
            panel.Children.Add(name);
            panel.Children.Add(screen);
            var root = new Border
            {
                Padding = new Thickness(6), Margin = new Thickness(4), CornerRadius = new CornerRadius(6),
                Cursor = Cursors.Hand, Child = panel, Background = Brushes.Transparent,
                ToolTip = $"Click to switch to {account.Label}"
            };
            root.SetResourceReference(Border.BorderBrushProperty, "Border");
            root.BorderThickness = new Thickness(1);
            var target = account;
            root.MouseLeftButtonUp += (_, _) => _show(target);
            Cells.Children.Add(root);

            var cell = new Cell { Pid = pid, Source = window, Account = account, Screen = screen, Name = name, Note = note, Root = root };
            if (DwmRegisterThumbnail(_handle, window, out var thumb) == 0) cell.Thumbnail = thumb;
            _cells.Add(cell);
        }
        UpdateLayout();
    }

    /// <summary>Draws each live picture inside its tile, keeping the window's shape.</summary>
    private void PlaceThumbnails()
    {
        if (!IsLoaded) return;
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget == null) return;
        var toDevice = source.CompositionTarget.TransformToDevice;

        foreach (var c in _cells)
        {
            if (c.Thumbnail == IntPtr.Zero) continue;
            var minimized = Native.IsIconic(c.Source);
            var props = new DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = DWM_TNP_VISIBLE | DWM_TNP_SOURCECLIENTAREAONLY | DWM_TNP_RECTDESTINATION | DWM_TNP_OPACITY,
                fVisible = !minimized && c.Screen.ActualWidth > 1,
                fSourceClientAreaOnly = true,
                opacity = 255,
            };
            if (props.fVisible)
            {
                // The tile's area in this window, in pixels.
                var topLeft = toDevice.Transform(c.Screen.TransformToAncestor(this).Transform(new Point(0, 0)));
                var size = toDevice.Transform(new Point(c.Screen.ActualWidth, c.Screen.ActualHeight));
                double w = size.X, h = size.Y;

                // Fit the window's picture inside, keeping its shape.
                if (DwmQueryThumbnailSourceSize(c.Thumbnail, out var src) == 0 && src.cx > 0 && src.cy > 0)
                {
                    var scale = Math.Min(w / src.cx, h / src.cy);
                    var fw = src.cx * scale; var fh = src.cy * scale;
                    topLeft.X += (w - fw) / 2; topLeft.Y += (h - fh) / 2;
                    w = fw; h = fh;
                }
                props.rcDestination = new Native.RECT
                {
                    Left = (int)Math.Round(topLeft.X), Top = (int)Math.Round(topLeft.Y),
                    Right = (int)Math.Round(topLeft.X + w), Bottom = (int)Math.Round(topLeft.Y + h)
                };
            }
            DwmUpdateThumbnailProperties(c.Thumbnail, ref props);
        }
    }

    private static void Unregister(Cell c)
    {
        if (c.Thumbnail == IntPtr.Zero) return;
        DwmUnregisterThumbnail(c.Thumbnail);
        c.Thumbnail = IntPtr.Zero;
    }

    // ----- Windows' live thumbnails (DWM) -----

    private const uint DWM_TNP_RECTDESTINATION = 0x1, DWM_TNP_OPACITY = 0x4, DWM_TNP_VISIBLE = 0x8, DWM_TNP_SOURCECLIENTAREAONLY = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    private struct DWM_THUMBNAIL_PROPERTIES
    {
        public uint dwFlags;
        public Native.RECT rcDestination;
        public Native.RECT rcSource;
        public byte opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool fVisible;
        [MarshalAs(UnmanagedType.Bool)] public bool fSourceClientAreaOnly;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int cx, cy; }

    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr destination, IntPtr source, out IntPtr thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail, ref DWM_THUMBNAIL_PROPERTIES properties);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(IntPtr thumbnail, out SIZE size);
}
