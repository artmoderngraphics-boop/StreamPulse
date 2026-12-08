using System.Diagnostics;
using System.IO;
using LibVLCSharp.Shared;

namespace StreamPulse.Services;

public static class VlcHostService
{
    private static LibVLC? _sharedLibVlc;
    private static readonly object SyncLock = new();
    public static bool IsInitialized { get; private set; }
    public static string? InitError { get; private set; }

    public static LibVLC? GetOrCreateLibVlc()
    {
        if (_sharedLibVlc != null) return _sharedLibVlc;

        lock (SyncLock)
        {
            if (_sharedLibVlc != null) return _sharedLibVlc;

            try
            {
                Core.Initialize();
                _sharedLibVlc = new LibVLC(
                    "--network-caching=1800",
                    "--live-caching=1800",
                    "--http-reconnect",
                    "--no-video-title-show",
                    "--quiet");
                IsInitialized = true;
            }
            catch (Exception ex)
            {
                InitError = ex.Message;
                IsInitialized = false;
            }

            return _sharedLibVlc;
        }
    }

    public static string? FindExternalVlcExecutable(string? customPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customPath) && File.Exists(customPath))
            return customPath;

        string[] candidates =
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "VideoLAN", "VLC", "vlc.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "VideoLAN", "VLC", "vlc.exe"),
            @"C:\Program Files\VideoLAN\VLC\vlc.exe",
            @"C:\Program Files (x86)\VideoLAN\VLC\vlc.exe"
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    public static bool LaunchExternalVlc(string streamUrl, string title, string? customPath = null)
    {
        var exe = FindExternalVlcExecutable(customPath);
        if (string.IsNullOrEmpty(exe))
            return false;

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = $"\"{streamUrl}\" --meta-title=\"{title.Replace("\"", "'")}\"",
                UseShellExecute = true
            };
            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void DisposeShared()
    {
        lock (SyncLock)
        {
            try { _sharedLibVlc?.Dispose(); } catch { }
            _sharedLibVlc = null;
        }
    }
}
