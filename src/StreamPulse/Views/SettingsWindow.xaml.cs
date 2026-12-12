using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using StreamPulse.Models;
using StreamPulse.Services;

namespace StreamPulse.Views;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly ObservableCollection<PlaylistSource> _playlists;
    private readonly ObservableCollection<ChannelItem> _channels;
    private readonly M3uParserService _parser;
    private readonly Action<string?> _onPlaylistsChanged;
    private readonly Action _onClearPlaylistsRequested;
    private readonly Action<ChannelItem>? _onPlayChannelRequested;

    public SettingsWindow(
        AppSettings settings,
        ObservableCollection<PlaylistSource> playlists,
        ObservableCollection<ChannelItem> channels,
        M3uParserService parser,
        Action<string?> onPlaylistsChanged,
        Action onClearPlaylistsRequested,
        Action<ChannelItem>? onPlayChannelRequested = null)
    {
        InitializeComponent();
        _settings = settings;
        _playlists = playlists;
        _channels = channels;
        _parser = parser;
        _onPlaylistsChanged = onPlaylistsChanged;
        _onClearPlaylistsRequested = onClearPlaylistsRequested;
        _onPlayChannelRequested = onPlayChannelRequested;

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
        UpdateThemeButtonText();
        UpdatePlaylistStatus();
    }

    private void UpdatePlaylistStatus()
    {
        PlaylistActionStatus.Text = $"Loaded Playlists: {_playlists.Count}  •  Total Channels: {_channels.Count}";
    }

    private void UpdateThemeButtonText()
    {
        SwitchThemeBtn.Content = _settings.IsDarkTheme ? "☀ Switch to Light Theme" : "🌙 Switch to Dark Theme";
    }

    private async void LoadUrlBtn_Click(object sender, RoutedEventArgs e)
    {
        var url = QuickUrlBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            MessageBox.Show("Please paste an M3U/M3U8 Web URL or YouTube Live link first.", "Load URL", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            PlaylistActionStatus.Text = "Downloading and parsing URL...";
            var src = new PlaylistSource
            {
                Name = YouTubeStreamResolver.IsYouTubeUrl(url) ? "YouTube Live" : "Web Playlist",
                SourcePathOrUrl = url,
                IsWebUrl = true,
                AutoRefresh = true
            };

            var parsed = await _parser.ParseFromUrlAsync(url, src.Id);
            if (parsed.Channels.Count == 0)
            {
                MessageBox.Show("No playable streams found at that link.", "Load URL", MessageBoxButton.OK, MessageBoxImage.Warning);
                UpdatePlaylistStatus();
                return;
            }

            src.ChannelCount = parsed.Channels.Count;
            _playlists.Add(src);
            foreach (var ch in parsed.Channels)
                _channels.Add(ch);

            QuickUrlBox.Clear();
            _onPlaylistsChanged(parsed.DiscoveredXmltvUrl);
            PlaylistActionStatus.Text = $"Added {parsed.Channels.Count} channel(s)!";
            _onPlayChannelRequested?.Invoke(parsed.Channels[0]);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not load URL:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            UpdatePlaylistStatus();
        }
    }

    private async void ImportM3uFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Import M3U / M3U8 Playlist File",
            Filter = "M3U Playlists (*.m3u;*.m3u8)|*.m3u;*.m3u8|All Files (*.*)|*.*",
            Multiselect = true
        };

        if (dlg.ShowDialog(this) != true) return;

        string? discoveredEpg = null;
        int totalAdded = 0;

        foreach (var file in dlg.FileNames)
        {
            try
            {
                var source = new PlaylistSource
                {
                    Name = Path.GetFileNameWithoutExtension(file),
                    SourcePathOrUrl = file,
                    IsWebUrl = false,
                    AutoRefresh = false,
                    LastUpdated = DateTime.Now
                };

                var parsed = await _parser.ParseFromFileAsync(file, source.Id);
                source.ChannelCount = parsed.Channels.Count;
                if (!string.IsNullOrWhiteSpace(parsed.DiscoveredXmltvUrl))
                    discoveredEpg ??= parsed.DiscoveredXmltvUrl;

                _playlists.Add(source);
                foreach (var ch in parsed.Channels)
                    _channels.Add(ch);

                totalAdded += parsed.Channels.Count;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not read '{file}':\n{ex.Message}", "Import Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        _onPlaylistsChanged(discoveredEpg);
        PlaylistActionStatus.Text = $"Imported {totalAdded} channels from file(s).";
    }

    private void OpenFullPlaylistManager_Click(object sender, RoutedEventArgs e)
    {
        var mgr = new PlaylistManagerWindow(_playlists, _channels, _parser, _onPlaylistsChanged)
        {
            Owner = this
        };
        mgr.ShowDialog();
        UpdatePlaylistStatus();
    }

    private void ClearPlaylists_Click(object sender, RoutedEventArgs e)
    {
        _onClearPlaylistsRequested();
        UpdatePlaylistStatus();
    }

    private void SwitchThemeBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.IsDarkTheme = !_settings.IsDarkTheme;
        App.ApplyTheme(_settings.IsDarkTheme);
        UpdateThemeButtonText();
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
