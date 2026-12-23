using System;
using System.IO;
using ForesTycoon.Rules;

namespace ForesTycoon.Audio;

/// <summary>Shared content resolution and PCM policy for game, editor validation and audition.</summary>
internal static class AudioContent
{
    internal static string Root {
        get {
            string configured = Environment.GetEnvironmentVariable("FORESTYCOON_AUDIO_DIR");
            return string.IsNullOrWhiteSpace(configured) ? Path.Combine(AppContext.BaseDirectory, "Assets", "Licensed", "Audio") : configured;
        }
    }
    /// <summary>Music is streamed to the device, so a track may be longer than a preloaded effect.</summary>
    internal const int MaxTrackBytes = 256 * 1024 * 1024;
    internal static bool Exists(string root, string relative) => File.Exists(Locate(root, relative));
    internal static PcmWave Read(string root, string relative, int limit = PcmWave.MaxFileBytes)
    {
        using var stream = File.OpenRead(Locate(root, relative));
        return PcmWave.Read(stream, limit);
    }
    private static string Locate(string root, string relative)
    {
        PresentationBindings.ValidateAssetPath(relative, ".wav");
        // "Library/…" sounds come from the content library, whatever the audio folder is.
        string path = relative.StartsWith(ContentFiles.Library, StringComparison.Ordinal) ? ContentFiles.Find(relative) : Path.Combine(root, relative);
        if (!File.Exists(path) && relative.StartsWith("estate/", StringComparison.Ordinal))
            path = Path.Combine(AppContext.BaseDirectory, "Assets", "Audio", relative);
        return path;
    }
    internal static PcmWave TryRead(string root, string relative, string eventId, Action<string> log)
    {
        // Malformed bindings are errors; optional missing/corrupt assets are logged and skipped.
        PresentationBindings.ValidateAssetPath(relative, ".wav");
        try { return Read(root, relative); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) {
            log($"Audio cue {eventId} skipped: {e.Message}"); return null;
        }
    }
    internal static short[] Mono(PcmWave wave)
    {
        if (wave.Channels == 1) return wave.Samples;
        var mono = new short[wave.Samples.Length / 2];
        for (int i = 0; i < mono.Length; i++) mono[i] = (short)(((int)wave.Samples[i * 2] + wave.Samples[i * 2 + 1]) / 2);
        return mono;
    }
}
