using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Xml;
using StreamPulse.Models;

namespace StreamPulse.Services;

public class EpgService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly Dictionary<string, List<EpgProgram>> _programsByChannel = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _displayNameToChannelId = new(StringComparer.OrdinalIgnoreCase);

    public int TotalProgramsLoaded => _programsByChannel.Values.Sum(v => v.Count);

    public async Task<int> LoadXmltvFromUrlAsync(string url, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return 0;

        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        await using var networkStream = await response.Content.ReadAsStreamAsync(ct);
        Stream xmlStream = networkStream;

        if (url.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ||
            response.Content.Headers.ContentEncoding.Contains("gzip", StringComparer.OrdinalIgnoreCase))
        {
            xmlStream = new GZipStream(networkStream, CompressionMode.Decompress);
        }

        await using (xmlStream)
        {
            return await Task.Run(() => ParseXmltvStream(xmlStream), ct);
        }
    }

    public async Task<int> LoadXmltvFromFileAsync(string filePath, CancellationToken ct = default)
    {
        if (!File.Exists(filePath)) return 0;
        await using var fs = File.OpenRead(filePath);
        Stream xmlStream = filePath.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)
            ? new GZipStream(fs, CompressionMode.Decompress)
            : fs;

        await using (xmlStream)
        {
            return await Task.Run(() => ParseXmltvStream(xmlStream), ct);
        }
    }

    private int ParseXmltvStream(Stream stream)
    {
        _programsByChannel.Clear();
        _displayNameToChannelId.Clear();
        int count = 0;

        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            IgnoreWhitespace = true,
            IgnoreComments = true
        };

        using var reader = XmlReader.Create(stream, settings);
        var cutoffPast = DateTime.Now.AddHours(-6);
        var cutoffFuture = DateTime.Now.AddHours(36);

        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element) continue;

            if (reader.Name.Equals("channel", StringComparison.OrdinalIgnoreCase))
            {
                var id = reader.GetAttribute("id") ?? string.Empty;
                using var sub = reader.ReadSubtree();
                while (sub.Read())
                {
                    if (sub.NodeType == XmlNodeType.Element && sub.Name.Equals("display-name", StringComparison.OrdinalIgnoreCase))
                    {
                        var disp = sub.ReadElementContentAsString().Trim();
                        if (!string.IsNullOrEmpty(disp) && !string.IsNullOrEmpty(id))
                            _displayNameToChannelId[disp] = id;
                    }
                }
            }
            else if (reader.Name.Equals("programme", StringComparison.OrdinalIgnoreCase))
            {
                var chId = reader.GetAttribute("channel") ?? string.Empty;
                var startRaw = reader.GetAttribute("start") ?? string.Empty;
                var stopRaw = reader.GetAttribute("stop") ?? string.Empty;

                if (!TryParseXmltvDate(startRaw, out var start) || !TryParseXmltvDate(stopRaw, out var end))
                    continue;

                if (end < cutoffPast || start > cutoffFuture)
                    continue;

                string title = string.Empty;
                string desc = string.Empty;
                string cat = string.Empty;

                using var sub = reader.ReadSubtree();
                while (sub.Read())
                {
                    if (sub.NodeType != XmlNodeType.Element) continue;
                    if (sub.Name.Equals("title", StringComparison.OrdinalIgnoreCase))
                        title = sub.ReadElementContentAsString();
                    else if (sub.Name.Equals("desc", StringComparison.OrdinalIgnoreCase))
                        desc = sub.ReadElementContentAsString();
                    else if (sub.Name.Equals("category", StringComparison.OrdinalIgnoreCase))
                        cat = sub.ReadElementContentAsString();
                }

                if (string.IsNullOrWhiteSpace(chId) || string.IsNullOrWhiteSpace(title))
                    continue;

                if (!_programsByChannel.TryGetValue(chId, out var list))
                {
                    list = new List<EpgProgram>();
                    _programsByChannel[chId] = list;
                }

                list.Add(new EpgProgram
                {
                    ChannelId = chId,
                    Title = title.Trim(),
                    Description = desc.Trim(),
                    Category = cat.Trim(),
                    StartTime = start,
                    EndTime = end
                });
                count++;
            }
        }

        foreach (var list in _programsByChannel.Values)
            list.Sort((a, b) => a.StartTime.CompareTo(b.StartTime));

        return count;
    }

    public List<EpgProgram> GetProgramsForChannel(ChannelItem channel)
    {
        if (!string.IsNullOrWhiteSpace(channel.TvgId) &&
            _programsByChannel.TryGetValue(channel.TvgId, out var byTvg))
        {
            return byTvg;
        }

        if (_programsByChannel.TryGetValue(channel.Name, out var byExactName))
            return byExactName;

        if (_displayNameToChannelId.TryGetValue(channel.Name, out var mappedId) &&
            _programsByChannel.TryGetValue(mappedId, out var byMapped))
        {
            return byMapped;
        }

        return GenerateSmartFallbackGuide(channel);
    }

    public EpgProgram? GetCurrentProgram(ChannelItem channel)
    {
        var programs = GetProgramsForChannel(channel);
        var now = DateTime.Now;
        return programs.FirstOrDefault(p => now >= p.StartTime && now < p.EndTime);
    }

    private static List<EpgProgram> GenerateSmartFallbackGuide(ChannelItem channel)
    {
        // When external XMLTV doesn't list a channel yet, provide clean live time-blocks
        var baseHour = new DateTime(DateTime.Now.Year, DateTime.Now.Month, DateTime.Now.Day, DateTime.Now.Hour, 0, 0);
        var list = new List<EpgProgram>();
        for (int i = -1; i < 6; i++)
        {
            var st = baseHour.AddHours(i);
            var et = st.AddHours(1);
            list.Add(new EpgProgram
            {
                ChannelId = channel.Id,
                Title = channel.IsRadio
                    ? $"{channel.Name} — Live Radio Broadcast"
                    : $"{channel.Name} — Live {channel.Group} Programming",
                Description = "Load an XMLTV EPG URL in Playlist Manager or EPG Guide to view detailed show titles.",
                Category = channel.Group,
                StartTime = st,
                EndTime = et
            });
        }
        return list;
    }

    private static bool TryParseXmltvDate(string raw, out DateTime localTime)
    {
        localTime = DateTime.MinValue;
        if (string.IsNullOrWhiteSpace(raw) || raw.Length < 14) return false;

        var core = raw[..14];
        var rest = raw.Length > 14 ? raw[14..].Trim() : "+0000";

        if (!DateTime.TryParseExact(core, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            return false;

        if (rest.Length >= 5 && (rest[0] == '+' || rest[0] == '-'))
        {
            if (int.TryParse(rest[1..3], out var hh) && int.TryParse(rest[3..5], out var mm))
            {
                var offset = new TimeSpan(hh, mm, 0);
                if (rest[0] == '-') offset = -offset;
                var dto = new DateTimeOffset(dt, offset);
                localTime = dto.LocalDateTime;
                return true;
            }
        }

        localTime = DateTime.SpecifyKind(dt, DateTimeKind.Utc).ToLocalTime();
        return true;
    }
}
