using System.Windows;
using System.Windows.Input;
using Reprole.Services;

namespace Reprole.Views;

/// <summary>Asks for the master password: when Reprole starts, and when it has locked itself.</summary>
public partial class UnlockWindow : Window
{
    private readonly bool _relock;
    private int _failures;
    private DateTime _blockedUntil = DateTime.MinValue;

    /// <summary>True when the user chose to start again without their saved accounts.</summary>
    public bool StartedFresh { get; private set; }

    /// <param name="relock">True when Reprole is already open and was locked (checks the password
    /// against the unlocked key instead of opening the file).</param>
    public UnlockWindow(bool relock)
    {
        InitializeComponent();
        _relock = relock;
        if (relock)
        {
            Prompt.Text = "Reprole locked itself. Enter your master password to carry on.\nYour Roblox windows are still running.";
            ForgotButton.Visibility = Visibility.Collapsed;
        }
        Loaded += (_, _) => Password.Focus();
    }

    private async void OnUnlockClick(object sender, RoutedEventArgs e) => await UnlockAsync();

    private async void OnPasswordKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await UnlockAsync();
    }

    private async Task UnlockAsync()
    {
        if (DateTime.Now < _blockedUntil)
        {
            ShowError($"Too many wrong tries. Wait {(int)Math.Ceiling((_blockedUntil - DateTime.Now).TotalSeconds)} seconds.");
            return;
        }
        var password = Password.Password;
        if (password.Length == 0) { ShowError("Type your master password."); return; }

        UnlockButton.IsEnabled = false;
        Password.IsEnabled = false;
        ErrorText.Visibility = Visibility.Collapsed;
        bool ok;
        try
        {
            ok = await Task.Run(() => _relock ? Storage.CheckPassword(password) : Storage.TryUnlock(password));
        }
        catch (Exception ex)
        {
            ShowError($"Couldn't open the accounts file: {ex.Message}");
            ok = false;
        }
        finally
        {
            UnlockButton.IsEnabled = true;
            Password.IsEnabled = true;
        }

        if (ok)
        {
            DialogResult = true;
            return;
        }

        _failures++;
        Password.Clear();
        Password.Focus();
        if (_failures >= 5)
        {
            // Slow down guessing: 30 s, then 60 s, 120 s...
            var wait = TimeSpan.FromSeconds(30 * Math.Pow(2, _failures - 5));
            _blockedUntil = DateTime.Now + wait;
            ShowError($"Wrong password. Wait {(int)wait.TotalSeconds} seconds before trying again.");
            ActivityLog.Add(ActivityType.Error, $"{_failures} wrong master password tries.");
        }
        else if (ErrorText.Visibility != Visibility.Visible)
        {
            ShowError("Wrong password.");
        }
    }

    private void ShowError(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void OnForgotClick(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this,
            "Without the master password, your saved accounts can't be opened. Nobody can recover them, not even Reprole.\n\n" +
            "You can start again with no accounts, then add them again (or import a backup). " +
            "The locked file is kept in Reprole's data folder in case you remember the password later.\n\n" +
            "Start again without your saved accounts?",
            "Forgot master password", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        try
        {
            var aside = Storage.SetAccountsFileAside("locked");
            ActivityLog.Add(ActivityType.Info, $"Started again without saved accounts. The locked file was kept as {Path.GetFileName(aside)}.");
            StartedFresh = true;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ShowError($"Couldn't move the accounts file: {ex.Message}");
        }
    }
}
