using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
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
using Point = System.Windows.Point;

namespace StreamPulse;

public partial class MainWindow : Window
{
    private readonly StorageService _storage = new();
    private readonly M3uParserService _m3uParser = new();
    private readonly EpgService _epgService = new();
    private readonly ScheduleService _scheduleService;
    private readonly DispatcherTimer _autoRefreshTimer;

    // Smooth 60fps Cinema Auto-Hide & Drawer Slide Engine
    private readonly DispatcherTimer _autoHideIdleTimer;
    private readonly DispatcherTimer _slideAnimTimer;
    private double _panelSlideProgress = 1.0; // 1.0 = Fully Open, 0.0 = Fully Hidden
    private double _panelSlideTarget = 1.0;
    private bool _hasActivePlaybackForAutoHide;
    private Point _lastWindowMousePos;

    private const double DrawerExpandedWidth = 345.0;
    private const double TopBarExpandedHeight = 56.0;
    private const double BottomBarExpandedHeight = 64.0;

    private readonly PersistedState _state;
    private readonly ObservableCollection<PlaylistSource> _playlists;
    private readonly ObservableCollection<ChannelItem> _channels;
    private readonly ObservableCollection<ScheduleEntry> _schedules;
    private readonly ICollectionView _channelsView;

    private MiniPlayerWindow? _miniWindow;
    private Forms.NotifyIcon? _trayIcon;

    private bool _isFullscreen;
    private WindowState _prevWindowState = WindowState.Normal;

    public MainWindow()
    {
        InitializeComponent();

        _state = _storage.LoadState();
        _playlists = new ObservableCollection<PlaylistSource>(_state.Playlists);
        _channels = new ObservableCollection<ChannelItem>(_state.Channels);
        _schedules = new ObservableCollection<ScheduleEntry>(_state.Schedules);

        App.ApplyTheme(_state.Settings.IsDarkTheme);
        UpdateThemeButtonLabel();

        _channelsView = CollectionViewSource.GetDefaultView(_channels);
        _channelsView.Filter = FilterChannelPredicate;
        ChannelListBox.ItemsSource = _channelsView;

        MainVolumeSlider.Value = _state.Settings.MainVolume;
        MainPlayerEngine.Volume = _state.Settings.MainVolume;
        MainPlayerEngine.IsMuted = _state.Settings.MainMuted;
        ApplySettingsToEngines();
        UpdateMainMuteButton();

        MainPlayerEngine.StatusChanged += (_, msg) => NowPlayingSubText.Text = msg;
        MainPlayerEngine.NowPlayingMetadataChanged += (_, meta) => NowPlayingSubText.Text = $"♪ Now Playing: {meta}";
        MainPlayerEngine.EngineChanged += (_, eng) => LiveEngineChipText.Text = eng;

        // Mouse/Click inside LibVLC VideoView immediately slides menus back out!
        MainPlayerEngine.UserInteracted += (_, _) => RevealMenusAndResetAutoHideTimer();
        MainPlayerEngine.SurfaceDoubleClicked += (_, _) => ToggleFullscreen();
        MainPlayerEngine.PlaybackStartedSuccessfully += (_, _) =>
        {
            _hasActivePlaybackForAutoHide = true;
            RestartAutoHideCountdown(seconds: 2.6);
        };

        // Smooth 60 FPS animation timer for sliding Right Channel Drawer + Top/Bottom Bars
        _slideAnimTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _slideAnimTimer.Tick += SlideAnimTimer_Tick;

        // Idle timer: hides panels after channel starts playing
        _autoHideIdleTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(3.0)
        };
        _autoHideIdleTimer.Tick += AutoHideIdleTimer_Tick;

        // Initialize Scheduler (runs even when minimized)
        _scheduleService = new ScheduleService(
            () => _schedules.ToList(),
            () => _channels.ToList(),
            SaveAllState);
        _scheduleService.ScheduleTriggered += ScheduleService_ScheduleTriggered;
        _scheduleService.ScheduleEnded += ScheduleService_ScheduleEnded;

        _autoRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        _autoRefreshTimer.Tick += AutoRefreshTimer_Tick;

        InitializeSystemTrayIcon();
        RefreshGroupDropdown();
        UpdateChannelCountLabel();

        Loaded += MainWindow_Loaded;
        StateChanged += MainWindow_StateChanged;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        // When app first opens, ALL menus & channel library are 100% displayed!
        ShowMenusImmediately();

        _scheduleService.Start();
        _autoRefreshTimer.Start();

        if (!string.IsNullOrWhiteSpace(_state.Settings.GlobalEpgXmltvUrl))
        {
            _ = Task.Run(async () =>
            {
                try { await _epgService.LoadXmltvFromUrlAsync(_state.Settings.GlobalEpgXmltvUrl); } catch { }
            });
        }

        // Select last played channel so user sees everything clearly on startup; ready to click or resume
        if (!string.IsNullOrWhiteSpace(_state.Settings.LastMainChannelId))
        {
            var last = _channels.FirstOrDefault(c => c.Id == _state.Settings.LastMainChannelId);
            if (last != null)
            {
                ChannelListBox.SelectedItem = last;
                ChannelListBox.ScrollIntoView(last);
                NowPlayingChannelText.Text = $"Last Channel: {last.Name}";
                NowPlayingSubText.Text = "Select any channel or click '▶ Main Play' to watch.";
            }
        }
        else if (_channels.Count > 0)
        {
            ChannelListBox.SelectedIndex = 0;
        }
    }

    // ==================== CINEMA AUTO-HIDE & SMOOTH SIDE-DRAWER SLIDE ====================
    private void ShowMenusImmediately()
    {
        _panelSlideTarget = 1.0;
        if (!_slideAnimTimer.IsEnabled)
            _slideAnimTimer.Start();
    }

    private void HideMenusSmoothly()
    {
        if (KeepPanelsOpenBtn.IsChecked == true) return;
        if (GroupFilterCombo.IsDropDownOpen || SearchBox.IsKeyboardFocusWithin || QuickUrlInput.IsKeyboardFocusWithin)
            return;

        _panelSlideTarget = 0.0;
        if (!_slideAnimTimer.IsEnabled)
            _slideAnimTimer.Start();
    }

    private void RevealMenusAndResetAutoHideTimer()
    {
        ShowMenusImmediately();
        if (_hasActivePlaybackForAutoHide)
            RestartAutoHideCountdown(seconds: 3.5);
    }

    private void RestartAutoHideCountdown(double seconds = 3.2)
    {
        _autoHideIdleTimer.Stop();
        _autoHideIdleTimer.Interval = TimeSpan.FromSeconds(seconds);
        _autoHideIdleTimer.Start();
    }

    private void AutoHideIdleTimer_Tick(object? sender, EventArgs e)
    {
        _autoHideIdleTimer.Stop();
        if (!_hasActivePlaybackForAutoHide || !MainPlayerEngine.IsPlaying)
            return;

        // If user is currently hovering inside the right channel drawer or top/bottom bars, wait a bit more
        if (SidebarBorder.IsMouseOver || TopToolbarBorder.IsMouseOver || TransportBarBorder.IsMouseOver)
        {
            RestartAutoHideCountdown(seconds: 2.5);
            return;
        }

        HideMenusSmoothly();
    }

    private void SlideAnimTimer_Tick(object? sender, EventArgs e)
    {
        double diff = _panelSlideTarget - _panelSlideProgress;
        if (Math.Abs(diff) < 0.008)
        {
            _panelSlideProgress = _panelSlideTarget;
            ApplySlideLayout(_panelSlideProgress);
            _slideAnimTimer.Stop();
            return;
        }

        // Smooth cubic ease interpolation
        _panelSlideProgress += diff * 0.24;
        ApplySlideLayout(_panelSlideProgress);
    }

    private void ApplySlideLayout(double p)
    {
        p = Math.Clamp(p, 0.0, 1.0);

        // Right Channel Library smoothly slides into/out of the right edge while LibVLC resizes seamlessly!
        RightDrawerColumn.Width = new GridLength(DrawerExpandedWidth * p);
        SidebarBorder.Opacity = p;
        SidebarBorder.Visibility = p <= 0.01 ? Visibility.Collapsed : Visibility.Visible;

        // Top & Bottom bars smoothly retract vertically (even in Fullscreen, moving mouse brings them out!)
        TopToolbarRow.Height = new GridLength(TopBarExpandedHeight * p);
        TopToolbarBorder.Opacity = p;
        TopToolbarBorder.Visibility = p <= 0.01 ? Visibility.Collapsed : Visibility.Visible;

        TransportBarRow.Height = new GridLength(BottomBarExpandedHeight * p);
        TransportBarBorder.Opacity = p;
        TransportBarBorder.Visibility = p <= 0.01 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Window_MouseEnter(object sender, MouseEventArgs e)
    {
        RevealMenusAndResetAutoHideTimer();
    }

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_hasActivePlaybackForAutoHide && MainPlayerEngine.IsPlaying)
        {
            RestartAutoHideCountdown(seconds: 1.0);
        }
    }

    private void Window_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _lastWindowMousePos.X) > 3 || Math.Abs(pos.Y - _lastWindowMousePos.Y) > 3)
        {
            _lastWindowMousePos = pos;
            RevealMenusAndResetAutoHideTimer();
        }
    }

    private void DrawerOrBar_MouseEnter(object sender, MouseEventArgs e)
    {
        ShowMenusImmediately();
    }

    // ==================== SYSTEM TRAY & BACKGROUND PLAYBACK ====================
    private void InitializeSystemTrayIcon()
    {
        try
        {
            _trayIcon = new Forms.NotifyIcon
            {
                Text = "StreamPulse TV & Radio",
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
            menu.Items.Add("Exit Completely", null, (_, _) => Dispatcher.Invoke(Close));

            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(RestoreFromTray);
        }
        catch { }
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized && _state.Settings.MinimizeToTrayForBackgroundPlay)
        {
            ShowInTaskbar = false;
            _trayIcon?.ShowBalloonTip(1600, "StreamPulse Background Mode",
                "Audio playback & scheduled TV/Radio timers remain active.", Forms.ToolTipIcon.Info);
        }
    }

    private void RestoreFromTray()
    {
        ShowInTaskbar = true;
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
        ShowMenusImmediately();
    }

    // ==================== CHANNEL PLAYBACK & CRASH-FREE DUAL PiP ====================
    public async Task PlayOnMainAsync(ChannelItem channel, bool forceVlc = false)
    {
        _state.Settings.LastMainChannelId = channel.Id;
        NowPlayingChannelText.Text = channel.Name;
        PauseMainBtn.Content = "⏸ Pause";

        var liveProg = _epgService.GetCurrentProgram(channel);
        NowPlayingSubText.Text = liveProg != null
            ? $"Main TV playing • {liveProg.Title}"
            : $"Main TV playing • {channel.Group}";

        _hasActivePlaybackForAutoHide = true;
        RestartAutoHideCountdown(seconds: 2.2);

        SaveAllState();
        await MainPlayerEngine.PlayChannelAsync(channel, forceVlc);

        if (_isFullscreen)
            _miniWindow?.EnsureAboveFullscreen();
    }

    public async Task PlayOnMiniAsync(ChannelItem channel, bool startMuted = false)
    {
        EnsureMiniWindowCreated();
        if (startMuted)
        {
            _miniWindow!.MiniPlayerEngine.IsMuted = true;
            _state.Settings.MiniMuted = true;
            _miniWindow.MuteMiniBtn.Content = "🔇";
        }
        await _miniWindow!.PlayChannelInMiniAsync(channel, forceVlc: true);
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

    // ==================== FULLSCREEN ====================
    private void ToggleFullscreen()
    {
        if (!_isFullscreen)
        {
            _prevWindowState = WindowState;
            _isFullscreen = true;

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Normal;
            WindowState = WindowState.Maximized;

            FullscreenBtn.Content = "🗗 Exit Full";
            HideMenusSmoothly();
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
        FullscreenBtn.Content = "⛶ Fullscreen";

        RevealMenusAndResetAutoHideTimer();
        _miniWindow?.EnsureAboveFullscreen();
    }

    // ==================== SCHEDULER EVENTS ====================
    private async void ScheduleService_ScheduleTriggered(object? sender, ScheduleTriggeredEventArgs e)
    {
        if (e.Schedule.TargetPlayer == ScheduleTargetPlayer.MiniPlayer)
            await PlayOnMiniAsync(e.Channel);
        else
            await PlayOnMainAsync(e.Channel);

        _trayIcon?.ShowBalloonTip(2500, $"Scheduled Broadcast ({e.Schedule.PriorityBadge})",
            $"Playing '{e.Channel.Name}' on {e.Schedule.TargetDisplay}", Forms.ToolTipIcon.Info);
    }

    private void ScheduleService_ScheduleEnded(object? sender, ScheduleEndedEventArgs e)
    {
        if (e.Schedule.TargetPlayer == ScheduleTargetPlayer.MiniPlayer)
            _miniWindow?.MiniPlayerEngine.Stop();
        else
        {
            MainPlayerEngine.Stop();
            _hasActivePlaybackForAutoHide = false;
            ShowMenusImmediately();
        }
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

    // ==================== FILTERING & SEARCH ====================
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
        ChannelCountText.Text = $"{visible} channels";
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

    // ==================== CHANNEL & BUTTON ACTIONS ====================
    private void ChannelListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Selecting highlights channel; double-clicking or clicking ▶ plays it and auto-hides menus
    }

    private async void ChannelListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ChannelListBox.SelectedItem is ChannelItem ch)
            await PlayOnMainAsync(ch);
    }

    private async void PlayChannelMainBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ChannelItem ch })
        {
            ChannelListBox.SelectedItem = ch;
            await PlayOnMainAsync(ch);
        }
    }

    private async void PlayChannelMiniBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ChannelItem ch })
        {
            await PlayOnMiniAsync(ch, startMuted: true);
        }
    }

    private async void PlaySelectedMain_Click(object sender, RoutedEventArgs e)
    {
        var ch = ChannelListBox.SelectedItem as ChannelItem ?? _channels.FirstOrDefault();
        if (ch != null)
            await PlayOnMainAsync(ch);
    }

    private async void PlaySelectedMiniMuted_Click(object sender, RoutedEventArgs e)
    {
        var ch = ChannelListBox.SelectedItem as ChannelItem
                 ?? _channels.FirstOrDefault(c => c != MainPlayerEngine.CurrentChannel)
                 ?? _channels.FirstOrDefault();
        if (ch != null)
            await PlayOnMiniAsync(ch, startMuted: true);
    }

    private void PauseMainChannel_Click(object sender, RoutedEventArgs e)
    {
        MainPlayerEngine.TogglePause();
        PauseMainBtn.Content = MainPlayerEngine.IsPaused ? "▶ Resume" : "⏸ Pause";
        if (MainPlayerEngine.IsPaused)
        {
            _autoHideIdleTimer.Stop();
            ShowMenusImmediately();
        }
        else
        {
            RestartAutoHideCountdown(seconds: 2.5);
        }
    }

    private void StopMainChannel_Click(object sender, RoutedEventArgs e)
    {
        _hasActivePlaybackForAutoHide = false;
        _autoHideIdleTimer.Stop();
        MainPlayerEngine.Stop();
        PauseMainBtn.Content = "⏸ Pause";
        NowPlayingSubText.Text = "Playback stopped.";
        ShowMenusImmediately();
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
        if (string.IsNullOrWhiteSpace(url))
        {
            OpenPlaylistManager_Click(sender, e);
            return;
        }

        try
        {
            NowPlayingSubText.Text = "Loading URL...";
            var src = new PlaylistSource
            {
                Name = YouTubeStreamResolver.IsYouTubeUrl(url) ? "YouTube Live" : "Web Playlist",
                SourcePathOrUrl = url,
                IsWebUrl = true,
                AutoRefresh = true
            };

            var parsed = await _m3uParser.ParseFromUrlAsync(url, src.Id);
            if (parsed.Channels.Count == 0)
            {
                MessageBox.Show("No playable streams found at that link.", "Load URL", MessageBoxButton.OK, MessageBoxImage.Warning);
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
            _hasActivePlaybackForAutoHide = false;
            _autoHideIdleTimer.Stop();
            MainPlayerEngine.Stop();
            _miniWindow?.MiniPlayerEngine.Stop();
            _channels.Clear();
            _playlists.Clear();
            OnPlaylistsChanged(null);
            NowPlayingChannelText.Text = "Playlist Cleared";
            NowPlayingSubText.Text = "Click '+ Import M3U' or paste a URL above to load channels.";
            ShowMenusImmediately();
        }
    }

    private void OpenPlaylistManager_Click(object sender, RoutedEventArgs e)
    {
        _autoHideIdleTimer.Stop();
        ShowMenusImmediately();
        var win = new PlaylistManagerWindow(_playlists, _channels, _m3uParser, OnPlaylistsChanged) { Owner = this };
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
        _autoHideIdleTimer.Stop();
        ShowMenusImmediately();
        var win = new ScheduleManagerWindow(_schedules, _channels, () =>
        {
            SaveAllState();
            _scheduleService.EvaluateSchedules();
        }) { Owner = this };
        win.ShowDialog();
    }

    private void OpenEpgGuide_Click(object sender, RoutedEventArgs e)
    {
        _autoHideIdleTimer.Stop();
        ShowMenusImmediately();
        var win = new EpgGuideWindow(
            _channels,
            _schedules,
            _epgService,
            _state.Settings,
            MainPlayerEngine.CurrentChannel ?? ChannelListBox.SelectedItem as ChannelItem,
            SaveAllState) { Owner = this };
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
                var pick = (ChannelListBox.SelectedItem as ChannelItem)
                           ?? (!string.IsNullOrWhiteSpace(_state.Settings.LastMiniChannelId)
                               ? _channels.FirstOrDefault(c => c.Id == _state.Settings.LastMiniChannelId)
                               : _channels.FirstOrDefault(c => c != MainPlayerEngine.CurrentChannel) ?? _channels[0]);

                if (pick != null)
                    await PlayOnMiniAsync(pick, startMuted: true);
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
        _autoHideIdleTimer.Stop();
        ShowMenusImmediately();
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

    private void ToggleFullscreen_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();

    // ==================== KEYBOARD SHORTCUTS ====================
    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        RevealMenusAndResetAutoHideTimer();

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

            case Key.Space:
                PauseMainChannel_Click(this, new RoutedEventArgs());
                e.Handled = true;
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

    private void SaveAllState()
    {
        _state.Playlists = _playlists.ToList();
        _state.Channels = _channels.ToList();
        _state.Schedules = _schedules.ToList();
        _storage.SaveState(_state);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _scheduleService.Stop();
        _autoRefreshTimer.Stop();
        _autoHideIdleTimer.Stop();
        _slideAnimTimer.Stop();
        SaveAllState();

        MainPlayerEngine.Stop();
        _miniWindow?.ShutdownClose();

        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        base.OnClosing(e);
    }
}
