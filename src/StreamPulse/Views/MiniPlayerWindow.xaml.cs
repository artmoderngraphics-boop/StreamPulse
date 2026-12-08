using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using StreamPulse.Models;

namespace StreamPulse.Views;

public partial class MiniPlayerWindow : Window
{
    private readonly ObservableCollection<ChannelItem> _channels;
    private readonly AppSettings _settings;
    private bool _suppressSelectionEvent;
    private bool _allowRealClose;

    public event EventHandler? SwapRequested;

    public MiniPlayerWindow(ObservableCollection<ChannelItem> channels, AppSettings settings)
    {
        InitializeComponent();
        _channels = channels;
        _settings = settings;

        ChannelPickerCombo.ItemsSource = _channels;
        MiniVolumeSlider.Value = _settings.MiniVolume;
        MiniPlayerEngine.Volume = _settings.MiniVolume;
        MiniPlayerEngine.IsMuted = _settings.MiniMuted;
        MiniPlayerEngine.EnginePreference = _settings.EnginePreference;
        MiniPlayerEngine.AutoReconnect = _settings.AutoReconnect;
        MiniPlayerEngine.CustomExternalVlcPath = _settings.ExternalVlcPath;
        UpdateMuteIcon();

        Topmost = _settings.AlwaysOnTopMini;
        PinTopmostBtn.IsChecked = _settings.AlwaysOnTopMini;

        Loaded += MiniPlayerWindow_Loaded;
    }

    private void MiniPlayerWindow_Loaded(object sender, RoutedEventArgs e)
    {
        PositionDefaultTopRightIfUnset();
    }

    public void PositionDefaultTopRightIfUnset()
    {
        var workArea = SystemParameters.WorkArea;
        if (!double.IsNaN(_settings.MiniWindowWidth) && _settings.MiniWindowWidth >= MinWidth)
            Width = _settings.MiniWindowWidth;
        if (!double.IsNaN(_settings.MiniWindowHeight) && _settings.MiniWindowHeight >= MinHeight)
            Height = _settings.MiniWindowHeight;

        if (double.IsNaN(_settings.MiniWindowLeft) || double.IsNaN(_settings.MiniWindowTop))
        {
            // Default to top-right corner with clean margin
            Left = workArea.Right - Width - 24;
            Top = workArea.Top + 24;
        }
        else
        {
            Left = Math.Clamp(_settings.MiniWindowLeft, workArea.Left, Math.Max(workArea.Left, workArea.Right - 150));
            Top = Math.Clamp(_settings.MiniWindowTop, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - 120));
        }
    }

    public void EnsureAboveFullscreen()
    {
        if (PinTopmostBtn.IsChecked == true)
        {
            // Toggle Topmost false->true so Windows z-order places Mini TV above a newly-fullscreened Main Window
            Topmost = false;
            Topmost = true;
        }
    }

    public async Task PlayChannelInMiniAsync(ChannelItem channel, bool forceVlc = false)
    {
        if (!IsVisible)
            Show();

        EnsureAboveFullscreen();

        _suppressSelectionEvent = true;
        ChannelPickerCombo.SelectedItem = channel;
        _suppressSelectionEvent = false;

        MiniTitleText.Text = channel.Name;
        _settings.LastMiniChannelId = channel.Id;
        await MiniPlayerEngine.PlayChannelAsync(channel, forceVlc);
    }

    public ChannelItem? CurrentChannel => MiniPlayerEngine.CurrentChannel;

    private void HeaderBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { }
            SaveBoundsToSettings();
        }
    }

    private void SaveBoundsToSettings()
    {
        _settings.MiniWindowLeft = Left;
        _settings.MiniWindowTop = Top;
        _settings.MiniWindowWidth = Width;
        _settings.MiniWindowHeight = Height;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (IsLoaded)
            SaveBoundsToSettings();
    }

    private async void ChannelPickerCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionEvent) return;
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
        if (!IsLoaded) return;
        int vol = (int)Math.Round(e.NewValue);
        MiniPlayerEngine.Volume = vol;
        _settings.MiniVolume = vol;
    }

    private void MuteMiniBtn_Click(object sender, RoutedEventArgs e)
    {
        MiniPlayerEngine.IsMuted = !MiniPlayerEngine.IsMuted;
        _settings.MiniMuted = MiniPlayerEngine.IsMuted;
        UpdateMuteIcon();
    }

    private void UpdateMuteIcon()
    {
        MuteMiniBtn.Content = MiniPlayerEngine.IsMuted ? "🔇" : "🔊";
    }

    private void ForceVlcMini_Click(object sender, RoutedEventArgs e)
    {
        MiniPlayerEngine.ForceSwitchToVlc();
    }

    private void PinTopmostBtn_Changed(object sender, RoutedEventArgs e)
    {
        bool pinned = PinTopmostBtn.IsChecked == true;
        Topmost = pinned;
        _settings.AlwaysOnTopMini = pinned;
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
