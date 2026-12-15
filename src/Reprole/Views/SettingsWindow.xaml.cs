using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Reprole.Models;
using Reprole.Services;

namespace Reprole.Views;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly ObservableCollection<Account> _accounts;

    /// <summary>Accounts added or updated by an import.</summary>
    public List<Account> Imported { get; } = new();

    /// <summary>An automatic backup to restore once this window closes (the main window restarts Reprole).</summary>
    public Storage.AutoBackup? RestoreBackup { get; private set; }

    /// <summary>The tab that was open last time, so Settings reopens where you were.</summary>
    private static int _lastTab;

    public SettingsWindow(AppSettings settings, ObservableCollection<Account> accounts)
    {
        InitializeComponent();
        Tabs.SelectedIndex = Math.Clamp(_lastTab, 0, Tabs.Items.Count - 1);
        _settings = settings;
        _accounts = accounts;
        DelaySlider.Value = Math.Clamp(settings.LaunchDelaySeconds, 1, 30);
        CheckOnStartup.IsChecked = settings.CheckLoginsOnStartup;
        var confirmItems = ConfirmLaunchBox.Items.Cast<ComboBoxItem>().ToList();
        ConfirmLaunchBox.SelectedItem = confirmItems.FirstOrDefault(i => (string)i.Tag == settings.ConfirmLaunchAbove.ToString())
            ?? confirmItems.FirstOrDefault(i => int.Parse((string)i.Tag) >= settings.ConfirmLaunchAbove && (string)i.Tag != "0")
            ?? confirmItems[^1];
        OnDelayChanged(this, null!);

        OptimizeBox.IsChecked = settings.OptimizeEnabled;
        LowPriorityBox.IsChecked = settings.LowerBackgroundPriority;
        EfficiencyBox.IsChecked = settings.BackgroundEfficiencyMode;
        TrimBox.IsChecked = settings.TrimBackgroundMemory;
        BoostBox.IsChecked = settings.BoostActiveClient;
        CpuSlider.Value = Math.Clamp(settings.BackgroundCpuLimitPercent, 0, 50);
        OnCpuChanged(this, null!);
        OnOptimizeClick(this, null!);

        NameWindowsBox.IsChecked = settings.NameClientWindows;
        GameTitleBox.IsChecked = settings.ShowGameInTitle;
        SmartWaitBox.IsChecked = settings.SmartLaunchWait;
        RestoreSessionBox.IsChecked = settings.OfferRestoreSession;
        NameTagsBox.IsChecked = settings.ShowNameTags;
        AutoArrangeBox.IsChecked = settings.AutoArrangeOnLaunch;
        MuteBox.IsChecked = settings.MuteBackgroundClients;
        RelaunchBox.IsChecked = settings.AutoRelaunchOnCrash;
        PresenceBox.IsChecked = settings.ShowOnlineStatus;
        UpdatesBox.IsChecked = settings.CheckForUpdates;
        AutoUpdateBox.IsChecked = settings.AutoInstallUpdates;
        UpdateResultText.Text = $"You have Reprole {UpdateChecker.CurrentVersion.ToString(3)}.";
        RejoinBox.IsChecked = settings.AutoRejoinOnDisconnect;
        StuckBox.IsChecked = settings.RestartStuckClients;
        StuckTimeBox.SelectedItem = StuckTimeBox.Items.Cast<ComboBoxItem>()
            .FirstOrDefault(i => (string)i.Tag == settings.StuckMinutes.ToString()) ?? StuckTimeBox.Items[1];
        FrozenBox.IsChecked = settings.RestartFrozenClients;
        FrozenTimeBox.SelectedItem = FrozenTimeBox.Items.Cast<ComboBoxItem>()
            .FirstOrDefault(i => (string)i.Tag == settings.FrozenSeconds.ToString()) ?? FrozenTimeBox.Items[1];
        ClipboardBox.IsChecked = settings.FillGameFromClipboard;
        MinimizeBox.IsChecked = settings.AutoMinimizeBackground;
        AntiAfkBox.IsChecked = settings.AntiAfkEnabled;
        AfkSlider.Value = Math.Clamp(settings.AntiAfkIntervalMinutes, 1, 19);
        OnAfkChanged(this, null!);
        LoginCheckBox.SelectedItem = LoginCheckBox.Items.Cast<ComboBoxItem>()
            .FirstOrDefault(i => (string)i.Tag == settings.LoginCheckHours.ToString()) ?? LoginCheckBox.Items[2];
        AutoLockBox.SelectedItem = AutoLockBox.Items.Cast<ComboBoxItem>()
            .FirstOrDefault(i => (string)i.Tag == settings.AutoLockMinutes.ToString()) ?? AutoLockBox.Items[0];
        UpdateSecurityUi();
        AltFpsBox.SelectedItem = AltFpsBox.Items.Cast<ComboBoxItem>()
            .FirstOrDefault(i => (string)i.Tag == settings.AltFpsCap.ToString()) ?? AltFpsBox.Items[1];
        AfkKeyBox.SelectedItem = AfkKeyBox.Items.Cast<ComboBoxItem>()
            .FirstOrDefault(i => (string)i.Tag == settings.AntiAfkKey) ?? AfkKeyBox.Items[0];
        AfkMethodBox.SelectedItem = AfkMethodBox.Items.Cast<ComboBoxItem>()
            .FirstOrDefault(i => (string)i.Tag == settings.AntiAfkMethod) ?? AfkMethodBox.Items[0];
        OnAntiAfkClick(this, null!);
        WebhookBox.Text = settings.DiscordWebhookUrl;
        NotifyCrashBox.IsChecked = settings.NotifyCrashes;
        NotifyDisconnectBox.IsChecked = settings.NotifyDisconnects;
        NotifyExpiredBox.IsChecked = settings.NotifyExpiredLogins;

        _originalTheme = settings.Theme;
        _originalAccent = settings.AccentColor;
        _accent = settings.AccentColor;
        foreach (var (name, hex) in ThemeManager.Accents)
        {
            var swatch = new RadioButton
            {
                GroupName = "Accent",
                ToolTip = name,
                Cursor = System.Windows.Input.Cursors.Hand,
                Margin = new Thickness(0, 0, 6, 0),
                IsChecked = name == settings.AccentColor,
                Template = SwatchTemplate((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex))
            };
            var value = name;
            swatch.Checked += (_, _) =>
            {
                _accent = value;
                if (_loaded) ThemeManager.Apply(SelectedTheme, _accent);
            };
            AccentSwatches.Children.Add(swatch);
        }
        ThemeBox.SelectedItem = ThemeBox.Items.Cast<ComboBoxItem>()
            .FirstOrDefault(i => (string)i.Tag == settings.Theme) ?? ThemeBox.Items[0];
        _loaded = true;
    }

    private readonly string _originalTheme;
    private readonly string _originalAccent;
    private string _accent;

    /// <summary>A round colour button with a ring when it's chosen.</summary>
    private static ControlTemplate SwatchTemplate(System.Windows.Media.Color color)
    {
        var template = new ControlTemplate(typeof(RadioButton));
        var grid = new FrameworkElementFactory(typeof(Grid));
        grid.SetValue(WidthProperty, 26.0);
        grid.SetValue(HeightProperty, 26.0);
        var ring = new FrameworkElementFactory(typeof(System.Windows.Shapes.Ellipse), "Ring");
        ring.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Text");
        ring.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, 0.0);
        var dot = new FrameworkElementFactory(typeof(System.Windows.Shapes.Ellipse));
        dot.SetValue(MarginProperty, new Thickness(4));
        dot.SetValue(System.Windows.Shapes.Shape.FillProperty, new System.Windows.Media.SolidColorBrush(color));
        grid.AppendChild(ring);
        grid.AppendChild(dot);
        template.VisualTree = grid;
        var trigger = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
        trigger.Setters.Add(new Setter(System.Windows.Shapes.Shape.StrokeThicknessProperty, 2.0, "Ring"));
        template.Triggers.Add(trigger);
        return template;
    }
    private readonly bool _loaded;

    private string SelectedTheme => (ThemeBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "System";

    /// <summary>Previews the theme right away; Cancel puts the old one back.</summary>
    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loaded) ThemeManager.Apply(SelectedTheme, _accent);
    }

    protected override void OnClosed(EventArgs e)
    {
        _lastTab = Math.Max(0, Tabs.SelectedIndex);
        if (DialogResult != true) ThemeManager.Apply(_originalTheme, _originalAccent);
        base.OnClosed(e);
    }

    private async void OnTestDiscordClick(object sender, RoutedEventArgs e)
    {
        TestButton.IsEnabled = false;
        var error = await DiscordNotifier.SendTestAsync(WebhookBox.Text);
        TestButton.IsEnabled = true;
        if (error == null)
            MessageBox.Show(this, "Test message sent. Check your Discord channel.", "Discord",
                MessageBoxButton.OK, MessageBoxImage.Information);
        else
            MessageBox.Show(this, error, "Discord", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void OnAntiAfkClick(object sender, RoutedEventArgs e) =>
        AntiAfkOptions.IsEnabled = AntiAfkBox.IsChecked == true;

    private void OnAfkChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (AfkLabel != null) AfkLabel.Text = $"{(int)AfkSlider.Value} min";
    }

    private void OnOptimizeClick(object sender, RoutedEventArgs e) =>
        OptimizeOptions.IsEnabled = OptimizeBox.IsChecked == true;

    private void OnCpuChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (CpuLabel != null) CpuLabel.Text = CpuSlider.Value == 0 ? "Off" : $"{(int)CpuSlider.Value} %";
    }

    private void OnDelayChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (DelayLabel != null) DelayLabel.Text = $"{(int)DelaySlider.Value} s";
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var webhook = WebhookBox.Text.Trim();
        if (webhook.Length > 0 && !DiscordNotifier.IsWebhookUrl(webhook))
        {
            Tabs.SelectedItem = Tabs.Items.OfType<TabItem>().FirstOrDefault(t => t.IsAncestorOf(WebhookBox)) ?? Tabs.SelectedItem;
            MessageBox.Show(this, "That doesn't look like a Discord webhook link (https://discord.com/api/webhooks/...).",
                "Discord", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _settings.LaunchDelaySeconds = (int)DelaySlider.Value;
        _settings.CheckLoginsOnStartup = CheckOnStartup.IsChecked == true;
        _settings.ConfirmLaunchAbove = int.TryParse((ConfirmLaunchBox.SelectedItem as ComboBoxItem)?.Tag as string, out var confirmAbove)
            ? confirmAbove : 6;
        _settings.OptimizeEnabled = OptimizeBox.IsChecked == true;
        _settings.LowerBackgroundPriority = LowPriorityBox.IsChecked == true;
        _settings.BackgroundEfficiencyMode = EfficiencyBox.IsChecked == true;
        _settings.TrimBackgroundMemory = TrimBox.IsChecked == true;
        _settings.BoostActiveClient = BoostBox.IsChecked == true;
        _settings.BackgroundCpuLimitPercent = (int)CpuSlider.Value;
        _settings.NameClientWindows = NameWindowsBox.IsChecked == true;
        _settings.ShowGameInTitle = GameTitleBox.IsChecked == true;
        _settings.SmartLaunchWait = SmartWaitBox.IsChecked == true;
        _settings.OfferRestoreSession = RestoreSessionBox.IsChecked == true;
        _settings.ShowNameTags = NameTagsBox.IsChecked == true;
        _settings.AutoArrangeOnLaunch = AutoArrangeBox.IsChecked == true;
        _settings.MuteBackgroundClients = MuteBox.IsChecked == true;
        _settings.AutoRelaunchOnCrash = RelaunchBox.IsChecked == true;
        _settings.ShowOnlineStatus = PresenceBox.IsChecked == true;
        _settings.CheckForUpdates = UpdatesBox.IsChecked == true;
        _settings.AutoInstallUpdates = AutoUpdateBox.IsChecked == true;
        _settings.AutoRejoinOnDisconnect = RejoinBox.IsChecked == true;
        _settings.RestartStuckClients = StuckBox.IsChecked == true;
        _settings.StuckMinutes = int.TryParse((StuckTimeBox.SelectedItem as ComboBoxItem)?.Tag as string, out var stuck) ? stuck : 3;
        _settings.RestartFrozenClients = FrozenBox.IsChecked == true;
        _settings.FrozenSeconds = int.TryParse((FrozenTimeBox.SelectedItem as ComboBoxItem)?.Tag as string, out var frozen) ? frozen : 60;
        _settings.FillGameFromClipboard = ClipboardBox.IsChecked == true;
        _settings.AutoMinimizeBackground = MinimizeBox.IsChecked == true;
        _settings.AntiAfkEnabled = AntiAfkBox.IsChecked == true;
        _settings.AntiAfkIntervalMinutes = (int)AfkSlider.Value;
        _settings.AntiAfkKey = (AfkKeyBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "Space";
        _settings.LoginCheckHours = int.TryParse((LoginCheckBox.SelectedItem as ComboBoxItem)?.Tag as string, out var checkHours) ? checkHours : 6;
        _settings.AutoLockMinutes = int.TryParse((AutoLockBox.SelectedItem as ComboBoxItem)?.Tag as string, out var lockMinutes) ? lockMinutes : 0;
        _settings.AltFpsCap = int.TryParse((AltFpsBox.SelectedItem as ComboBoxItem)?.Tag as string, out var fps) ? fps : 30;
        _settings.AntiAfkMethod = (AfkMethodBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "Quiet";
        _settings.NotifyCrashes = NotifyCrashBox.IsChecked == true;
        _settings.NotifyDisconnects = NotifyDisconnectBox.IsChecked == true;
        _settings.NotifyExpiredLogins = NotifyExpiredBox.IsChecked == true;
        _settings.Theme = SelectedTheme;
        _settings.AccentColor = _accent;

        _settings.DiscordWebhookUrl = webhook;
        Storage.SaveSettings(_settings);
        DialogResult = true;
    }

    private void OnExportClick(object sender, RoutedEventArgs e)
    {
        if (_accounts.Count == 0)
        {
            MessageBox.Show(this, "There are no accounts to export.", "Export backup");
            return;
        }

        var password = InputDialog.Ask(this, "Export backup",
            "Choose a password for the backup. You'll need it to import the backup. If you forget it, the backup can't be opened.",
            isPassword: true);
        if (string.IsNullOrEmpty(password)) return;
        if (password.Length < 8)
        {
            MessageBox.Show(this, "Use a password of at least 8 characters.", "Export backup");
            return;
        }
        if (InputDialog.Ask(this, "Export backup", "Type the password again:", isPassword: true) != password)
        {
            MessageBox.Show(this, "The passwords didn't match.", "Export backup");
            return;
        }

        var dlg = new SaveFileDialog
        {
            Title = "Export backup",
            FileName = $"Reprole backup {DateTime.Now:yyyy-MM-dd}.reprole",
            Filter = "Reprole backup (*.reprole)|*.reprole"
        };
        if (dlg.ShowDialog(this) != true) return;

        Backup.Export(dlg.FileName, _accounts, password);
        MessageBox.Show(this,
            $"Exported {_accounts.Count} account(s).\n\nThe backup contains your logins. Keep it somewhere safe.",
            "Export backup", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OnImportClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Import backup",
            Filter = "Reprole backup (*.reprole)|*.reprole|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;

        var password = InputDialog.Ask(this, "Import backup", "Enter the backup's password:", isPassword: true);
        if (password == null) return;

        List<Account> accounts;
        try
        {
            accounts = Backup.Import(dlg.FileName, password);
        }
        catch (Exception ex) when (ex is InvalidDataException or FormatException or IOException)
        {
            MessageBox.Show(this, ex.Message, "Import backup", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        int added = 0, updated = 0;
        foreach (var a in accounts)
        {
            var existing = _accounts.FirstOrDefault(x => x.UserId == a.UserId);
            if (existing != null)
            {
                existing.Cookie = a.Cookie;
                if (string.IsNullOrWhiteSpace(existing.Alias)) existing.Alias = a.Alias;
                Imported.Add(existing);
                updated++;
            }
            else
            {
                _accounts.Add(a);
                Imported.Add(a);
                added++;
            }
        }
        Storage.SaveAccounts(_accounts);
        MessageBox.Show(this, $"Added {added} account(s) and updated {updated}.", "Import backup",
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OnRestoreBackupClick(object sender, RoutedEventArgs e)
    {
        var backups = Storage.ListBackups();
        if (backups.Count == 0)
        {
            MessageBox.Show(this, "There are no automatic backups yet. Reprole makes one each day it runs.",
                "Restore backup", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var picker = new RestoreBackupWindow(backups) { Owner = this };
        if (picker.ShowDialog() != true || picker.Picked == null) return;
        RestoreBackup = picker.Picked;
        Close();
    }

    private void OnGuideClick(object sender, RoutedEventArgs e)
    {
        _settings.SeenGuide = true;
        new GuideWindow { Owner = this }.ShowDialog();
    }

    private void OnWhatsNewClick(object sender, RoutedEventArgs e) =>
        new WhatsNewWindow(Changelog.Releases, "What's new in Reprole") { Owner = this }.ShowDialog();

    private void OnOpenFolderClick(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Storage.Folder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Storage.Folder}\"") { UseShellExecute = true });
    }

    private async void OnCheckUpdateClick(object sender, RoutedEventArgs e)
    {
        if (Owner is not MainWindow main) return;
        CheckUpdateButton.IsEnabled = false;
        UpdateResultText.Text = "Checking…";
        try { UpdateResultText.Text = await main.CheckForUpdatesAsync(manual: true); }
        finally { CheckUpdateButton.IsEnabled = true; }
    }

    // ----- Security -----

    private void UpdateSecurityUi()
    {
        var on = Storage.HasMasterPassword;
        SecurityText.Text = on
            ? "Master password is on: your saved logins can't be opened without it, even by other programs on this PC. " +
              "Reprole never sees or stores your Roblox passwords."
            : "Master password is off: your saved logins are encrypted for your Windows user, but any program running as you could read them. " +
              "Set a master password so nobody can open them without it. (Reprole never sees or stores your Roblox passwords.)";
        SetPasswordButton.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        ChangePasswordButton.Visibility = RemovePasswordButton.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        AutoLockPanel.IsEnabled = on;
        (Owner as MainWindow)?.UpdateLockUi();
    }

    private void OnSetPasswordClick(object sender, RoutedEventArgs e)
    {
        SecurityDialogs.SetMasterPassword(this, _accounts);
        UpdateSecurityUi();
    }

    private void OnChangePasswordClick(object sender, RoutedEventArgs e)
    {
        SecurityDialogs.ChangeMasterPassword(this, _accounts);
        UpdateSecurityUi();
    }

    private void OnRemovePasswordClick(object sender, RoutedEventArgs e)
    {
        SecurityDialogs.RemoveMasterPassword(this, _accounts);
        UpdateSecurityUi();
    }
}
