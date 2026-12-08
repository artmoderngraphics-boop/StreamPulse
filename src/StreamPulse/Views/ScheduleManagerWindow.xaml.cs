using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using StreamPulse.Models;

namespace StreamPulse.Views;

public partial class ScheduleManagerWindow : Window
{
    private readonly ObservableCollection<ScheduleEntry> _schedules;
    private readonly ObservableCollection<ChannelItem> _channels;
    private readonly Action _onChanged;

    public ScheduleManagerWindow(
        ObservableCollection<ScheduleEntry> schedules,
        ObservableCollection<ChannelItem> channels,
        Action onChanged)
    {
        InitializeComponent();
        _schedules = schedules;
        _channels = channels;
        _onChanged = onChanged;

        ChannelCombo.ItemsSource = _channels;
        if (_channels.Count > 0) ChannelCombo.SelectedIndex = 0;

        ScheduleDatePicker.SelectedDate = DateTime.Today;
        SchedulesListView.ItemsSource = _schedules;
    }

    private void RecurrenceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        OneTimeDatePanel.Visibility = RecurrenceCombo.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        WeeklyDaysPanel.Visibility = RecurrenceCombo.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddScheduleBtn_Click(object sender, RoutedEventArgs e)
    {
        if (ChannelCombo.SelectedItem is not ChannelItem ch)
        {
            MessageBox.Show("Please select a channel to schedule.", "No Channel", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!TryParseTime(StartTimeBox.Text, out var startTs) || !TryParseTime(EndTimeBox.Text, out var endTs))
        {
            MessageBox.Show("Please enter valid 24-hour times in HH:mm format (e.g. 19:30 and 21:00).", "Invalid Time", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var recurrence = RecurrenceCombo.SelectedIndex switch
        {
            0 => ScheduleRecurrence.OneTime,
            2 => ScheduleRecurrence.Weekly,
            _ => ScheduleRecurrence.Daily
        };

        var days = new List<DayOfWeek>();
        if (ChkMon.IsChecked == true) days.Add(DayOfWeek.Monday);
        if (ChkTue.IsChecked == true) days.Add(DayOfWeek.Tuesday);
        if (ChkWed.IsChecked == true) days.Add(DayOfWeek.Wednesday);
        if (ChkThu.IsChecked == true) days.Add(DayOfWeek.Thursday);
        if (ChkFri.IsChecked == true) days.Add(DayOfWeek.Friday);
        if (ChkSat.IsChecked == true) days.Add(DayOfWeek.Saturday);
        if (ChkSun.IsChecked == true) days.Add(DayOfWeek.Sunday);

        if (recurrence == ScheduleRecurrence.Weekly && days.Count == 0)
        {
            MessageBox.Show("Please tick at least one day of the week.", "Weekly Schedule", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var entry = new ScheduleEntry
        {
            Title = string.IsNullOrWhiteSpace(TitleBox.Text) ? ch.Name : TitleBox.Text.Trim(),
            ChannelId = ch.Id,
            ChannelName = ch.Name,
            StreamUrl = ch.StreamUrl,
            TargetPlayer = TargetPlayerCombo.SelectedIndex == 1 ? ScheduleTargetPlayer.MiniPlayer : ScheduleTargetPlayer.MainPlayer,
            Recurrence = recurrence,
            OneTimeDate = ScheduleDatePicker.SelectedDate ?? DateTime.Today,
            DaysOfWeek = days,
            StartTime = startTs,
            EndTime = endTs,
            Priority = PriorityCombo.SelectedIndex + 1,
            IsEnabled = true
        };

        _schedules.Add(entry);
        _onChanged();
    }

    private static bool TryParseTime(string text, out TimeSpan ts)
    {
        return TimeSpan.TryParseExact(text.Trim(), new[] { @"hh\:mm", @"h\:mm", @"hh\:mm\:ss" }, CultureInfo.InvariantCulture, out ts);
    }

    private void ScheduleToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) _onChanged();
    }

    private void DeleteScheduleBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ScheduleEntry entry })
        {
            _schedules.Remove(entry);
            _onChanged();
        }
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
}
