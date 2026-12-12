using System.Windows;
using System.Windows.Threading;
using Reprole.Services;

namespace Reprole;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandledException;
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        MultiInstance.Disable();
        base.OnExit(e);
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.Message, "Reprole error", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
