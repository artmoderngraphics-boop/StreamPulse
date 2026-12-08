using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using StreamPulse.Models;
using StreamPulse.Services;
using MediaPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace StreamPulse.Controls;

public partial class DualEnginePlayerControl : UserControl
{
    private MediaPlayer? _vlcPlayer;
    private Media? _currentVlcMedia;
    private readonly YouTubeStreamResolver _ytResolver = new();
    private readonly DispatcherTimer _nativeWatchdogTimer;
    private readonly DispatcherTimer _reconnectTimer;

    private ChannelItem? _currentChannel;
    private string _resolvedUrl = string.Empty;
    private bool _usingVlc;
    private bool _isPlayingRequested;
    private int _reconnectAttempts;
    private int _volume = 80;
    private bool _isMuted;

    public PlayerEnginePreference EnginePreference { get; set; } = PlayerEnginePreference.AutoWithVlcFallback;
    public bool AutoReconnect { get; set; } = true;
    public int ReconnectDelaySeconds { get; set; } = 4;
    public int MaxReconnectAttempts { get; set; } = 12;
    public string CustomExternalVlcPath { get; set; } = string.Empty;

    public ChannelItem? CurrentChannel => _currentChannel;
    public bool IsUsingVlc => _usingVlc;
    public bool IsPlaying => _isPlayingRequested;

    public event EventHandler<string>? StatusChanged;
    public event EventHandler<string>? NowPlayingMetadataChanged;
    public event EventHandler<string>? EngineChanged;

    public DualEnginePlayerControl()
    {
        InitializeComponent();

        _nativeWatchdogTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
        _nativeWatchdogTimer.Tick += NativeWatchdogTimer_Tick;

        _reconnectTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _reconnectTimer.Tick += ReconnectTimer_Tick;

        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        EnsureVlcPlayerInitialized();
    }

    private bool EnsureVlcPlayerInitialized()
    {
        if (_vlcPlayer != null) return true;

        var libVlc = VlcHostService.GetOrCreateLibVlc();
        if (libVlc == null) return false;

        _vlcPlayer = new MediaPlayer(libVlc);
        _vlcPlayer.Playing += VlcPlayer_Playing;
        _vlcPlayer.Buffering += VlcPlayer_Buffering;
        _vlcPlayer.EncounteredError += VlcPlayer_EncounteredError;
        _vlcPlayer.EndReached += VlcPlayer_EndReached;

        VlcVideoView.MediaPlayer = _vlcPlayer;
        ApplyVolumeToEngines();
        return true;
    }

    public int Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 100);
            ApplyVolumeToEngines();
        }
    }

    public bool IsMuted
    {
        get => _isMuted;
        set
        {
            _isMuted = value;
            ApplyVolumeToEngines();
        }
    }

    private void ApplyVolumeToEngines()
    {
        Dispatcher.InvokeAsync(() =>
        {
            NativePlayer.IsMuted = _isMuted;
            NativePlayer.Volume = _volume / 100.0;

            if (_vlcPlayer != null)
            {
                _vlcPlayer.Mute = _isMuted;
                _vlcPlayer.Volume = _volume;
            }
        });
    }

    public async Task PlayChannelAsync(ChannelItem channel, bool forceVlcOverride = false)
    {
        StopInternal(clearChannel: false);

        _currentChannel = channel;
        _isPlayingRequested = true;
        _reconnectAttempts = 0;

        IdleOverlay.Visibility = Visibility.Collapsed;
        ConfigureRadioOverlay(channel);
        ShowBanner($"Loading {channel.Name}...");
        StatusChanged?.Invoke(this, $"Connecting to {channel.Name}...");

        string urlToPlay = channel.StreamUrl.Trim();

        // Resolve YouTube Live or Video URLs cleanly
        if (YouTubeStreamResolver.IsYouTubeUrl(urlToPlay))
        {
            ShowBanner("Resolving YouTube Live stream...");
            var (resolved, ytTitle) = await _ytResolver.ResolveLiveOrVideoUrlAsync(urlToPlay);
            urlToPlay = resolved;
            if (!string.IsNullOrWhiteSpace(ytTitle))
            {
                NowPlayingMetadataChanged?.Invoke(this, ytTitle);
                if (channel.IsRadio) RadioNowPlayingText.Text = ytTitle;
            }
        }

        _resolvedUrl = urlToPlay;

        bool shouldStartDirectlyWithVlc =
            forceVlcOverride ||
            channel.ForceVlc ||
            EnginePreference == PlayerEnginePreference.LibVlcOnly ||
            RequiresLibVlcDirectly(urlToPlay);

        if (shouldStartDirectlyWithVlc)
        {
            PlayWithLibVlc(urlToPlay, isFallback: false);
        }
        else
        {
            PlayWithNativeEngine(urlToPlay);
        }
    }

    private static bool RequiresLibVlcDirectly(string url)
    {
        // Windows MediaElement often struggles with raw .m3u8, rtmp://, rtsp://, udp://, or .ts streams,
        // whereas AutoWithVlcFallback tries Native for standard HTTP/MP4/MP3/WMA streams and switches
        // to LibVLC immediately when needed or if Native fails.
        var lower = url.ToLowerInvariant();
        return lower.StartsWith("rtmp://") ||
               lower.StartsWith("rtsp://") ||
               lower.StartsWith("udp://") ||
               lower.StartsWith("mms://");
    }

    private void PlayWithNativeEngine(string url)
    {
        try
        {
            _usingVlc = false;
            StopVlcOnly();

            NativePlayer.Visibility = Visibility.Visible;
            NativePlayer.Source = new Uri(url, UriKind.Absolute);
            ApplyVolumeToEngines();
            NativePlayer.Play();

            SetEngineBadge("Default Player");
            EngineChanged?.Invoke(this, "Default Player");

            // Start 7-second watchdog: if stream hangs or fails silently, auto-fallback to LibVLC!
            _nativeWatchdogTimer.Stop();
            _nativeWatchdogTimer.Start();
        }
        catch
        {
            FallbackToLibVlc("Default player could not open URL — switching to LibVLC...");
        }
    }

    private void FallbackToLibVlc(string reason)
    {
        _nativeWatchdogTimer.Stop();
        StopNativeOnly();

        if (EnginePreference == PlayerEnginePreference.NativeOnly)
        {
            ShowBanner("Stream failed in Native-Only mode.");
            ScheduleAutoReconnect();
            return;
        }

        ShowBanner(reason);
        StatusChanged?.Invoke(this, reason);
        PlayWithLibVlc(_resolvedUrl, isFallback: true);
    }

    private void PlayWithLibVlc(string url, bool isFallback)
    {
        _nativeWatchdogTimer.Stop();
        StopNativeOnly();
        _usingVlc = true;

        if (!EnsureVlcPlayerInitialized() || _vlcPlayer == null)
        {
            ShowBanner("Embedded LibVLC unavailable — trying External VLC...");
            if (_currentChannel != null && VlcHostService.LaunchExternalVlc(url, _currentChannel.Name, CustomExternalVlcPath))
            {
                SetEngineBadge("External VLC");
                HideBanner();
            }
            return;
        }

        try
        {
            _currentVlcMedia?.Dispose();
            var libVlc = VlcHostService.GetOrCreateLibVlc()!;
            _currentVlcMedia = new Media(libVlc, new Uri(url));

            // Listen to ICY / Now-Playing radio stream metadata!
            _currentVlcMedia.MetaChanged += CurrentVlcMedia_MetaChanged;

            SetEngineBadge(isFallback ? "LibVLC (Fallback)" : "LibVLC Engine");
            EngineChanged?.Invoke(this, isFallback ? "LibVLC (Auto Fallback)" : "LibVLC Engine");

            ApplyVolumeToEngines();
            _vlcPlayer.Play(_currentVlcMedia);
        }
        catch (Exception ex)
        {
            ShowBanner($"VLC Error: {ex.Message}");
            ScheduleAutoReconnect();
        }
    }

    public void ForceSwitchToVlc()
    {
        if (_currentChannel == null) return;
        var targetUrl = string.IsNullOrWhiteSpace(_resolvedUrl) ? _currentChannel.StreamUrl : _resolvedUrl;
        PlayWithLibVlc(targetUrl, isFallback: true);
    }

    public bool OpenInExternalVlcApp()
    {
        if (_currentChannel == null) return false;
        var targetUrl = string.IsNullOrWhiteSpace(_resolvedUrl) ? _currentChannel.StreamUrl : _resolvedUrl;
        return VlcHostService.LaunchExternalVlc(targetUrl, _currentChannel.Name, CustomExternalVlcPath);
    }

    public void Stop()
    {
        StopInternal(clearChannel: true);
    }

    private void StopInternal(bool clearChannel)
    {
        _isPlayingRequested = false;
        _nativeWatchdogTimer.Stop();
        _reconnectTimer.Stop();

        StopNativeOnly();
        StopVlcOnly();

        RadioEqualizer.SetPlaying(false);
        HideBanner();

        if (clearChannel)
        {
            _currentChannel = null;
            RadioOverlay.Visibility = Visibility.Collapsed;
            IdleOverlay.Visibility = Visibility.Visible;
            EngineBadge.Visibility = Visibility.Collapsed;
        }
    }

    private void StopNativeOnly()
    {
        try
        {
            NativePlayer.Stop();
            NativePlayer.Source = null;
            NativePlayer.Visibility = Visibility.Collapsed;
        }
        catch { }
    }

    private void StopVlcOnly()
    {
        try
        {
            if (_currentVlcMedia != null)
            {
                _currentVlcMedia.MetaChanged -= CurrentVlcMedia_MetaChanged;
                _currentVlcMedia.Dispose();
                _currentVlcMedia = null;
            }
            _vlcPlayer?.Stop();
        }
        catch { }
    }

    private void ConfigureRadioOverlay(ChannelItem channel)
    {
        if (channel.IsRadio)
        {
            RadioOverlay.Visibility = Visibility.Visible;
            RadioStationTitle.Text = channel.Name;
            RadioInitialsText.Text = channel.Initials;
            RadioNowPlayingText.Text = $"{channel.Group} • Connecting live audio...";

            if (!string.IsNullOrWhiteSpace(channel.LogoUrl))
            {
                try
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = new Uri(channel.LogoUrl, UriKind.Absolute);
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.EndInit();
                    RadioLogoImage.Source = bmp;
                    RadioLogoImage.Visibility = Visibility.Visible;
                }
                catch
                {
                    RadioLogoImage.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                RadioLogoImage.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            RadioOverlay.Visibility = Visibility.Collapsed;
            RadioEqualizer.SetPlaying(false);
        }
    }

    // ---------------- Native MediaElement Events ----------------
    private void NativePlayer_MediaOpened(object sender, RoutedEventArgs e)
    {
        _nativeWatchdogTimer.Stop();
        _reconnectAttempts = 0;
        HideBanner();

        if (_currentChannel?.IsRadio == true)
        {
            RadioEqualizer.SetPlaying(true);
            RadioNowPlayingText.Text = "Live Audio Stream Active";
        }

        StatusChanged?.Invoke(this, $"Playing: {_currentChannel?.Name} (Default Player)");
    }

    private void NativePlayer_MediaFailed(object? sender, ExceptionRoutedEventArgs e)
    {
        FallbackToLibVlc("Default player failed — auto-switching to LibVLC...");
    }

    private void NativePlayer_MediaEnded(object sender, RoutedEventArgs e)
    {
        if (_isPlayingRequested)
            ScheduleAutoReconnect();
    }

    private void NativePlayer_BufferingStarted(object sender, RoutedEventArgs e)
    {
        ShowBanner("Buffering...");
    }

    private void NativePlayer_BufferingEnded(object sender, RoutedEventArgs e)
    {
        HideBanner();
    }

    private void NativeWatchdogTimer_Tick(object? sender, EventArgs e)
    {
        _nativeWatchdogTimer.Stop();
        if (!_usingVlc && _isPlayingRequested && !NativePlayer.HasAudio && !NativePlayer.HasVideo)
        {
            FallbackToLibVlc("Stream requires VLC codecs — auto-switching to LibVLC...");
        }
    }

    // ---------------- LibVLC Events ----------------
    private void VlcPlayer_Playing(object? sender, EventArgs e)
    {
        Dispatcher.InvokeAsync(() =>
        {
            _reconnectAttempts = 0;
            HideBanner();
            if (_currentChannel?.IsRadio == true)
            {
                RadioEqualizer.SetPlaying(true);
                if (RadioNowPlayingText.Text.Contains("Connecting"))
                    RadioNowPlayingText.Text = "Live Radio Broadcast";
            }
            StatusChanged?.Invoke(this, $"Playing: {_currentChannel?.Name} (LibVLC)");
        });
    }

    private void VlcPlayer_Buffering(object? sender, MediaPlayerBufferingEventArgs e)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (e.Cache < 100f)
                ShowBanner($"Buffering {e.Cache:0}%...");
            else
                HideBanner();
        });
    }

    private void VlcPlayer_EncounteredError(object? sender, EventArgs e)
    {
        Dispatcher.InvokeAsync(() =>
        {
            RadioEqualizer.SetPlaying(false);
            ShowBanner("Stream interrupted — waiting to reconnect...");
            StatusChanged?.Invoke(this, $"Stream error on {_currentChannel?.Name}");
            ScheduleAutoReconnect();
        });
    }

    private void VlcPlayer_EndReached(object? sender, EventArgs e)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (_isPlayingRequested)
                ScheduleAutoReconnect();
        });
    }

    private void CurrentVlcMedia_MetaChanged(object? sender, MediaMetaChangedEventArgs e)
    {
        if (e.MetadataType != MetadataType.NowPlaying && e.MetadataType != MetadataType.Title)
            return;

        var meta = _currentVlcMedia?.Meta(MetadataType.NowPlaying);
        if (string.IsNullOrWhiteSpace(meta))
            meta = _currentVlcMedia?.Meta(MetadataType.Title);

        if (!string.IsNullOrWhiteSpace(meta) && _currentChannel != null && !meta.Equals(_currentChannel.StreamUrl, StringComparison.OrdinalIgnoreCase))
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (_currentChannel?.IsRadio == true)
                    RadioNowPlayingText.Text = $"♪ {meta}";
                NowPlayingMetadataChanged?.Invoke(this, meta);
            });
        }
    }

    // ---------------- Auto-Reconnect Logic ----------------
    private void ScheduleAutoReconnect()
    {
        if (!AutoReconnect || !_isPlayingRequested || _currentChannel == null)
            return;

        if (_reconnectAttempts >= MaxReconnectAttempts)
        {
            ShowBanner("Stream offline (Max reconnect attempts reached).");
            return;
        }

        _reconnectAttempts++;
        _reconnectTimer.Interval = TimeSpan.FromSeconds(Math.Max(2, ReconnectDelaySeconds));
        ShowBanner($"Reconnecting ({_reconnectAttempts}/{MaxReconnectAttempts})...");
        _reconnectTimer.Stop();
        _reconnectTimer.Start();
    }

    private async void ReconnectTimer_Tick(object? sender, EventArgs e)
    {
        _reconnectTimer.Stop();
        if (_isPlayingRequested && _currentChannel != null)
        {
            var ch = _currentChannel;
            int attempt = _reconnectAttempts;
            await PlayChannelAsync(ch, forceVlcOverride: true);
            _reconnectAttempts = attempt;
        }
    }

    private void SetEngineBadge(string text)
    {
        EngineBadgeText.Text = text;
        EngineBadge.Visibility = Visibility.Visible;
    }

    private void ShowBanner(string message)
    {
        StatusBannerText.Text = message;
        StatusBanner.Visibility = Visibility.Visible;
    }

    private void HideBanner()
    {
        StatusBanner.Visibility = Visibility.Collapsed;
    }
}
