using System.Windows;
using Microsoft.Win32;
using StreamPulse.Models;

namespace StreamPulse.Views;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;

    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;

        EngineModeCombo.SelectedIndex = _settings.EnginePreference switch
        {
            PlayerEnginePreference.AutoWithVlcFallback => 0,
            PlayerEnginePreference.NativeOnly => 1,
            PlayerEnginePreference.LibVlcOnly => 2,
            _ => 0
        };

        ExternalVlcPathBox.Text = _settings.ExternalVlcPath;
        AutoReconnectCheck.IsChecked = _settings.AutoReconnect;
        ReconnectDelayBox.Text = _settings.ReconnectDelaySeconds.ToString();
        TrayMinimizeCheck.IsChecked = _settings.MinimizeToTrayForBackgroundPlay;
        MainAlwaysOnTopCheck.IsChecked = _settings.AlwaysOnTopMain;
    }

    private void BrowseVlc_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Locate vlc.exe",
            Filter = "VLC Media Player (vlc.exe)|vlc.exe|Executable (*.exe)|*.exe"
        };
        if (dlg.ShowDialog(this) == true)
            ExternalVlcPathBox.Text = dlg.FileName;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _settings.EnginePreference = EngineModeCombo.SelectedIndex switch
        {
            1 => PlayerEnginePreference.NativeOnly,
            2 => PlayerEnginePreference.LibVlcOnly,
            _ => PlayerEnginePreference.AutoWithVlcFallback
        };

        _settings.ExternalVlcPath = ExternalVlcPathBox.Text.Trim();
        _settings.AutoReconnect = AutoReconnectCheck.IsChecked == true;
        if (int.TryParse(ReconnectDelayBox.Text.Trim(), out var sec))
            _settings.ReconnectDelaySeconds = Math.Clamp(sec, 2, 60);
        _settings.MinimizeToTrayForBackgroundPlay = TrayMinimizeCheck.IsChecked == true;
        _settings.AlwaysOnTopMain = MainAlwaysOnTopCheck.IsChecked == true;

        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
