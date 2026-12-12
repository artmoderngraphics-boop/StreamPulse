using System.Diagnostics;
using System.IO;
using LibVLCSharp.Shared;

namespace StreamPulse.Services;

public static class VlcHostService
{
    private static bool _coreInitialized;
    private static LibVLC? _mainLibVlc;
    private static LibVLC? _miniLibVlc;
    private static readonly object SyncLock = new();

    public static bool IsInitialized { get; private set; }
    public static string? InitError { get; private set; }

    private static void EnsureCore()
    {
        if (_coreInitialized) return;
        Core.Initialize();
        _coreInitialized = true;
    }

    public static LibVLC? GetMainLibVlc()
    {
        if (_mainLibVlc != null) return _mainLibVlc;

        lock (SyncLock)
        {
            if (_mainLibVlc != null) return _mainLibVlc;
            try
            {
                EnsureCore();
                // Use DirectSound ("--aout=directsound") instead of mmdevice WASAPI!
                // On Windows, VLC's default mmdevice binds both players to the same Windows Process Audio Session,
                // causing Volume/Mute on one player to change the other! DirectSound gives each player its own
                // 100% independent per-buffer volume & mute control!
                _mainLibVlc = new LibVLC(
                    "--aout=directsound",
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
            return _mainLibVlc;
        }
    }

    /// <summary>
    /// Separate dedicated LibVLC instance for the Floating Mini TV (PiP).
    /// Uses DirectSound for 100% independent audio volume/mute + software decoding for zero GPU crash!
    /// </summary>
    public static LibVLC? GetMiniLibVlc()
    {
        if (_miniLibVlc != null) return _miniLibVlc;

        lock (SyncLock)
        {
            if (_miniLibVlc != null) return _miniLibVlc;
            try
            {
                EnsureCore();
                _miniLibVlc = new LibVLC(
                    "--aout=directsound",
                    "--avcodec-hw=none",
                    "--network-caching=2000",
                    "--live-caching=2000",
                    "--http-reconnect",
                    "--no-video-title-show",
                    "--quiet");
                IsInitialized = true;
            }
            catch (Exception ex)
            {
                InitError = ex.Message;
            }
            return _miniLibVlc;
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
            try { _miniLibVlc?.Dispose(); } catch { }
            try { _mainLibVlc?.Dispose(); } catch { }
            _miniLibVlc = null;
            _mainLibVlc = null;
        }
    }
}
