using System.Windows;
using System.Windows.Threading;
using StreamPulse.Services;

namespace StreamPulse;

public partial class App : Application
{
    public App()
    {
        DispatcherUnhandledException += App_DispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
        TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;
    }

    private void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        MessageBox.Show(
            $"An unexpected UI error occurred (app prevented from closing):\n\n{e.Exception.Message}",
            "StreamPulse Warning",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }

    private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        // Log non-fatally if possible
    }

    private void TaskScheduler_UnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        e.SetObserved();
    }

    public static void ApplyTheme(bool isDark)
    {
        var dicts = Current.Resources.MergedDictionaries;
        dicts.Clear();
        dicts.Add(new ResourceDictionary
        {
            Source = new Uri(isDark ? "Themes/DarkTheme.xaml" : "Themes/LightTheme.xaml", UriKind.Relative)
        });
        dicts.Add(new ResourceDictionary
        {
            Source = new Uri("Themes/SharedStyles.xaml", UriKind.Relative)
        });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        VlcHostService.DisposeShared();
        base.OnExit(e);
    }
}
