using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using StreamPulse.Models;
using StreamPulse.Services;
using StreamPulse.Views;
using Forms = System.Windows.Forms;

namespace StreamPulse;

public partial class MainWindow : Window
{
    private readonly StorageService _storage = new();
    private readonly M3uParserService _m3uParser = new();
    private readonly EpgService _epgService = new();
    private readonly ScheduleService _scheduleService;
    private readonly DispatcherTimer _autoRefreshTimer;

    private readonly PersistedState _state;
    private readonly ObservableCollection<PlaylistSource> _playlists;
    private readonly ObservableCollection<ChannelItem> _channels;
    private readonly ObservableCollection<ScheduleEntry> _schedules;
    private readonly ICollectionView _channelsView;

    private MiniPlayerWindow? _miniWindow;
    private Forms.NotifyIcon? _trayIcon;
    private bool _isRealExit;

    // Fullscreen & Compact Mode state tracking
    private bool _isFullscreen;
    private bool _isCompactMainMode;
    private WindowState _prevWindowState = WindowState.Normal;
    private double _prevWidth = 1320;
    private double _prevHeight = 800;

    public MainWindow()
    {
        InitializeComponent();

        _state = _storage.LoadState();
        _playlists = new ObservableCollection<PlaylistSource>(_state.Playlists);
        _channels = new ObservableCollection<ChannelItem>(_state.Channels);
        _schedules = new ObservableCollection<ScheduleEntry>(_state.Schedules);

        // Apply saved Dark/Light theme
        App.ApplyTheme(_state.Settings.IsDarkTheme);
        UpdateThemeButtonLabel();

        _channelsView = CollectionViewSource.GetDefaultView(_channels);
        _channelsView.Filter = FilterChannelPredicate;
        ChannelListBox.ItemsSource = _channelsView;

        // Wire Main Player Engine events & saved audio settings
        MainVolumeSlider.Value = _state.Settings.MainVolume;
        MainPlayerEngine.Volume = _state.Settings.MainVolume;
        MainPlayerEngine.IsMuted = _state.Settings.MainMuted;
        ApplySettingsToEngines();
        UpdateMainMuteButton();

        MainPlayerEngine.StatusChanged += (_, msg) => NowPlayingSubText.Text = msg;
        MainPlayerEngine.NowPlayingMetadataChanged += (_, meta) => NowPlayingSubText.Text = $"♪ Now Playing: {meta}";
        MainPlayerEngine.EngineChanged += (_, eng) => LiveEngineChipText.Text = eng;

        // Initialize Scheduler (runs even when app is minimized to tray!)
        _scheduleService = new ScheduleService(
            () => _schedules.ToList(),
            () => _channels.ToList(),
            SaveAllState);
        _scheduleService.ScheduleTriggered += ScheduleService_ScheduleTriggered;
        _scheduleService.ScheduleEnded += ScheduleService_ScheduleEnded;

        // Playlist Auto-Refresh background timer (checks every 5 minutes)
        _autoRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        _autoRefreshTimer.Tick += AutoRefreshTimer_Tick;

        InitializeSystemTrayIcon();
        RefreshGroupDropdown();
        UpdateChannelCountLabel();

        Loaded += MainWindow_Loaded;
        StateChanged += MainWindow_StateChanged;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _scheduleService.Start();
        _autoRefreshTimer.Start();

        // Auto-load saved XMLTV URL in background if configured
        if (!string.IsNullOrWhiteSpace(_state.Settings.GlobalEpgXmltvUrl))
        {
            _ = Task.Run(async () =>
            {
                try { await _epgService.LoadXmltvFromUrlAsync(_state.Settings.GlobalEpgXmltvUrl); } catch { }
            });
        }

        // Remember & auto-select (or resume) Last Played Channel
        if (!string.IsNullOrWhiteSpace(_state.Settings.LastMainChannelId))
        {
            var last = _channels.FirstOrDefault(c => c.Id == _state.Settings.LastMainChannelId);
            if (last != null)
            {
                ChannelListBox.SelectedItem = last;
                NowPlayingChannelText.Text = $"Last Watched: {last.Name}";
                NowPlayingSubText.Text = "Press Enter or click ▶ to resume playback.";
                await PlayOnMainAsync(last);
            }
        }
    }

    // ==================== SYSTEM TRAY & BACKGROUND PLAYBACK ====================
    private void InitializeSystemTrayIcon()
    {
        try
        {
            _trayIcon = new Forms.NotifyIcon
            {
                Text = "StreamPulse TV & Radio (Background Active)",
                Visible = true
            };

            var iconStream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"))?.Stream;
            if (iconStream != null)
                _trayIcon.Icon = new System.Drawing.Icon(iconStream);

            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Open StreamPulse", null, (_, _) => Dispatcher.Invoke(RestoreFromTray));
            menu.Items.Add("Toggle Mini TV (PiP)", null, (_, _) => Dispatcher.Invoke(() => ToggleMiniPlayer_Click(this, new RoutedEventArgs())));
            menu.Items.Add("Mute / Unmute Main", null, (_, _) => Dispatcher.Invoke(() => MuteMainBtn_Click(this, new RoutedEventArgs())));
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Exit Completely", null, (_, _) => Dispatcher.Invoke(RealShutdown));

            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(RestoreFromTray);
        }
        catch
        {
            // Tray icon non-fatal fallback
        }
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized && _state.Settings.MinimizeToTrayForBackgroundPlay)
        {
            // Keep audio/radio & scheduler alive cleanly in background!
            ShowInTaskbar = false;
            _trayIcon?.ShowBalloonTip(1800, "StreamPulse Running in Background",
                "Audio playback & scheduled TV/Radio timers remain active. Double-click tray icon to restore.",
                Forms.ToolTipIcon.Info);
        }
    }

    private void RestoreFromTray()
    {
        ShowInTaskbar = true;
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    // ==================== CHANNEL PLAYBACK & DUAL PiP ====================
    public async Task PlayOnMainAsync(ChannelItem channel, bool forceVlc = false)
    {
        _state.Settings.LastMainChannelId = channel.Id;
        NowPlayingChannelText.Text = channel.Name;

        var liveProg = _epgService.GetCurrentProgram(channel);
        NowPlayingSubText.Text = liveProg != null
            ? $"Live Now: {liveProg.Title} ({liveProg.TimeRange})"
            : $"{channel.CategoryBadge} • {channel.Group}";

        SaveAllState();
        await MainPlayerEngine.PlayChannelAsync(channel, forceVlc);

        if (_isFullscreen)
            _miniWindow?.EnsureAboveFullscreen();
    }

    public async Task PlayOnMiniAsync(ChannelItem channel, bool forceVlc = false)
    {
        EnsureMiniWindowCreated();
        await _miniWindow!.PlayChannelInMiniAsync(channel, forceVlc);
        SaveAllState();
    }

    private void EnsureMiniWindowCreated()
    {
        if (_miniWindow != null) return;

        _miniWindow = new MiniPlayerWindow(_channels, _state.Settings);
        _miniWindow.SwapRequested += async (_, _) => await SwapChannelsAsync();
    }

    private async Task SwapChannelsAsync()
    {
        EnsureMiniWindowCreated();
        var mainCh = MainPlayerEngine.CurrentChannel;
        var miniCh = _miniWindow!.CurrentChannel;

        if (mainCh == null && miniCh == null) return;

        if (mainCh != null && miniCh != null)
        {
            await PlayOnMainAsync(miniCh);
            await PlayOnMiniAsync(mainCh);
        }
        else if (mainCh != null)
        {
            MainPlayerEngine.Stop();
            await PlayOnMiniAsync(mainCh);
        }
        else if (miniCh != null)
        {
            _miniWindow.MiniPlayerEngine.Stop();
            await PlayOnMainAsync(miniCh);
        }
    }

    // ==================== FULLSCREEN & COMPACT MINI MODE ====================
    private void ToggleFullscreen()
    {
        if (!_isFullscreen)
        {
            _prevWindowState = WindowState;
            _isFullscreen = true;

            TopToolbarRow.Height = new GridLength(0);
            TopToolbarBorder.Visibility = Visibility.Collapsed;
            SidebarColumn.Width = new GridLength(0);
            SidebarBorder.Visibility = Visibility.Collapsed;
            TransportBarRow.Height = new GridLength(0);
            TransportBarBorder.Visibility = Visibility.Collapsed;

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Normal; // Required before Maximized on WPF borderless windows to cover taskbar cleanly
            WindowState = WindowState.Maximized;

            // Keep Mini Floating TV visible ON TOP of Fullscreen Main TV!
            _miniWindow?.EnsureAboveFullscreen();
        }
        else
        {
            ExitFullscreen();
        }
    }

    private void ExitFullscreen()
    {
        if (!_isFullscreen) return;
        _isFullscreen = false;

        WindowStyle = WindowStyle.SingleBorderWindow;
        ResizeMode = ResizeMode.CanResize;
        WindowState = _prevWindowState == WindowState.Minimized ? WindowState.Normal : _prevWindowState;

        if (!_isCompactMainMode)
        {
            TopToolbarRow.Height = new GridLength(56);
            TopToolbarBorder.Visibility = Visibility.Visible;
            SidebarColumn.Width = new GridLength(355);
            SidebarBorder.Visibility = Visibility.Visible;
        }
        TransportBarRow.Height = new GridLength(66);
        TransportBarBorder.Visibility = Visibility.Visible;

        _miniWindow?.EnsureAboveFullscreen();
    }

    private void ToggleCompactMainMode_Click(object sender, RoutedEventArgs e)
    {
        if (_isFullscreen) ExitFullscreen();

        _isCompactMainMode = !_isCompactMainMode;
        if (_isCompactMainMode)
        {
            _prevWidth = Width;
            _prevHeight = Height;
            WindowState = WindowState.Normal;

            TopToolbarRow.Height = new GridLength(0);
            TopToolbarBorder.Visibility = Visibility.Collapsed;
            SidebarColumn.Width = new GridLength(0);
            SidebarBorder.Visibility = Visibility.Collapsed;

            MinWidth = 420;
            MinHeight = 280;
            Width = 520;
            Height = 340;
            CompactMiniModeBtn.Content = "🗖 Full UI";
        }
        else
        {
            TopToolbarRow.Height = new GridLength(56);
            TopToolbarBorder.Visibility = Visibility.Visible;
            SidebarColumn.Width = new GridLength(355);
            SidebarBorder.Visibility = Visibility.Visible;

            MinWidth = 960;
            MinHeight = 600;
            Width = Math.Max(960, _prevWidth);
            Height = Math.Max(600, _prevHeight);
            CompactMiniModeBtn.Content = "🗗 Mini Mode";
        }
    }

    // ==================== SCHEDULER EVENTS ====================
    private async void ScheduleService_ScheduleTriggered(object? sender, ScheduleTriggeredEventArgs e)
    {
        if (e.Schedule.TargetPlayer == ScheduleTargetPlayer.MiniPlayer)
        {
            await PlayOnMiniAsync(e.Channel);
        }
        else
        {
            await PlayOnMainAsync(e.Channel);
        }

        _trayIcon?.ShowBalloonTip(2500, $"Scheduled Broadcast Started ({e.Schedule.PriorityBadge})",
            $"Now playing '{e.Channel.Name}' on {e.Schedule.TargetDisplay}", Forms.ToolTipIcon.Info);
    }

    private void ScheduleService_ScheduleEnded(object? sender, ScheduleEndedEventArgs e)
    {
        if (e.Schedule.TargetPlayer == ScheduleTargetPlayer.MiniPlayer)
            _miniWindow?.MiniPlayerEngine.Stop();
        else
            MainPlayerEngine.Stop();

        NowPlayingSubText.Text = $"Scheduled slot '{e.Schedule.Title}' completed.";
    }

    // ==================== AUTO-REFRESH PLAYLISTS ====================
    private async void AutoRefreshTimer_Tick(object? sender, EventArgs e)
    {
        var now = DateTime.Now;
        var dueSources = _playlists
            .Where(p => p.IsWebUrl && p.AutoRefresh && (now - p.LastUpdated).TotalMinutes >= p.RefreshIntervalMinutes)
            .ToList();

        if (dueSources.Count == 0) return;

        foreach (var src in dueSources)
        {
            try
            {
                var favs = _channels
                    .Where(c => c.PlaylistId == src.Id && c.IsFavorite)
                    .Select(c => c.StreamUrl)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                var parsed = await _m3uParser.ParseFromUrlAsync(src.SourcePathOrUrl, src.Id);
                if (parsed.Channels.Count > 0)
                {
                    var oldItems = _channels.Where(c => c.PlaylistId == src.Id).ToList();
                    foreach (var old in oldItems) _channels.Remove(old);
                    foreach (var ch in parsed.Channels)
                    {
                        if (favs.Contains(ch.StreamUrl)) ch.IsFavorite = true;
                        _channels.Add(ch);
                    }
                    src.ChannelCount = parsed.Channels.Count;
                    src.LastUpdated = now;
                }
            }
            catch { }
        }

        RefreshGroupDropdown();
        _channelsView.Refresh();
        UpdateChannelCountLabel();
        SaveAllState();
    }

    // ==================== FILTERING, GROUPS & SEARCH ====================
    private bool FilterChannelPredicate(object obj)
    {
        if (obj is not ChannelItem ch) return false;

        if (TabTvBtn.IsChecked == true && ch.Category != MediaCategory.TV)
            return false;
        if (TabRadioBtn.IsChecked == true && ch.Category != MediaCategory.Radio)
            return false;
        if (TabFavBtn.IsChecked == true && !ch.IsFavorite)
            return false;

        if (GroupFilterCombo.SelectedItem is string grp && grp != "All Groups")
        {
            if (!string.Equals(ch.Group, grp, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        var q = SearchBox?.Text?.Trim();
        if (!string.IsNullOrEmpty(q))
        {
            return ch.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   ch.Group.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   ch.Country.Contains(q, StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private void RefreshGroupDropdown()
    {
        var current = GroupFilterCombo.SelectedItem as string ?? "All Groups";
        var groups = new List<string> { "All Groups" };
        groups.AddRange(_channels
            .Select(c => c.Group)
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g));

        GroupFilterCombo.ItemsSource = groups;
        GroupFilterCombo.SelectedItem = groups.Contains(current) ? current : "All Groups";
    }

    private void UpdateChannelCountLabel()
    {
        int visible = _channelsView.Cast<object>().Count();
        ChannelCountText.Text = $"{visible} shown (of {_channels.Count} total)";
    }

    private void FilterTab_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _channelsView.Refresh();
        UpdateChannelCountLabel();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        _channelsView.Refresh();
        UpdateChannelCountLabel();
    }

    private void GroupFilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        _channelsView.Refresh();
        UpdateChannelCountLabel();
    }

    // ==================== UI BUTTON HANDLERS ====================
    private async void ChannelListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ChannelListBox.SelectedItem is ChannelItem ch)
            await PlayOnMainAsync(ch);
    }

    private async void PlayChannelMainBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ChannelItem ch })
            await PlayOnMainAsync(ch);
    }

    private async void PlayChannelMiniBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ChannelItem ch })
            await PlayOnMiniAsync(ch);
    }

    private void ToggleFavoriteBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ChannelItem ch })
        {
            ch.IsFavorite = !ch.IsFavorite;
            _channelsView.Refresh();
            SaveAllState();
        }
    }

    private async void QuickPlayUrl_Click(object sender, RoutedEventArgs e)
    {
        var url = QuickUrlInput.Text.Trim();
        if (string.IsNullOrWhiteSpace(url)) return;

        try
        {
            NowPlayingSubText.Text = "Loading URL...";
            var src = new PlaylistSource
            {
                Name = YouTubeStreamResolver.IsYouTubeUrl(url) ? "YouTube Live" : "Quick Web Load",
                SourcePathOrUrl = url,
                IsWebUrl = true,
                AutoRefresh = true
            };

            var parsed = await _m3uParser.ParseFromUrlAsync(url, src.Id);
            if (parsed.Channels.Count == 0)
            {
                MessageBox.Show("No playable streams found at that link.", "Quick Load", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            src.ChannelCount = parsed.Channels.Count;
            _playlists.Add(src);
            foreach (var ch in parsed.Channels)
                _channels.Add(ch);

            QuickUrlInput.Clear();
            OnPlaylistsChanged(parsed.DiscoveredXmltvUrl);
            await PlayOnMainAsync(parsed.Channels[0]);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not load stream/playlist URL:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void QuickClearPlaylist_Click(object sender, RoutedEventArgs e)
    {
        if (_channels.Count == 0 && _playlists.Count == 0)
        {
            MessageBox.Show("Playlist is already empty.", "Clear Playlist", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var confirm = MessageBox.Show(
            "Do you want to clear all loaded channels and playlists now?",
            "Clear Playlist",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm == MessageBoxResult.Yes)
        {
            MainPlayerEngine.Stop();
            _miniWindow?.MiniPlayerEngine.Stop();
            _channels.Clear();
            _playlists.Clear();
            OnPlaylistsChanged(null);
            NowPlayingChannelText.Text = "Playlist Cleared";
            NowPlayingSubText.Text = "Click '📂 Playlists' or paste an M3U / YouTube URL above to load channels.";
        }
    }

    private void OpenPlaylistManager_Click(object sender, RoutedEventArgs e)
    {
        var win = new PlaylistManagerWindow(_playlists, _channels, _m3uParser, OnPlaylistsChanged)
        {
            Owner = this
        };
        win.ShowDialog();
    }

    private void OnPlaylistsChanged(string? discoveredEpgUrl)
    {
        if (!string.IsNullOrWhiteSpace(discoveredEpgUrl) && string.IsNullOrWhiteSpace(_state.Settings.GlobalEpgXmltvUrl))
        {
            _state.Settings.GlobalEpgXmltvUrl = discoveredEpgUrl;
            _ = Task.Run(async () =>
            {
                try { await _epgService.LoadXmltvFromUrlAsync(discoveredEpgUrl); } catch { }
            });
        }

        RefreshGroupDropdown();
        _channelsView.Refresh();
        UpdateChannelCountLabel();
        SaveAllState();
    }

    private void OpenScheduler_Click(object sender, RoutedEventArgs e)
    {
        var win = new ScheduleManagerWindow(_schedules, _channels, () =>
        {
            SaveAllState();
            _scheduleService.EvaluateSchedules();
        })
        {
            Owner = this
        };
        win.ShowDialog();
    }

    private void OpenEpgGuide_Click(object sender, RoutedEventArgs e)
    {
        var win = new EpgGuideWindow(
            _channels,
            _schedules,
            _epgService,
            _state.Settings,
            MainPlayerEngine.CurrentChannel ?? ChannelListBox.SelectedItem as ChannelItem,
            SaveAllState)
        {
            Owner = this
        };
        win.ShowDialog();
    }

    private async void ToggleMiniPlayer_Click(object sender, RoutedEventArgs e)
    {
        EnsureMiniWindowCreated();
        if (_miniWindow!.IsVisible)
        {
            _miniWindow.MiniPlayerEngine.Stop();
            _miniWindow.Hide();
        }
        else
        {
            _miniWindow.Show();
            _miniWindow.EnsureAboveFullscreen();

            if (_miniWindow.CurrentChannel == null && _channels.Count > 0)
            {
                var pick = !string.IsNullOrWhiteSpace(_state.Settings.LastMiniChannelId)
                    ? _channels.FirstOrDefault(c => c.Id == _state.Settings.LastMiniChannelId)
                    : _channels.FirstOrDefault(c => c != MainPlayerEngine.CurrentChannel) ?? _channels[0];

                if (pick != null)
                    await _miniWindow.PlayChannelInMiniAsync(pick);
            }
        }
    }

    private void ToggleTheme_Click(object sender, RoutedEventArgs e)
    {
        _state.Settings.IsDarkTheme = !_state.Settings.IsDarkTheme;
        App.ApplyTheme(_state.Settings.IsDarkTheme);
        UpdateThemeButtonLabel();
        SaveAllState();
    }

    private void UpdateThemeButtonLabel()
    {
        ThemeToggleBtn.Content = _state.Settings.IsDarkTheme ? "☀ Light" : "🌙 Dark";
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        var win = new SettingsWindow(_state.Settings) { Owner = this };
        if (win.ShowDialog() == true)
        {
            ApplySettingsToEngines();
            SaveAllState();
        }
    }

    private void ApplySettingsToEngines()
    {
        Topmost = _state.Settings.AlwaysOnTopMain;
        AlwaysOnTopToggle.IsChecked = _state.Settings.AlwaysOnTopMain;

        MainPlayerEngine.EnginePreference = _state.Settings.EnginePreference;
        MainPlayerEngine.AutoReconnect = _state.Settings.AutoReconnect;
        MainPlayerEngine.ReconnectDelaySeconds = _state.Settings.ReconnectDelaySeconds;
        MainPlayerEngine.CustomExternalVlcPath = _state.Settings.ExternalVlcPath;

        if (_miniWindow != null)
        {
            _miniWindow.MiniPlayerEngine.EnginePreference = _state.Settings.EnginePreference;
            _miniWindow.MiniPlayerEngine.AutoReconnect = _state.Settings.AutoReconnect;
            _miniWindow.MiniPlayerEngine.ReconnectDelaySeconds = _state.Settings.ReconnectDelaySeconds;
            _miniWindow.MiniPlayerEngine.CustomExternalVlcPath = _state.Settings.ExternalVlcPath;
        }
    }

    // ==================== TRANSPORT BAR CONTROLS ====================
    private async void PrevMainChannel_Click(object sender, RoutedEventArgs e) => await StepChannelAsync(-1);
    private async void NextMainChannel_Click(object sender, RoutedEventArgs e) => await StepChannelAsync(+1);

    private async Task StepChannelAsync(int delta)
    {
        var visibleList = _channelsView.Cast<ChannelItem>().ToList();
        if (visibleList.Count == 0) return;

        int currentIdx = MainPlayerEngine.CurrentChannel != null
            ? visibleList.IndexOf(MainPlayerEngine.CurrentChannel)
            : 0;
        int nextIdx = (currentIdx + delta + visibleList.Count) % visibleList.Count;
        ChannelListBox.SelectedItem = visibleList[nextIdx];
        ChannelListBox.ScrollIntoView(visibleList[nextIdx]);
        await PlayOnMainAsync(visibleList[nextIdx]);
    }

    private void StopMainChannel_Click(object sender, RoutedEventArgs e)
    {
        MainPlayerEngine.Stop();
        NowPlayingSubText.Text = "Playback stopped.";
    }

    private void MainVolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        int vol = (int)Math.Round(e.NewValue);
        MainPlayerEngine.Volume = vol;
        MainVolumeLabel.Text = $"{vol}%";
        _state.Settings.MainVolume = vol;
    }

    private void MuteMainBtn_Click(object sender, RoutedEventArgs e)
    {
        MainPlayerEngine.IsMuted = !MainPlayerEngine.IsMuted;
        _state.Settings.MainMuted = MainPlayerEngine.IsMuted;
        UpdateMainMuteButton();
        SaveAllState();
    }

    private void UpdateMainMuteButton()
    {
        MuteMainBtn.Content = MainPlayerEngine.IsMuted ? "🔇" : "🔊";
    }

    private async void SwapMainAndMini_Click(object sender, RoutedEventArgs e) => await SwapChannelsAsync();

    private void ForceEmbeddedVlc_Click(object sender, RoutedEventArgs e)
    {
        if (MainPlayerEngine.CurrentChannel == null) return;
        MainPlayerEngine.ForceSwitchToVlc();
    }

    private void OpenExternalVlc_Click(object sender, RoutedEventArgs e)
    {
        if (MainPlayerEngine.CurrentChannel == null)
        {
            MessageBox.Show("Play or select a channel first.", "External VLC", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!MainPlayerEngine.OpenInExternalVlcApp())
        {
            MessageBox.Show(
                "External VLC Media Player (vlc.exe) was not found in Program Files.\nNote: Embedded LibVLC is already built inside StreamPulse ('⚡ Force VLC'), or you can set a custom vlc.exe path in Settings.",
                "External VLC Not Found",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private void AlwaysOnTopToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        bool onTop = AlwaysOnTopToggle.IsChecked == true;
        Topmost = onTop;
        _state.Settings.AlwaysOnTopMain = onTop;
        SaveAllState();
    }

    private void ToggleFullscreen_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();

    private void VideoContainer_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
            ToggleFullscreen();
    }

    // ==================== KEYBOARD SHORTCUTS ====================
    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Do not hijack typing inside TextBoxes
        if (Keyboard.FocusedElement is TextBox)
        {
            if (e.Key == Key.Escape)
                Keyboard.ClearFocus();
            return;
        }

        switch (e.Key)
        {
            case Key.F11:
            case Key.F:
                ToggleFullscreen();
                e.Handled = true;
                break;

            case Key.Escape:
                if (_isFullscreen)
                {
                    ExitFullscreen();
                    e.Handled = true;
                }
                break;

            case Key.M:
                MuteMainBtn_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;

            case Key.P:
                ToggleMiniPlayer_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;

            case Key.S:
                await SwapChannelsAsync();
                e.Handled = true;
                break;

            case Key.V:
                ForceEmbeddedVlc_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;

            case Key.Up:
                MainVolumeSlider.Value = Math.Min(100, MainVolumeSlider.Value + 5);
                e.Handled = true;
                break;

            case Key.Down:
                MainVolumeSlider.Value = Math.Max(0, MainVolumeSlider.Value - 5);
                e.Handled = true;
                break;

            case Key.PageUp:
                await StepChannelAsync(-1);
                e.Handled = true;
                break;

            case Key.PageDown:
                await StepChannelAsync(+1);
                e.Handled = true;
                break;
        }
    }

    // ==================== PERSISTENCE & CLEAN SHUTDOWN ====================
    private void SaveAllState()
    {
        _state.Playlists = _playlists.ToList();
        _state.Channels = _channels.ToList();
        _state.Schedules = _schedules.ToList();
        _storage.SaveState(_state);
    }

    private void RealShutdown()
    {
        _isRealExit = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _scheduleService.Stop();
        _autoRefreshTimer.Stop();
        SaveAllState();

        MainPlayerEngine.Stop();
        _miniWindow?.ShutdownClose();

        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        if (!_isRealExit)
            _isRealExit = true;

        base.OnClosing(e);
    }
}
