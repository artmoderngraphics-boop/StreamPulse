namespace StreamPulse.Models;

public class EpgProgram
{
    public string ChannelId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }

    public string TimeRange => $"{StartTime:HH:mm} - {EndTime:HH:mm}";
    public bool IsLiveNow => DateTime.Now >= StartTime && DateTime.Now < EndTime;

    public double ProgressPercent
    {
        get
        {
            var now = DateTime.Now;
            if (now <= StartTime) return 0;
            if (now >= EndTime) return 100;
            var total = (EndTime - StartTime).TotalSeconds;
            return total <= 0 ? 0 : ((now - StartTime).TotalSeconds / total) * 100.0;
        }
    }
}

public class AppSettings
{
    public bool IsDarkTheme { get; set; } = true;
    public bool AlwaysOnTopMain { get; set; } = false;
    public bool AlwaysOnTopMini { get; set; } = true;
    public bool AutoReconnect { get; set; } = true;
    public int ReconnectDelaySeconds { get; set; } = 4;
    public int MaxReconnectAttempts { get; set; } = 12;
    public bool MinimizeToTrayForBackgroundPlay { get; set; } = true;
    public bool LoadSamplesOnFirstRun { get; set; } = true;
    public bool FirstRunCompleted { get; set; } = false;

    public PlayerEnginePreference EnginePreference { get; set; } = PlayerEnginePreference.AutoWithVlcFallback;
    public string ExternalVlcPath { get; set; } = string.Empty;

    public string? LastMainChannelId { get; set; }
    public string? LastMiniChannelId { get; set; }
    public int MainVolume { get; set; } = 80;
    public int MiniVolume { get; set; } = 50;
    public bool MainMuted { get; set; } = false;
    public bool MiniMuted { get; set; } = false;

    public double MiniWindowLeft { get; set; } = double.NaN;
    public double MiniWindowTop { get; set; } = double.NaN;
    public double MiniWindowWidth { get; set; } = 400;
    public double MiniWindowHeight { get; set; } = 240;

    public string GlobalEpgXmltvUrl { get; set; } = string.Empty;
}

public class PersistedState
{
    public AppSettings Settings { get; set; } = new();
    public List<PlaylistSource> Playlists { get; set; } = new();
    public List<ChannelItem> Channels { get; set; } = new();
    public List<ScheduleEntry> Schedules { get; set; } = new();
}
