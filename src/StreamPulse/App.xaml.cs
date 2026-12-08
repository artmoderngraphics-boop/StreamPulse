using System.Windows;
using StreamPulse.Services;

namespace StreamPulse;

public partial class App : Application
{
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
