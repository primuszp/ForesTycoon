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
    private static readonly System.Collections.Generic.HashSet<string> missing = new(StringComparer.Ordinal);
    private static int reported;

    internal static bool Exists(string root, string relative) => File.Exists(Locate(root, relative)) || !Missing(relative);

    // Each absent file is noted once; a package without the sound library lacks dozens, and a line for each hides real faults.
    private static bool Missing(string relative) { lock (missing) missing.Add(relative); return true; }

    /// <summary>One line for all the sound files not found since the last call; null when there is nothing new.</summary>
    internal static string TakeMissingSummary()
    {
        lock (missing) {
            if (missing.Count == reported) return null;
            reported = missing.Count;
            return $"{reported} hangfájl hiányzik; a játék nélkülük fut.";
        }
    }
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
        if (!Exists(root, relative)) return null;
        try { return Read(root, relative); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) {
            log($"Audio cue {eventId} skipped: {e.Message}"); return null;
        }
    }
}
