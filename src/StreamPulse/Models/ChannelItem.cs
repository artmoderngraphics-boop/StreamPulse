using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace StreamPulse.Models;

public enum MediaCategory
{
    TV,
    Radio
}

public enum PlayerEnginePreference
{
    AutoWithVlcFallback,
    NativeOnly,
    LibVlcOnly
}

public class ChannelItem : INotifyPropertyChanged
{
    private string _id = Guid.NewGuid().ToString("N");
    private string _name = string.Empty;
    private string _streamUrl = string.Empty;
    private string _logoUrl = string.Empty;
    private string _group = "General";
    private string _country = string.Empty;
    private string _tvgId = string.Empty;
    private MediaCategory _category = MediaCategory.TV;
    private bool _isFavorite;
    private string _playlistId = "default";
    private string _currentProgramTitle = string.Empty;
    private bool _forceVlc;

    public string Id
    {
        get => _id;
        set { _id = value; OnPropertyChanged(); }
    }

    public string Name
    {
        get => _name;
        set { _name = value; OnPropertyChanged(); OnPropertyChanged(nameof(Initials)); }
    }

    public string StreamUrl
    {
        get => _streamUrl;
        set { _streamUrl = value; OnPropertyChanged(); }
    }

    public string LogoUrl
    {
        get => _logoUrl;
        set { _logoUrl = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasLogo)); }
    }

    public string Group
    {
        get => _group;
        set { _group = string.IsNullOrWhiteSpace(value) ? "General" : value; OnPropertyChanged(); }
    }

    public string Country
    {
        get => _country;
        set { _country = value; OnPropertyChanged(); }
    }

    public string TvgId
    {
        get => _tvgId;
        set { _tvgId = value; OnPropertyChanged(); }
    }

    public MediaCategory Category
    {
        get => _category;
        set { _category = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsRadio)); OnPropertyChanged(nameof(CategoryBadge)); }
    }

    public bool IsFavorite
    {
        get => _isFavorite;
        set { _isFavorite = value; OnPropertyChanged(); OnPropertyChanged(nameof(FavoriteStar)); }
    }

    public string PlaylistId
    {
        get => _playlistId;
        set { _playlistId = value; OnPropertyChanged(); }
    }

    public bool ForceVlc
    {
        get => _forceVlc;
        set { _forceVlc = value; OnPropertyChanged(); }
    }

    [JsonIgnore]
    public string CurrentProgramTitle
    {
        get => _currentProgramTitle;
        set { _currentProgramTitle = value; OnPropertyChanged(); }
    }

    [JsonIgnore]
    public bool IsRadio => Category == MediaCategory.Radio;

    [JsonIgnore]
    public bool HasLogo => !string.IsNullOrWhiteSpace(LogoUrl);

    [JsonIgnore]
    public string CategoryBadge => Category == MediaCategory.Radio ? "RADIO" : "LIVE TV";

    [JsonIgnore]
    public string FavoriteStar => IsFavorite ? "★" : "☆";

    [JsonIgnore]
    public string Initials
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Name)) return "TV";
            var parts = Name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
                return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[1][0])}";
            return Name.Length >= 2 ? Name[..2].ToUpperInvariant() : Name.ToUpperInvariant();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
