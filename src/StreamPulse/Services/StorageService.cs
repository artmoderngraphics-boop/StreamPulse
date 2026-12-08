using System.IO;
using System.Text.Json;
using StreamPulse.Models;

namespace StreamPulse.Services;

public class StorageService
{
    private readonly string _dataFolder;
    private readonly string _stateFilePath;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public StorageService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _dataFolder = Path.Combine(appData, "StreamPulse");
        Directory.CreateDirectory(_dataFolder);
        _stateFilePath = Path.Combine(_dataFolder, "streampulse_state.json");
    }

    public string DataFolder => _dataFolder;

    public PersistedState LoadState()
    {
        try
        {
            if (File.Exists(_stateFilePath))
            {
                var json = File.ReadAllText(_stateFilePath);
                var state = JsonSerializer.Deserialize<PersistedState>(json, JsonOptions);
                if (state != null)
                    return state;
            }
        }
        catch
        {
            // Corrupted state fallback to clean defaults
        }

        var fresh = new PersistedState();
        if (fresh.Settings.LoadSamplesOnFirstRun && !fresh.Settings.FirstRunCompleted)
        {
            PopulateSampleChannels(fresh);
            fresh.Settings.FirstRunCompleted = true;
            SaveState(fresh);
        }
        return fresh;
    }

    public void SaveState(PersistedState state)
    {
        try
        {
            var json = JsonSerializer.Serialize(state, JsonOptions);
            var tempFile = _stateFilePath + ".tmp";
            File.WriteAllText(tempFile, json);
            File.Move(tempFile, _stateFilePath, overwrite: true);
        }
        catch
        {
            // Ignore IO lock races
        }
    }

    public static void PopulateSampleChannels(PersistedState state)
    {
        var samplePlaylist = new PlaylistSource
        {
            Id = "sample-starter",
            Name = "Starter Public TV & Radio",
            SourcePathOrUrl = "Built-in Public Streams",
            IsWebUrl = false,
            AutoRefresh = false,
            LastUpdated = DateTime.Now
        };

        var samples = new List<ChannelItem>
        {
            new()
            {
                Name = "NASA TV Public HD",
                StreamUrl = "https://ntv1.akamaized.net/hls/live/2014075/NASA-NTV1-HLS/master.m3u8",
                Group = "Science & News",
                Country = "International",
                Category = MediaCategory.TV,
                PlaylistId = samplePlaylist.Id,
                IsFavorite = true
            },
            new()
            {
                Name = "DW English Live",
                StreamUrl = "https://dwamdstream102.akamaized.net/hls/live/2015525/dwstream102/index.m3u8",
                Group = "News",
                Country = "Germany",
                Category = MediaCategory.TV,
                PlaylistId = samplePlaylist.Id,
                IsFavorite = true
            },
            new()
            {
                Name = "France 24 English",
                StreamUrl = "https://live.france24.com/hls/live/2037218-b/F24_EN_HI_HLS/master_5000.m3u8",
                Group = "News",
                Country = "France",
                Category = MediaCategory.TV,
                PlaylistId = samplePlaylist.Id
            },
            new()
            {
                Name = "Al Jazeera English HD",
                StreamUrl = "https://live-hls-web-aje.getaj.net/AJE/index.m3u8",
                Group = "News",
                Country = "Qatar",
                Category = MediaCategory.TV,
                PlaylistId = samplePlaylist.Id
            },
            new()
            {
                Name = "Red Bull TV Sports",
                StreamUrl = "https://rbmn-live.akamaized.net/hls/live/590964/BoRB-AT/master.m3u8",
                Group = "Sports",
                Country = "Austria",
                Category = MediaCategory.TV,
                PlaylistId = samplePlaylist.Id,
                IsFavorite = true
            },
            new()
            {
                Name = "Big Buck Bunny Test HD",
                StreamUrl = "https://test-streams.mux.dev/x36xhzz/x36xhzz.m3u8",
                Group = "Movies",
                Country = "Demo",
                Category = MediaCategory.TV,
                PlaylistId = samplePlaylist.Id
            },
            new()
            {
                Name = "SomaFM Groove Salad",
                StreamUrl = "https://ice2.somafm.com/groovesalad-128-mp3",
                Group = "Chill & Ambient",
                Country = "USA",
                Category = MediaCategory.Radio,
                PlaylistId = samplePlaylist.Id,
                IsFavorite = true
            },
            new()
            {
                Name = "SomaFM Synthwave Space",
                StreamUrl = "https://ice2.somafm.com/spacestation-128-mp3",
                Group = "Electronic",
                Country = "USA",
                Category = MediaCategory.Radio,
                PlaylistId = samplePlaylist.Id
            },
            new()
            {
                Name = "Radio Paradise Main Mix",
                StreamUrl = "https://stream.radioparadise.com/aac-320",
                Group = "Eclectic Music",
                Country = "USA",
                Category = MediaCategory.Radio,
                PlaylistId = samplePlaylist.Id,
                IsFavorite = true
            },
            new()
            {
                Name = "BBC World Service Radio",
                StreamUrl = "http://stream.live.vc.bbcmedia.co.uk/bbc_world_service",
                Group = "News Radio",
                Country = "UK",
                Category = MediaCategory.Radio,
                PlaylistId = samplePlaylist.Id
            }
        };

        samplePlaylist.ChannelCount = samples.Count;
        state.Playlists.Add(samplePlaylist);
        state.Channels.AddRange(samples);
    }
}
