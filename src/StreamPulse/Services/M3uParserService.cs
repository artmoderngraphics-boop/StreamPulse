using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using StreamPulse.Models;

namespace StreamPulse.Services;

public class M3uParseResult
{
    public List<ChannelItem> Channels { get; set; } = new();
    public string? DiscoveredXmltvUrl { get; set; }
}

public class M3uParserService
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) StreamPulse/1.0 VLC/3.0.21");
        return client;
    }

    private static readonly Regex AttrRegex = new(@"([a-zA-Z0-9_-]+)\s*=\s*""([^""]*)""", RegexOptions.Compiled);

    private static readonly string[] RadioKeywords =
    {
        "radio", "fm", "am ", "audio", "podcast", "shoutcast", "icecast", "mp3", "aac", "somafm"
    };

    public async Task<M3uParseResult> ParseFromUrlAsync(string url, string playlistId, CancellationToken ct = default)
    {
        // Support direct single stream URL or YouTube Live link pasted directly
        if (YouTubeStreamResolver.IsYouTubeUrl(url) || IsDirectSingleStreamUrl(url))
        {
            var singleName = YouTubeStreamResolver.IsYouTubeUrl(url)
                ? "YouTube Live Stream"
                : Path.GetFileNameWithoutExtension(new Uri(url).AbsolutePath);
            if (string.IsNullOrWhiteSpace(singleName) || singleName.Equals("index", StringComparison.OrdinalIgnoreCase) || singleName.Equals("master", StringComparison.OrdinalIgnoreCase))
                singleName = $"Live Stream ({new Uri(url).Host})";

            return new M3uParseResult
            {
                Channels = new List<ChannelItem>
                {
                    new()
                    {
                        Name = singleName,
                        StreamUrl = url.Trim(),
                        Group = YouTubeStreamResolver.IsYouTubeUrl(url) ? "YouTube Live" : "Direct Streams",
                        Category = GuessCategory(singleName, "Direct", url, false),
                        PlaylistId = playlistId
                    }
                }
            };
        }

        var content = await Http.GetStringAsync(url, ct);
        if (!content.Contains("#EXTINF", StringComparison.OrdinalIgnoreCase) && !content.Contains("http", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("URL did not return a valid M3U/M3U8 playlist or stream.");

        // If user pasted a direct master.m3u8 HLS stream rather than a channel list M3U
        if (content.Contains("#EXT-X-STREAM-INF", StringComparison.OrdinalIgnoreCase) || content.Contains("#EXT-X-TARGETDURATION", StringComparison.OrdinalIgnoreCase))
        {
            var hostName = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "HLS Stream";
            return new M3uParseResult
            {
                Channels = new List<ChannelItem>
                {
                    new()
                    {
                        Name = $"Live HLS ({hostName})",
                        StreamUrl = url.Trim(),
                        Group = "Direct HLS",
                        Category = MediaCategory.TV,
                        PlaylistId = playlistId
                    }
                }
            };
        }

        return ParseContent(content, playlistId);
    }

    public async Task<M3uParseResult> ParseFromFileAsync(string filePath, string playlistId, CancellationToken ct = default)
    {
        var content = await File.ReadAllTextAsync(filePath, ct);
        return ParseContent(content, playlistId);
    }

    public M3uParseResult ParseContent(string content, string playlistId)
    {
        var result = new M3uParseResult();
        if (string.IsNullOrWhiteSpace(content))
            return result;

        var lines = content.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries);

        Dictionary<string, string>? pendingAttrs = null;
        string pendingTitle = string.Empty;
        string pendingGroupFromExtGrp = string.Empty;

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line))
                continue;

            if (line.StartsWith("#EXTM3U", StringComparison.OrdinalIgnoreCase))
            {
                var headerAttrs = ExtractAttributes(line);
                if (headerAttrs.TryGetValue("url-tvg", out var urlTvg) && !string.IsNullOrWhiteSpace(urlTvg))
                    result.DiscoveredXmltvUrl = urlTvg.Split(',')[0].Trim();
                else if (headerAttrs.TryGetValue("x-tvg-url", out var xTvg) && !string.IsNullOrWhiteSpace(xTvg))
                    result.DiscoveredXmltvUrl = xTvg.Split(',')[0].Trim();
                continue;
            }

            if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase))
            {
                pendingAttrs = ExtractAttributes(line);
                var commaIdx = line.LastIndexOf(',');
                pendingTitle = commaIdx >= 0 && commaIdx < line.Length - 1
                    ? line[(commaIdx + 1)..].Trim()
                    : "Unnamed Channel";
                continue;
            }

            if (line.StartsWith("#EXTGRP:", StringComparison.OrdinalIgnoreCase))
            {
                pendingGroupFromExtGrp = line[8..].Trim();
                continue;
            }

            if (line.StartsWith('#'))
                continue;

            // Stream URL line
            if (line.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("rtmp://", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("mms://", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("udp://", StringComparison.OrdinalIgnoreCase))
            {
                var attrs = pendingAttrs ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                var name = !string.IsNullOrWhiteSpace(pendingTitle)
                    ? pendingTitle
                    : (attrs.TryGetValue("tvg-name", out var tn) && !string.IsNullOrWhiteSpace(tn) ? tn : $"Channel {result.Channels.Count + 1}");

                var logo = attrs.TryGetValue("tvg-logo", out var lg) ? lg : string.Empty;
                var group = attrs.TryGetValue("group-title", out var gt) && !string.IsNullOrWhiteSpace(gt)
                    ? gt
                    : (!string.IsNullOrWhiteSpace(pendingGroupFromExtGrp) ? pendingGroupFromExtGrp : "General");
                var country = attrs.TryGetValue("tvg-country", out var cn) ? cn : string.Empty;
                var tvgId = attrs.TryGetValue("tvg-id", out var tid) ? tid : string.Empty;
                var isRadioAttr = attrs.TryGetValue("radio", out var radVal) &&
                                  (radVal.Equals("true", StringComparison.OrdinalIgnoreCase) || radVal == "1");

                var category = GuessCategory(name, group, line, isRadioAttr);

                result.Channels.Add(new ChannelItem
                {
                    Name = name,
                    StreamUrl = line,
                    LogoUrl = logo,
                    Group = group,
                    Country = country,
                    TvgId = tvgId,
                    Category = category,
                    PlaylistId = playlistId
                });

                pendingAttrs = null;
                pendingTitle = string.Empty;
                pendingGroupFromExtGrp = string.Empty;
            }
        }

        return result;
    }

    private static bool IsDirectSingleStreamUrl(string url)
    {
        var lower = url.ToLowerInvariant();
        return lower.EndsWith(".mp3") || lower.EndsWith(".aac") || lower.EndsWith(".ogg") ||
               lower.EndsWith(".ts") || lower.StartsWith("rtmp://") || lower.StartsWith("rtsp://");
    }

    private static Dictionary<string, string> ExtractAttributes(string line)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in AttrRegex.Matches(line))
        {
            dict[m.Groups[1].Value] = m.Groups[2].Value;
        }
        return dict;
    }

    public static MediaCategory GuessCategory(string name, string group, string url, bool explicitRadioFlag)
    {
        if (explicitRadioFlag)
            return MediaCategory.Radio;

        var lowerUrl = url.ToLowerInvariant();
        if (lowerUrl.EndsWith(".mp3") || lowerUrl.EndsWith(".aac") || lowerUrl.EndsWith(".ogg") || lowerUrl.Contains("icecast") || lowerUrl.Contains("somafm"))
            return MediaCategory.Radio;

        var combined = $"{name} {group}".ToLowerInvariant();
        if (RadioKeywords.Any(k => combined.Contains(k)) && !combined.Contains("tv"))
            return MediaCategory.Radio;

        return MediaCategory.TV;
    }
}
