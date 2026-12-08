using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using StreamPulse.Models;
using StreamPulse.Services;

namespace StreamPulse.Views;

public partial class EpgGuideWindow : Window
{
    private readonly ObservableCollection<ChannelItem> _channels;
    private readonly ObservableCollection<ScheduleEntry> _schedules;
    private readonly EpgService _epgService;
    private readonly AppSettings _settings;
    private readonly Action _saveCallback;

    public EpgGuideWindow(
        ObservableCollection<ChannelItem> channels,
        ObservableCollection<ScheduleEntry> schedules,
        EpgService epgService,
        AppSettings settings,
        ChannelItem? initialChannel,
        Action saveCallback)
    {
        InitializeComponent();
        _channels = channels;
        _schedules = schedules;
        _epgService = epgService;
        _settings = settings;
        _saveCallback = saveCallback;

        EpgUrlBox.Text = _settings.GlobalEpgXmltvUrl;
        EpgChannelsList.ItemsSource = _channels;

        if (initialChannel != null && _channels.Contains(initialChannel))
            EpgChannelsList.SelectedItem = initialChannel;
        else if (_channels.Count > 0)
            EpgChannelsList.SelectedIndex = 0;
    }

    private void EpgChannelsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EpgChannelsList.SelectedItem is ChannelItem ch)
        {
            var progs = _epgService.GetProgramsForChannel(ch);
            ProgramsListView.ItemsSource = progs;
            var live = progs.FirstOrDefault(p => p.IsLiveNow);
            if (live != null)
                ch.CurrentProgramTitle = live.Title;
        }
    }

    private async void LoadEpgUrl_Click(object sender, RoutedEventArgs e)
    {
        var url = EpgUrlBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(url)) return;

        try
        {
            EpgStatusText.Text = "Downloading XMLTV guide...";
            int count = await _epgService.LoadXmltvFromUrlAsync(url);
            _settings.GlobalEpgXmltvUrl = url;
            _saveCallback();
            EpgStatusText.Text = $"Loaded {count} TV program entries from XMLTV.";
            EpgChannelsList_SelectionChanged(this, null!);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not load XMLTV URL:\n{ex.Message}", "EPG Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            EpgStatusText.Text = "Failed to load XMLTV URL.";
        }
    }

    private async void LoadEpgFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Open XMLTV Guide File",
            Filter = "XMLTV Files (*.xml;*.gz)|*.xml;*.gz|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            EpgStatusText.Text = "Parsing local XMLTV file...";
            int count = await _epgService.LoadXmltvFromFileAsync(dlg.FileName);
            EpgStatusText.Text = $"Loaded {count} program entries from file.";
            EpgChannelsList_SelectionChanged(this, null!);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not parse XMLTV file:\n{ex.Message}", "EPG Error", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void QuickScheduleProgram_Click(object sender, RoutedEventArgs e)
    {
        if (EpgChannelsList.SelectedItem is not ChannelItem ch ||
            ProgramsListView.SelectedItem is not EpgProgram prog)
        {
            MessageBox.Show("Select a channel and a program row first to schedule it.", "Select Program", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _schedules.Add(new ScheduleEntry
        {
            Title = prog.Title,
            ChannelId = ch.Id,
            ChannelName = ch.Name,
            StreamUrl = ch.StreamUrl,
            TargetPlayer = ScheduleTargetPlayer.MainPlayer,
            Recurrence = ScheduleRecurrence.OneTime,
            OneTimeDate = prog.StartTime.Date,
            StartTime = prog.StartTime.TimeOfDay,
            EndTime = prog.EndTime.TimeOfDay,
            Priority = 7,
            IsEnabled = true
        });
        _saveCallback();
        EpgStatusText.Text = $"Scheduled '{prog.Title}' on {ch.Name} ({prog.TimeRange}).";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
