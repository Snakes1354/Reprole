using System.Windows;
using System.Windows.Threading;
using Reprole.Services;

namespace Reprole;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandledException;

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
