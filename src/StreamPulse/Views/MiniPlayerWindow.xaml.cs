using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using StreamPulse.Models;
using Brushes = System.Windows.Media.Brushes;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using Color = System.Windows.Media.Color;

namespace StreamPulse.Views;

public partial class MiniPlayerWindow : Window
{
    private readonly ObservableCollection<ChannelItem> _channels;
    private readonly AppSettings _settings;
    private bool _suppressSelectionEvent;
    private bool _allowRealClose;
    private bool _isReady;
    private bool _isPinned = true;

    public event EventHandler? SwapRequested;

    public MiniPlayerWindow(ObservableCollection<ChannelItem> channels, AppSettings settings)
    {
        InitializeComponent();
        _channels = channels;
        _settings = settings;

        // Tell player engine this is the Mini PiP instance -> uses separate crash-free LibVLC instance!
        MiniPlayerEngine.IsMiniInstance = true;

        ChannelPickerCombo.ItemsSource = _channels;

        MiniVolumeSlider.Value = Math.Clamp(_settings.MiniVolume, 0, 100);
        MiniPlayerEngine.Volume = _settings.MiniVolume;
        MiniPlayerEngine.IsMuted = _settings.MiniMuted;
        MiniPlayerEngine.EnginePreference = _settings.EnginePreference;
        MiniPlayerEngine.AutoReconnect = _settings.AutoReconnect;
        MiniPlayerEngine.CustomExternalVlcPath = _settings.ExternalVlcPath;

        _isPinned = _settings.AlwaysOnTopMini;
        Topmost = _isPinned;
        UpdatePinVisual();
        UpdateMuteIcon();

        PositionDefaultTopRightIfUnset();

        Loaded += MiniPlayerWindow_Loaded;
    }

    private void MiniPlayerWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _isReady = true;
        PositionDefaultTopRightIfUnset();
    }

    public void PositionDefaultTopRightIfUnset()
    {
        var workArea = SystemParameters.WorkArea;
        if (!double.IsNaN(_settings.MiniWindowWidth) && !double.IsInfinity(_settings.MiniWindowWidth) && _settings.MiniWindowWidth >= MinWidth)
            Width = Math.Min(_settings.MiniWindowWidth, workArea.Width * 0.75);
        if (!double.IsNaN(_settings.MiniWindowHeight) && !double.IsInfinity(_settings.MiniWindowHeight) && _settings.MiniWindowHeight >= MinHeight)
            Height = Math.Min(_settings.MiniWindowHeight, workArea.Height * 0.75);

        double w = double.IsNaN(Width) || Width < MinWidth ? 400 : Width;

        if (double.IsNaN(_settings.MiniWindowLeft) || double.IsNaN(_settings.MiniWindowTop) ||
            double.IsInfinity(_settings.MiniWindowLeft) || double.IsInfinity(_settings.MiniWindowTop))
        {
            Left = Math.Max(workArea.Left + 12, workArea.Right - w - 24);
            Top = Math.Max(workArea.Top + 12, workArea.Top + 24);
        }
        else
        {
            Left = Math.Clamp(_settings.MiniWindowLeft, workArea.Left, Math.Max(workArea.Left, workArea.Right - 180));
            Top = Math.Clamp(_settings.MiniWindowTop, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - 130));
        }
    }

    public void EnsureAboveFullscreen()
    {
        if (!IsLoaded) return;
        if (_isPinned)
        {
            Topmost = false;
            Topmost = true;
        }
    }

    public async Task PlayChannelInMiniAsync(ChannelItem channel, bool forceVlc = false)
    {
        try
        {
            if (!IsVisible)
            {
                Show();
                await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
            }

            EnsureAboveFullscreen();

            _suppressSelectionEvent = true;
            ChannelPickerCombo.SelectedItem = channel;
            _suppressSelectionEvent = false;

            UpdateHeaderTitle(channel.Name);
            _settings.LastMiniChannelId = channel.Id;
            await MiniPlayerEngine.PlayChannelAsync(channel, forceVlcOverride: true);
        }
        catch (Exception ex)
        {
            MiniTitleText.Text = $"Mini Error: {ex.Message}";
        }
    }

    private void UpdateHeaderTitle(string? channelName = null)
    {
        var name = channelName ?? CurrentChannel?.Name ?? "Mini TV";
        MiniTitleText.Text = MiniPlayerEngine.IsMuted ? $"{name} • MUTED" : name;
    }

    public ChannelItem? CurrentChannel => MiniPlayerEngine.CurrentChannel;

    private void HeaderBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed)
        {
            if (e.ClickCount == 2)
            {
                SwapRequested?.Invoke(this, EventArgs.Empty);
                return;
            }
            try { DragMove(); } catch { }
            SaveBoundsToSettings();
        }
    }

    private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        double newW = Math.Max(MinWidth, Width + e.HorizontalChange);
        double newH = Math.Max(MinHeight, Height + e.VerticalChange);
        Width = Math.Min(newW, SystemParameters.WorkArea.Width * 0.85);
        Height = Math.Min(newH, SystemParameters.WorkArea.Height * 0.85);
        SaveBoundsToSettings();
    }

    private void Window_MouseEnter(object sender, MouseEventArgs e)
    {
        BottomBarRow.Height = new GridLength(34);
        BottomControlBar.Visibility = Visibility.Visible;
    }

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        if (ChannelPickerCombo.IsDropDownOpen) return;
        if (CurrentChannel != null)
        {
            // Cleanly auto-tuck bottom bar on Mini TV when not hovered!
            BottomBarRow.Height = new GridLength(10);
            BottomControlBar.Opacity = 0.25;
        }
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        BottomBarRow.Height = new GridLength(34);
        BottomControlBar.Opacity = 1.0;
        BottomControlBar.Visibility = Visibility.Visible;
    }

    private void SaveBoundsToSettings()
    {
        if (!_isReady || !IsVisible) return;
        if (!double.IsNaN(Left) && !double.IsInfinity(Left)) _settings.MiniWindowLeft = Left;
        if (!double.IsNaN(Top) && !double.IsInfinity(Top)) _settings.MiniWindowTop = Top;
        if (!double.IsNaN(Width) && Width >= MinWidth) _settings.MiniWindowWidth = Width;
        if (!double.IsNaN(Height) && Height >= MinHeight) _settings.MiniWindowHeight = Height;
    }

    private async void ChannelPickerCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionEvent || !_isReady) return;
        if (ChannelPickerCombo.SelectedItem is ChannelItem ch)
        {
            await PlayChannelInMiniAsync(ch);
        }
    }

    private async void PrevChannel_Click(object sender, RoutedEventArgs e)
    {
        if (_channels.Count == 0) return;
        int idx = CurrentChannel != null ? _channels.IndexOf(CurrentChannel) : 0;
        idx = (idx - 1 + _channels.Count) % _channels.Count;
        await PlayChannelInMiniAsync(_channels[idx]);
    }

    private async void NextChannel_Click(object sender, RoutedEventArgs e)
    {
        if (_channels.Count == 0) return;
        int idx = CurrentChannel != null ? _channels.IndexOf(CurrentChannel) : -1;
        idx = (idx + 1) % _channels.Count;
        await PlayChannelInMiniAsync(_channels[idx]);
    }

    private void MiniVolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isReady || MiniPlayerEngine == null) return;
        int vol = (int)Math.Round(e.NewValue);
        _settings.MiniVolume = vol;
        if (vol > 0 && MiniPlayerEngine.IsMuted)
        {
            MiniPlayerEngine.IsMuted = false;
            _settings.MiniMuted = false;
            UpdateMuteIcon();
            UpdateHeaderTitle();
        }
        MiniPlayerEngine.Volume = vol;
    }

    private void MuteMiniBtn_Click(object sender, RoutedEventArgs e)
    {
        if (MiniPlayerEngine == null) return;
        MiniPlayerEngine.IsMuted = !MiniPlayerEngine.IsMuted;
        _settings.MiniMuted = MiniPlayerEngine.IsMuted;
        UpdateMuteIcon();
        UpdateHeaderTitle();
    }

    private void UpdateMuteIcon()
    {
        if (MuteMiniBtn != null && MiniPlayerEngine != null)
            MuteMiniBtn.Content = MiniPlayerEngine.IsMuted ? "🔇" : "🔊";
    }

    private void PinTopmostBtn_Click(object sender, RoutedEventArgs e)
    {
        _isPinned = !_isPinned;
        Topmost = _isPinned;
        _settings.AlwaysOnTopMini = _isPinned;
        UpdatePinVisual();
    }

    private void UpdatePinVisual()
    {
        if (PinTopmostBtn == null) return;
        PinTopmostBtn.Background = _isPinned
            ? new SolidColorBrush(Color.FromRgb(2, 132, 199))
            : new SolidColorBrush(Color.FromRgb(30, 41, 59));
    }

    private void SwapWithMainBtn_Click(object sender, RoutedEventArgs e)
    {
        SwapRequested?.Invoke(this, EventArgs.Empty);
    }

    private void CloseMiniBtn_Click(object sender, RoutedEventArgs e)
    {
        SaveBoundsToSettings();
        MiniPlayerEngine.Stop();
        Hide();
    }

    public void ShutdownClose()
    {
        _allowRealClose = true;
        MiniPlayerEngine.Stop();
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowRealClose)
        {
            e.Cancel = true;
            SaveBoundsToSettings();
            MiniPlayerEngine.Stop();
            Hide();
            return;
        }
        base.OnClosing(e);
    }
}
