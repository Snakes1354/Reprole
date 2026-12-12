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
        ActivityLog.Add(ActivityType.Error, $"Unexpected error: {e.Exception.Message}");
        MessageBox.Show(e.Exception.Message, "Reprole error", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
