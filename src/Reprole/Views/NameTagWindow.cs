using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Reprole.Models;
using Reprole.Services;

namespace Reprole.Views;

/// <summary>
/// A small label with the account's name, kept in the top-left corner of its Roblox window.
/// It belongs to that window (so it stays just above it, and hides when it's minimized) and
/// ignores the mouse, so clicks go straight through to the game.
/// </summary>
public sealed class NameTagWindow : Window
{
    private readonly TextBlock _text = new() { Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold };
    private readonly Border _dot = new() { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 6, 0) };
    private IntPtr _handle;
    private (int X, int Y) _placedAt = (int.MinValue, int.MinValue);

    /// <summary>The Roblox window it's attached to.</summary>
    public IntPtr Target { get; }

    /// <summary>
    /// Closed, either by Reprole or by Windows (owned windows are destroyed with the Roblox window
    /// they belong to).
    /// </summary>
    public bool IsClosed { get; private set; }

    protected override void OnClosed(EventArgs e)
    {
        IsClosed = true;
        base.OnClosed(e);
    }

    /// <summary>Closes the tag if it's still open.</summary>
    public void CloseQuietly()
    {
        if (IsClosed) return;
        try { Close(); } catch (Exception) { }
        IsClosed = true;
    }

    public NameTagWindow(IntPtr target)
    {
        Target = target;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        IsHitTestVisible = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000; // placed over the Roblox window as soon as it's shown
        Top = -32000;

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_dot);
        row.Children.Add(_text);
        _dot.VerticalAlignment = VerticalAlignment.Center;
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xB3, 0x11, 0x14, 0x1A)),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 3, 8, 4),
            Child = row
        };

        new WindowInteropHelper(this) { Owner = target }.EnsureHandle();
        _handle = new WindowInteropHelper(this).Handle;
        Native.MakeOverlay(_handle);
    }

    public void Update(Account account)
    {
        if (_text.Text != account.Label) _text.Text = account.Label;
        var color = account.HasColor ? account.Color : "";
        if (!Equals(_dot.Tag, color))
        {
            _dot.Tag = color;
            _dot.Visibility = color == "" ? Visibility.Collapsed : Visibility.Visible;
            if (color != "") _dot.Background = (Brush)new BrushConverter().ConvertFromString(color)!;
        }
    }

    /// <summary>Follows the Roblox window: shown at its top-left while it's on screen, hidden otherwise.</summary>
    public void Follow()
    {
        if (!Native.IsOnScreen(Target))
        {
            if (IsVisible) Hide();
            return;
        }
        if (!IsVisible)
        {
            Show();
            _placedAt = (int.MinValue, int.MinValue);
        }
        var (x, y) = Native.ClientOrigin(Target);
        var at = (x + 8, y + 8);
        if (at == _placedAt) return;
        _placedAt = at;
        Native.PlaceWindow(_handle, at.Item1, at.Item2);
    }
}
