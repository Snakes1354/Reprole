using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace Reprole.Views;

/// <summary>
/// Shows the Roblox login page in an embedded browser (WebView2) with its own temporary profile,
/// and picks up the .ROBLOSECURITY cookie once the user has logged in.
/// </summary>
public partial class LoginWindow : Window
{
    private readonly string _profileDir =
        Path.Combine(Path.GetTempPath(), "Reprole-login-" + Guid.NewGuid().ToString("N"));
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _checking;

    public string? Cookie { get; private set; }

    public LoginWindow()
    {
        InitializeComponent();
        _timer.Tick += async (_, _) => await CheckForCookieAsync();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, _profileDir);
            await Web.EnsureCoreWebView2Async(env);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(this,
                "This needs the Microsoft Edge WebView2 Runtime, which isn't installed.\n\n" +
                "Install it from Microsoft's website, or use “Add via cookie” instead.",
                "Reprole", MessageBoxButton.OK, MessageBoxImage.Warning);
            Close();
            return;
        }

        Web.CoreWebView2.Navigate("https://www.roblox.com/login");
        _timer.Start();
    }

    private async Task CheckForCookieAsync()
    {
        if (_checking || Web.CoreWebView2 == null) return;
        _checking = true;
        try
        {
            var cookies = await Web.CoreWebView2.CookieManager.GetCookiesAsync("https://www.roblox.com");
            var auth = cookies.FirstOrDefault(c => c.Name == ".ROBLOSECURITY" && !string.IsNullOrEmpty(c.Value));
            if (auth != null && Cookie == null)
            {
                Cookie = auth.Value;
                _timer.Stop();
                DialogResult = true; // closes the window
            }
        }
        finally
        {
            _checking = false;
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _timer.Stop();
        // Close the browser without logging out, so the saved cookie stays valid.
        Web.Dispose();
        _ = DeleteProfileLaterAsync(_profileDir);
    }

    private static async Task DeleteProfileLaterAsync(string dir)
    {
        // The browser process takes a moment to release its files.
        for (var i = 0; i < 10; i++)
        {
            await Task.Delay(1000);
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
                return;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
