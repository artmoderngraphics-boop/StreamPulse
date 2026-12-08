using YoutubeExplode;

namespace StreamPulse.Services;

public class YouTubeStreamResolver
{
    private readonly YoutubeClient _youtube = new();

    public static bool IsYouTubeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        return url.Contains("youtube.com/watch", StringComparison.OrdinalIgnoreCase) ||
               url.Contains("youtube.com/live/", StringComparison.OrdinalIgnoreCase) ||
               url.Contains("youtu.be/", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<(string ResolvedUrl, string? Title)> ResolveLiveOrVideoUrlAsync(string youtubeUrl, CancellationToken ct = default)
    {
        try
        {
            var video = await _youtube.Videos.GetAsync(youtubeUrl, ct);

            // Try live HLS manifest first (best for 24/7 YouTube Live TV channels)
            try
            {
                var hlsUrl = await _youtube.Videos.Streams.GetHttpLiveStreamUrlAsync(video.Id, ct);
                if (!string.IsNullOrWhiteSpace(hlsUrl))
                    return (hlsUrl, video.Title);
            }
            catch
            {
                // Not a live stream or HLS manifest unavailable; fallback to muxed stream
            }

            var manifest = await _youtube.Videos.Streams.GetManifestAsync(video.Id, ct);
            var muxed = manifest.GetMuxedStreams().OrderByDescending(s => s.VideoQuality).FirstOrDefault();
            if (muxed != null)
                return (muxed.Url, video.Title);

            var audioOnly = manifest.GetAudioOnlyStreams().OrderByDescending(s => s.Bitrate).FirstOrDefault();
            if (audioOnly != null)
                return (audioOnly.Url, video.Title);
        }
        catch
        {
            // Fallback to passing original URL to LibVLC (which has its own lua youtube script)
        }

        return (youtubeUrl, null);
    }
}
