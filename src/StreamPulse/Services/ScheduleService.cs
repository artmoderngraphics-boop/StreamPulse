using System.Windows.Threading;
using StreamPulse.Models;

namespace StreamPulse.Services;

public class ScheduleTriggeredEventArgs : EventArgs
{
    public required ScheduleEntry Schedule { get; init; }
    public required ChannelItem Channel { get; init; }
}

public class ScheduleEndedEventArgs : EventArgs
{
    public required ScheduleEntry Schedule { get; init; }
}

public class ScheduleService
{
    private readonly DispatcherTimer _timer;
    private readonly Func<IReadOnlyList<ScheduleEntry>> _getSchedules;
    private readonly Func<IReadOnlyList<ChannelItem>> _getChannels;
    private readonly Action _saveStateCallback;

    private ScheduleEntry? _activeMainSchedule;
    private ScheduleEntry? _activeMiniSchedule;

    public event EventHandler<ScheduleTriggeredEventArgs>? ScheduleTriggered;
    public event EventHandler<ScheduleEndedEventArgs>? ScheduleEnded;

    public ScheduleService(
        Func<IReadOnlyList<ScheduleEntry>> getSchedules,
        Func<IReadOnlyList<ChannelItem>> getChannels,
        Action saveStateCallback)
    {
        _getSchedules = getSchedules;
        _getChannels = getChannels;
        _saveStateCallback = saveStateCallback;

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _timer.Tick += (_, _) => EvaluateSchedules();
    }

    public void Start()
    {
        _timer.Start();
        EvaluateSchedules();
    }

    public void Stop() => _timer.Stop();

    public void EvaluateSchedules()
    {
        var now = DateTime.Now;
        var schedules = _getSchedules();
        var channels = _getChannels();

        EvaluateForTarget(ScheduleTargetPlayer.MainPlayer, ref _activeMainSchedule, schedules, channels, now);
        EvaluateForTarget(ScheduleTargetPlayer.MiniPlayer, ref _activeMiniSchedule, schedules, channels, now);
    }

    private void EvaluateForTarget(
        ScheduleTargetPlayer target,
        ref ScheduleEntry? currentActive,
        IReadOnlyList<ScheduleEntry> schedules,
        IReadOnlyList<ChannelItem> channels,
        DateTime now)
    {
        // Find all schedules currently active for this target player
        var activeCandidates = schedules
            .Where(s => s.TargetPlayer == target && s.IsActiveAt(now))
            .OrderByDescending(s => s.Priority)
            .ThenByDescending(s => s.StartTime)
            .ToList();

        var winner = activeCandidates.FirstOrDefault();

        if (winner == null)
        {
            if (currentActive != null)
            {
                var ended = currentActive;
                currentActive = null;
                ended.LastEndedAt = now;
                if (ended.Recurrence == ScheduleRecurrence.OneTime)
                    ended.IsEnabled = false;

                _saveStateCallback();
                ScheduleEnded?.Invoke(this, new ScheduleEndedEventArgs { Schedule = ended });
            }
            return;
        }

        // If winner is already playing via scheduler, keep playing
        if (currentActive != null && currentActive.Id == winner.Id)
            return;

        // Higher priority schedule or brand-new scheduled slot wins!
        var channel = channels.FirstOrDefault(c => c.Id == winner.ChannelId)
                      ?? channels.FirstOrDefault(c => c.Name.Equals(winner.ChannelName, StringComparison.OrdinalIgnoreCase));

        if (channel == null && !string.IsNullOrWhiteSpace(winner.StreamUrl))
        {
            channel = new ChannelItem
            {
                Id = winner.ChannelId,
                Name = string.IsNullOrWhiteSpace(winner.ChannelName) ? winner.Title : winner.ChannelName,
                StreamUrl = winner.StreamUrl
            };
        }

        if (channel != null)
        {
            currentActive = winner;
            winner.LastTriggeredAt = now;
            _saveStateCallback();
            ScheduleTriggered?.Invoke(this, new ScheduleTriggeredEventArgs
            {
                Schedule = winner,
                Channel = channel
            });
        }
    }
}
