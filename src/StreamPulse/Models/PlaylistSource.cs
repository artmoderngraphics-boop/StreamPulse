using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace StreamPulse.Models;

public class PlaylistSource : INotifyPropertyChanged
{
    private string _id = Guid.NewGuid().ToString("N");
    private string _name = "My Playlist";
    private string _sourcePathOrUrl = string.Empty;
    private bool _isWebUrl;
    private bool _autoRefresh = true;
    private int _refreshIntervalMinutes = 60;
    private DateTime _lastUpdated = DateTime.Now;
    private int _channelCount;
    private string _epgUrl = string.Empty;

    public string Id
    {
        get => _id;
        set { _id = value; OnPropertyChanged(); }
    }

    public string Name
    {
        get => _name;
        set { _name = value; OnPropertyChanged(); }
    }

    public string SourcePathOrUrl
    {
        get => _sourcePathOrUrl;
        set { _sourcePathOrUrl = value; OnPropertyChanged(); }
    }

    public bool IsWebUrl
    {
        get => _isWebUrl;
        set { _isWebUrl = value; OnPropertyChanged(); OnPropertyChanged(nameof(SourceTypeBadge)); }
    }

    public bool AutoRefresh
    {
        get => _autoRefresh;
        set { _autoRefresh = value; OnPropertyChanged(); }
    }

    public int RefreshIntervalMinutes
    {
        get => _refreshIntervalMinutes;
        set { _refreshIntervalMinutes = Math.Max(5, value); OnPropertyChanged(); }
    }

    public DateTime LastUpdated
    {
        get => _lastUpdated;
        set { _lastUpdated = value; OnPropertyChanged(); OnPropertyChanged(nameof(LastUpdatedDisplay)); }
    }

    public int ChannelCount
    {
        get => _channelCount;
        set { _channelCount = value; OnPropertyChanged(); }
    }

    public string EpgUrl
    {
        get => _epgUrl;
        set { _epgUrl = value; OnPropertyChanged(); }
    }

    public string SourceTypeBadge => IsWebUrl ? "WEB URL" : "LOCAL FILE";
    public string LastUpdatedDisplay => LastUpdated.ToString("yyyy-MM-dd HH:mm");

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
