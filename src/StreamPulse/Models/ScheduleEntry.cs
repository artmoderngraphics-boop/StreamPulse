using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace StreamPulse.Models;

public enum ScheduleRecurrence
{
    OneTime,
    Daily,
    Weekly
}

public enum ScheduleTargetPlayer
{
    MainPlayer,
    MiniPlayer
}

public class ScheduleEntry : INotifyPropertyChanged
{
    private string _id = Guid.NewGuid().ToString("N");
    private string _title = "Scheduled Show";
    private string _channelId = string.Empty;
    private string _channelName = string.Empty;
    private string _streamUrl = string.Empty;
    private ScheduleTargetPlayer _targetPlayer = ScheduleTargetPlayer.MainPlayer;
    private ScheduleRecurrence _recurrence = ScheduleRecurrence.Daily;
    private DateTime _oneTimeDate = DateTime.Today;
    private List<DayOfWeek> _daysOfWeek = new() { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };
    private TimeSpan _startTime = new(20, 0, 0);
    private TimeSpan _endTime = new(21, 0, 0);
    private int _priority = 5; // 1 (Lowest) to 10 (Highest)
    private bool _isEnabled = true;
    private DateTime? _lastTriggeredAt;
    private DateTime? _lastEndedAt;

    public string Id
    {
        get => _id;
        set { _id = value; OnPropertyChanged(); }
    }

    public string Title
    {
        get => _title;
        set { _title = value; OnPropertyChanged(); }
    }

    public string ChannelId
    {
        get => _channelId;
        set { _channelId = value; OnPropertyChanged(); }
    }

    public string ChannelName
    {
        get => _channelName;
        set { _channelName = value; OnPropertyChanged(); }
    }

    public string StreamUrl
    {
        get => _streamUrl;
        set { _streamUrl = value; OnPropertyChanged(); }
    }

    public ScheduleTargetPlayer TargetPlayer
    {
        get => _targetPlayer;
        set { _targetPlayer = value; OnPropertyChanged(); OnPropertyChanged(nameof(TargetDisplay)); }
    }

    public ScheduleRecurrence Recurrence
    {
        get => _recurrence;
        set { _recurrence = value; OnPropertyChanged(); OnPropertyChanged(nameof(RecurrenceDisplay)); }
    }

    public DateTime OneTimeDate
    {
        get => _oneTimeDate;
        set { _oneTimeDate = value.Date; OnPropertyChanged(); OnPropertyChanged(nameof(RecurrenceDisplay)); }
    }

    public List<DayOfWeek> DaysOfWeek
    {
        get => _daysOfWeek;
        set { _daysOfWeek = value ?? new(); OnPropertyChanged(); OnPropertyChanged(nameof(RecurrenceDisplay)); }
    }

    public TimeSpan StartTime
    {
        get => _startTime;
        set { _startTime = value; OnPropertyChanged(); OnPropertyChanged(nameof(TimeWindowDisplay)); }
    }

    public TimeSpan EndTime
    {
        get => _endTime;
        set { _endTime = value; OnPropertyChanged(); OnPropertyChanged(nameof(TimeWindowDisplay)); }
    }

    public int Priority
    {
        get => _priority;
        set { _priority = Math.Clamp(value, 1, 10); OnPropertyChanged(); OnPropertyChanged(nameof(PriorityBadge)); }
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set { _isEnabled = value; OnPropertyChanged(); }
    }

    public DateTime? LastTriggeredAt
    {
        get => _lastTriggeredAt;
        set { _lastTriggeredAt = value; OnPropertyChanged(); }
    }

    public DateTime? LastEndedAt
    {
        get => _lastEndedAt;
        set { _lastEndedAt = value; OnPropertyChanged(); }
    }

    [JsonIgnore]
    public string TimeWindowDisplay => $"{StartTime:hh\\:mm} - {EndTime:hh\\:mm}";

    [JsonIgnore]
    public string TargetDisplay => TargetPlayer == ScheduleTargetPlayer.MainPlayer ? "Main TV" : "Mini PiP";

    [JsonIgnore]
    public string PriorityBadge => Priority >= 8 ? $"P{Priority} (High)" : Priority >= 4 ? $"P{Priority} (Normal)" : $"P{Priority} (Low)";

    [JsonIgnore]
    public string RecurrenceDisplay => Recurrence switch
    {
        ScheduleRecurrence.OneTime => $"Once ({OneTimeDate:yyyy-MM-dd})",
        ScheduleRecurrence.Daily => "Every Day",
        ScheduleRecurrence.Weekly => DaysOfWeek.Count > 0
            ? string.Join(", ", DaysOfWeek.Select(d => d.ToString()[..3]))
            : "Weekly",
        _ => "Daily"
    };

    public bool IsActiveAt(DateTime now)
    {
        if (!IsEnabled) return false;

        bool dateMatches = Recurrence switch
        {
            ScheduleRecurrence.OneTime => now.Date == OneTimeDate.Date,
            ScheduleRecurrence.Daily => true,
            ScheduleRecurrence.Weekly => DaysOfWeek.Contains(now.DayOfWeek),
            _ => false
        };

        if (!dateMatches) return false;

        var time = now.TimeOfDay;
        if (EndTime > StartTime)
        {
            return time >= StartTime && time < EndTime;
        }
        else if (EndTime < StartTime)
        {
            // Overnight schedule (e.g., 23:00 - 01:00)
            return time >= StartTime || time < EndTime;
        }
        return false;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
