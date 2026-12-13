using System.Windows;
using System.Windows.Threading;
using Reprole.Services;

namespace Reprole;

public partial class App : Application
{
    /// <summary>True when this run was started by an automatic update.</summary>
    public static bool JustUpdated { get; private set; }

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
            JustUpdated = true;
        }
        Updater.CleanUpOldVersion();

        // Apply the saved theme before the first window opens, and theme every window's title bar.
        ThemeManager.Apply(Storage.LoadSettings().Theme);
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) => ThemeManager.ApplyTitleBar((Window)s)));

        base.OnStartup(e);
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
            "(Settings → Open data folder).",
            "Reprole error", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
