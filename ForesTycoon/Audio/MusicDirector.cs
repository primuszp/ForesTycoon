using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;

namespace ForesTycoon.Audio;

internal readonly record struct MusicState(bool Drama, bool Storm, double RainMillimetresPerHour, double YearFraction);

internal interface IMusicOutput : IDisposable
{
    /// <summary>A track is loading or sounding (one that fades out does not count).</summary>
    bool Playing { get; }
    /// <summary>The track the last <see cref="Play"/> could not read; null when it was fine.</summary>
    string Failed { get; }
    void Play(string file, float gain, double fade);
    void Stop(double fade);
    void Update(double seconds, float volume, bool active);
}

/// <summary>Chooses the background music: the first mood that applies and has a track. Reads the world, never changes it.</summary>
internal sealed class MusicDirector(IMusicOutput output, MusicBinding music, Func<string, bool> exists, Random random = null) : IDisposable
{
    internal const double SettleSeconds = 4, RainThreshold = .5;
    private readonly Random random = random ?? new();
    private readonly Dictionary<string, string[]> tracks = MusicMoods.All.ToDictionary(m => m.Key,
        m => music.Enabled && music.Mood(m.Key).Enabled ? music.Mood(m.Key).Tracks.Distinct().Where(exists).ToArray() : Array.Empty<string>());
    private readonly Dictionary<string, int> next = new();
    private string wanted;
    private double settled, played, silence;

    internal string Mood { get; private set; }
    internal string Track { get; private set; }
    internal bool HasMusic => tracks.Values.Any(t => t.Length > 0);

    /// <summary>The first mood of the precedence list that applies and has music; null for silence.</summary>
    internal string Choose(MusicState state)
    {
        double year = double.IsFinite(state.YearFraction) ? state.YearFraction - Math.Floor(state.YearFraction) : 0;
        string season = MusicMoods.Seasons[Math.Min(3, (int)(year * 4))];
        foreach (var (key, _, _, _) in MusicMoods.All) {
            bool applies = key switch { MusicMoods.Drama => state.Drama, MusicMoods.Storm => state.Storm,
                MusicMoods.Rain => state.RainMillimetresPerHour >= RainThreshold, _ => key == season };
            if (applies && tracks[key].Length > 0) return key;
        }
        return null;
    }

    internal void Update(MusicState state, double seconds, float volume, bool active)
    {
        double dt = double.IsFinite(seconds) ? Math.Clamp(seconds, 0, .25) : 0;
        output.Update(dt, AmbientSoundscape.Unit(volume * music.Gain), active);
        if (!active) return;
        if (output.Failed is { } broken) {
            // A file that cannot be read leaves every playlist, so the music never spins on it.
            foreach (string key in tracks.Keys.ToArray()) if (tracks[key].Contains(broken)) tracks[key] = tracks[key].Where(t => t != broken).ToArray();
            Track = null; silence = music.Gap;
        }
        string mood = Choose(state);
        if (mood != wanted) { wanted = mood; settled = 0; } else settled += dt;
        if (output.Playing) { played += dt; silence = 0; } else { silence += dt; Track = null; }
        bool urgent = wanted == MusicMoods.Drama;
        if (wanted != Mood) {
            // Weather flickers, and at a fast calendar the seasons do too: neither may chop the music up.
            if (Mood != null && !urgent && (settled < SettleSeconds || output.Playing && played < music.MinimumPlay)) return;
            Mood = wanted;
            if (Mood == null) { output.Stop(music.Fade); Track = null; }
            else if (!output.Playing || !tracks[Mood].Contains(Track)) Start();   // A track both moods share plays on.
        }
        else if (Mood != null && !output.Playing && silence >= music.Gap) Start();
    }

    private void Start()
    {
        var list = tracks[Mood];
        int at = next.GetValueOrDefault(Mood, music.Shuffle ? random.Next(list.Length) : 0) % list.Length;
        Track = list[at];
        // The step is never a whole round, so a shuffled list does not repeat a track at once.
        next[Mood] = at + (music.Shuffle && list.Length > 1 ? 1 + random.Next(list.Length - 1) : 1);
        played = silence = 0;
        output.Play(Track, (float)music.Mood(Mood).Gain, music.Fade);
    }

    public void Dispose() => output.Dispose();
}
