using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using StreamPulse.Models;
using StreamPulse.Services;

namespace StreamPulse.Views;

public partial class PlaylistManagerWindow : Window
{
    private readonly ObservableCollection<PlaylistSource> _playlists;
    private readonly ObservableCollection<ChannelItem> _channels;
    private readonly M3uParserService _parser;
    private readonly Action<string?> _onPlaylistsUpdated;

    public PlaylistManagerWindow(
        ObservableCollection<PlaylistSource> playlists,
        ObservableCollection<ChannelItem> channels,
        M3uParserService parser,
        Action<string?> onPlaylistsUpdated)
    {
        InitializeComponent();
        _playlists = playlists;
        _channels = channels;
        _parser = parser;
        _onPlaylistsUpdated = onPlaylistsUpdated;

        PlaylistsListView.ItemsSource = _playlists;
        UpdateStatusSummary();
    }

    private void UpdateStatusSummary()
    {
        StatusText.Text = $"Saved Playlists: {_playlists.Count}  |  Total Loaded Channels: {_channels.Count}";
    }

    private async void LoadUrlBtn_Click(object sender, RoutedEventArgs e)
    {
        var url = PlaylistUrlBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            MessageBox.Show("Please paste an M3U/M3U8 Web URL or YouTube Live link first.", "Missing URL", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            StatusText.Text = "Downloading and parsing playlist...";
            var source = new PlaylistSource
            {
                Name = string.IsNullOrWhiteSpace(PlaylistNameBox.Text) ? "Web Playlist" : PlaylistNameBox.Text.Trim(),
                SourcePathOrUrl = url,
                IsWebUrl = true,
                AutoRefresh = AutoRefreshCheck.IsChecked == true,
                LastUpdated = DateTime.Now
            };

            var parsed = await _parser.ParseFromUrlAsync(url, source.Id);
            if (parsed.Channels.Count == 0)
            {
                MessageBox.Show("No playable TV/Radio channels were found in that URL.", "Empty Playlist", MessageBoxButton.OK, MessageBoxImage.Warning);
                UpdateStatusSummary();
                return;
            }

            source.ChannelCount = parsed.Channels.Count;
            if (!string.IsNullOrWhiteSpace(parsed.DiscoveredXmltvUrl))
                source.EpgUrl = parsed.DiscoveredXmltvUrl;

            _playlists.Add(source);
            foreach (var ch in parsed.Channels)
                _channels.Add(ch);

            PlaylistUrlBox.Clear();
            _onPlaylistsUpdated(parsed.DiscoveredXmltvUrl);
            StatusText.Text = $"Loaded {parsed.Channels.Count} channels from '{source.Name}'.";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to load URL:\n{ex.Message}", "Load Error", MessageBoxButton.OK, MessageBoxImage.Error);
            UpdateStatusSummary();
        }
    }

    private async void ImportFileBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Import M3U / M3U8 Playlist File",
            Filter = "M3U Playlists (*.m3u;*.m3u8)|*.m3u;*.m3u8|All Files (*.*)|*.*",
            Multiselect = true
        };

        if (dlg.ShowDialog(this) != true)
            return;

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
                MessageBox.Show($"Could not read '{file}':\n{ex.Message}", "File Import Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        _onPlaylistsUpdated(discoveredEpg);
        StatusText.Text = $"Imported {totalAdded} channels from local file(s).";
    }

    private void AddSingleChannelBtn_Click(object sender, RoutedEventArgs e)
    {
        var name = SingleChNameBox.Text.Trim();
        var url = SingleChUrlBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url) || url == "https://")
        {
            MessageBox.Show("Please enter both a channel name and a valid stream/YouTube URL.", "Invalid Input", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        const string customListId = "custom-direct";
        var customPlaylist = _playlists.FirstOrDefault(p => p.Id == customListId);
        if (customPlaylist == null)
        {
            customPlaylist = new PlaylistSource
            {
                Id = customListId,
                Name = "Custom Direct Channels",
                SourcePathOrUrl = "User Added",
                IsWebUrl = false,
                AutoRefresh = false
            };
            _playlists.Add(customPlaylist);
        }

        var ch = new ChannelItem
        {
            Name = name,
            StreamUrl = url,
            Group = string.IsNullOrWhiteSpace(SingleChGroupBox.Text) ? "Custom" : SingleChGroupBox.Text.Trim(),
            Category = SingleChTypeCombo.SelectedIndex == 1 ? MediaCategory.Radio : MediaCategory.TV,
            PlaylistId = customListId
        };

        _channels.Add(ch);
        customPlaylist.ChannelCount = _channels.Count(c => c.PlaylistId == customListId);
        customPlaylist.LastUpdated = DateTime.Now;

        SingleChUrlBox.Text = "https://";
        _onPlaylistsUpdated(null);
        StatusText.Text = $"Added '{ch.Name}' to Custom Direct Channels.";
    }

    private async void RefreshAllBtn_Click(object sender, RoutedEventArgs e)
    {
        var webSources = _playlists.Where(p => p.IsWebUrl && !string.IsNullOrWhiteSpace(p.SourcePathOrUrl)).ToList();
        if (webSources.Count == 0)
        {
            StatusText.Text = "No web playlists to refresh.";
            return;
        }

        StatusText.Text = "Refreshing web playlists...";
        foreach (var src in webSources)
        {
            try
            {
                var favUrls = _channels
                    .Where(c => c.PlaylistId == src.Id && c.IsFavorite)
                    .Select(c => c.StreamUrl)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                var parsed = await _parser.ParseFromUrlAsync(src.SourcePathOrUrl, src.Id);
                if (parsed.Channels.Count > 0)
                {
                    var oldItems = _channels.Where(c => c.PlaylistId == src.Id).ToList();
                    foreach (var old in oldItems)
                        _channels.Remove(old);

                    foreach (var ch in parsed.Channels)
                    {
                        if (favUrls.Contains(ch.StreamUrl))
                            ch.IsFavorite = true;
                        _channels.Add(ch);
                    }

                    src.ChannelCount = parsed.Channels.Count;
                    src.LastUpdated = DateTime.Now;
                }
            }
            catch
            {
                // Keep existing cached channels if network fails temporarily
            }
        }

        _onPlaylistsUpdated(null);
        StatusText.Text = "All web playlists refreshed.";
    }

    private void RemoveSinglePlaylistBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PlaylistSource src })
        {
            var toRemove = _channels.Where(c => c.PlaylistId == src.Id).ToList();
            foreach (var ch in toRemove)
                _channels.Remove(ch);

            _playlists.Remove(src);
            _onPlaylistsUpdated(null);
            UpdateStatusSummary();
        }
    }

    private void ClearAllPlaylistsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_playlists.Count == 0 && _channels.Count == 0)
            return;

        var res = MessageBox.Show(
            "Are you sure you want to CLEAR ALL playlists and channels?\n(Your app settings and schedules will be preserved.)",
            "Confirm Clear Playlist",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (res == MessageBoxResult.Yes)
        {
            _channels.Clear();
            _playlists.Clear();
            _onPlaylistsUpdated(null);
            StatusText.Text = "All playlists and channels cleared.";
        }
    }

    private void RestoreSamplesBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_playlists.Any(p => p.Id == "sample-starter"))
        {
            StatusText.Text = "Starter sample playlist is already loaded.";
            return;
        }

        var temp = new PersistedState();
        StorageService.PopulateSampleChannels(temp);
        foreach (var p in temp.Playlists) _playlists.Add(p);
        foreach (var c in temp.Channels) _channels.Add(c);
        _onPlaylistsUpdated(null);
        UpdateStatusSummary();
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
}
