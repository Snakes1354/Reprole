using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;

namespace Reprole.Views;

/// <summary>A short step-by-step guide to the basics, shown on first start and from Settings.</summary>
public partial class GuideWindow : Window
{
    private static readonly (string Icon, string Heading, string Body)[] Pages =
    {
        ("👋", "Welcome to Reprole",
            "Reprole lets you play several Roblox accounts at the same time, each in its own window.\n\n" +
            "This takes about a minute. You can open it again any time from Settings → Updates → Getting started."),
        ("＋", "1. Add your accounts",
            "Click ＋ Add via Roblox login and log in on the normal Roblox page. The window closes by itself and the account appears in the list.\n\n" +
            "Do this once for each account. Reprole never sees or keeps your password, only the login Roblox gives back."),
        ("▶", "2. Launch or join a game",
            "Select one or more accounts (Ctrl-click to pick several) and click ▶ Launch.\n\n" +
            "To go straight into a game, type its name or paste its link in the Game box at the bottom and click ▶ Join.\n\n" +
            "Keep Reprole open while you play: it's what lets several Roblox windows run at once."),
        ("▦", "3. See them side by side",
            "After launching, the Roblox windows are arranged side by side for you (or click ▦ Arrange in grid). Each one has a name tag in its corner.\n\n" +
            "Double-click an account that's running to bring its window to the front, or open 🖼 Live previews to watch them all."),
        ("🔒", "4. Keep your accounts safe",
            "Set a master password in Settings → Security, so nobody else using this PC can use your saved logins.\n\n" +
            "If a client crashes, freezes or gets disconnected, Reprole reopens it in the same game by itself. That's it, have fun!"),
    };

    private int _page;

    public GuideWindow()
    {
        InitializeComponent();
        foreach (var _ in Pages)
            Dots.Children.Add(new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 6, 0) });
        ShowPage(0);
    }

    private void ShowPage(int page)
    {
        _page = page;
        var (icon, heading, body) = Pages[page];
        PageIcon.Text = icon;
        Heading.Text = heading;
        Body.Text = body;
        BackButton.Visibility = page == 0 ? Visibility.Hidden : Visibility.Visible;
        NextButton.Content = page == Pages.Length - 1 ? "Done" : "Next";
        for (var i = 0; i < Dots.Children.Count; i++)
            ((Ellipse)Dots.Children[i]).SetResourceReference(Shape.FillProperty, i == page ? "Accent" : "Border");
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        if (_page > 0) ShowPage(_page - 1);
    }

    private void OnNextClick(object sender, RoutedEventArgs e)
    {
        if (_page < Pages.Length - 1) ShowPage(_page + 1);
        else Close();
    }
}
