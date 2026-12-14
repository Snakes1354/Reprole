using System.Windows;
using System.Windows.Threading;
using Reprole.Services;
using Reprole.Views;

namespace Reprole;

public partial class App : Application
{
    /// <summary>True when this run was started by an automatic update.</summary>
    public static bool JustUpdated { get; private set; }

    /// <summary>True when the previous version was locked, so this one starts locked too.</summary>
    public static bool StartLocked { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandledException;

        // After an automatic update: wait for the previous version to close (it releases the
        // multi-instance lock and saves the running clients), then remove it.
        if (e.Args.Contains(Updater.UpdatedFromArg))
        {
            // Take the multi-instance lock first, while the old version still holds it, so there's
            // no moment where a Roblox client could grab it and close the others.
            if (Storage.LoadSettings().MultiInstanceEnabled) MultiInstance.Enable();
            Updater.WaitForPreviousVersion(e.Args);
            JustUpdated = !e.Args.Contains(Updater.RestartedArg);
        }
        Updater.CleanUpOldVersion();

        // Apply the saved theme before the first window opens, and theme every window's title bar.
        var startSettings = Storage.LoadSettings();
        ThemeManager.Apply(startSettings.Theme, startSettings.AccentColor);
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) => ThemeManager.ApplyTitleBar((Window)s)));

        Updater.DeleteOldLoginProfiles();

        // Master password: unlock the accounts before the main window opens.
        var handedOver = Updater.ReadHandedOverKey(e.Args);
        StartLocked = e.Args.Contains(Updater.StartLockedArg);
        if (!UnlockAccounts(handedOver))
        {
            StartupUri = null;
            Shutdown();
            return;
        }

        base.OnStartup(e);
    }

    /// <summary>Asks for the master password if the accounts have one. False if the user gave up.</summary>
    private bool UnlockAccounts(byte[]? handedOver)
    {
        bool needsPassword;
        try { needsPassword = Storage.AccountsNeedPassword(); }
        catch (Exception) { return true; } // unreadable file: the main window explains

        if (!needsPassword) return true;
        if (handedOver != null && Storage.TryUnlockWithKey(handedOver)) return true;

        // Closing the only window mustn't end the app before the main window has opened.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var unlocked = new UnlockWindow(relock: false).ShowDialog() == true;
        ShutdownMode = ShutdownMode.OnLastWindowClose;
        StartLocked = false;
        return unlocked;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        MultiInstance.Disable();
        base.OnExit(e);
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true; // keep Reprole running

        // Save the full details so the cause can be found later.
        var where = e.Exception.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("Reprole."))?.Trim() ?? "";
        try
        {
            Directory.CreateDirectory(Storage.Folder);
            File.AppendAllText(Path.Combine(Storage.Folder, "errors.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} Reprole {UpdateChecker.CurrentVersion.ToString(3)}{Environment.NewLine}" +
                $"{e.Exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception) { }
        ActivityLog.Add(ActivityType.Error, $"Unexpected error: {e.Exception.Message} {where}");

        MessageBox.Show(
            $"{e.Exception.Message}\n\nReprole is still running. Details were saved to errors.log " +
            "(Settings → Backup → Open data folder).",
            "Reprole error", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
