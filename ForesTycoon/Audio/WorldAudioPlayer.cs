using System;
using System.Collections.Generic;
using System.IO;
using ForesTycoon.Rules;
using OpenTK.Mathematics;

namespace ForesTycoon.Audio;

/// <summary>Window-owned device and preferences. Playback only consumes the frame that was presented.</summary>
internal sealed class WorldAudioPlayer(bool keepCurrent = false, bool playsMusic = false) : IDisposable
{
    private readonly OpenAlPlayback playback = new(keepCurrent);
    private AmbientSoundscape ambient;
    private SpatialMachineAudio machines;
    private EventSoundPlayer events;
    private MusicDirector music;
    private readonly List<(string Event, Vector3? At)> raised = new();
    private string ambientRevision, machineRevision, eventRevision, musicRevision;
    private TerrainMap map;
    internal float Master = .7f, Ambience = .7f, Wildlife = .6f, Effects = .7f, Music = .6f;
    internal bool Muted;
    internal bool Available => ambient != null || machines != null || events != null || music != null;
    internal bool MachineAudioAvailable => machines != null;
    internal int ActiveVoices => (machines?.Output as OpenAlAudioOutput)?.ActiveSpatialVoices ?? 0;

    /// <summary>The mood and track that play now, for the player; null without music.</summary>
    internal (string Mood, string Track)? NowPlaying => music is { Track: { } track } ? (music.Mood, track) : null;

    /// <summary>A game event happened; it sounds with the next mixed frame.</summary>
    internal void Raise(string gameEvent, Vector3? at = null) { if (raised.Count < 64) raised.Add((gameEvent, at)); }

    internal void Update(WorldPresentationFrame frame, double elapsed, bool focused)
    {
        if (frame != null) {
            if (!ReferenceEquals(map, frame.Map)) {
                // A replacement world may reuse actor IDs and cue bindings. End the preceding
                // world's loops, contact sounds and ambient event timers before playing its successor.
                ambientRevision = machineRevision = null;
                map = frame.Map;
            }
            Configure(frame.Profile);
        }
        bool active = frame != null && focused && !Muted;
        if (machines != null) {
            try {
                machines.Update(frame?.Emitters ?? Array.Empty<ActorSoundSample>(), frame?.Listener ?? default,
                    frame?.Orientation ?? default, Master * Ambience, active && !frame.Ambience.Paused);
            } catch (InvalidOperationException e) {
                Console.Error.WriteLine(e.Message); machines.Dispose(); machines = null;
            }
        }
        try { UpdateEvents(frame, elapsed, active); }
        catch (InvalidOperationException e) { Console.Error.WriteLine(e.Message); events.Dispose(); events = null; }
        finally { raised.Clear(); }
        try {
            music?.Update(frame == null ? default : new(frame.Drama, frame.Ambience.Storm, frame.Ambience.RainMillimetresPerHour, frame.Ambience.YearFraction),
                elapsed, Master * Music, active);
        } catch (InvalidOperationException e) { Console.Error.WriteLine(e.Message); music.Dispose(); music = null; }
        if (ambient == null) return;
        ambient.MasterVolume = Master; ambient.AmbienceVolume = Ambience; ambient.WildlifeVolume = Wildlife;
        ambient.Muted = Muted;
        try { ambient.Update(frame?.Ambience ?? default, elapsed, active, frame?.Tuning); }
        catch (InvalidOperationException e) { Console.Error.WriteLine(e.Message); ambient.Dispose(); ambient = null; }
    }

    private bool silenced;
    private void UpdateEvents(WorldPresentationFrame frame, double elapsed, bool active)
    {
        if (events == null) return;
        events.Update(elapsed);
        if (Muted != silenced && (silenced = Muted)) events.Silence();
        if (active) foreach (var (key, at) in raised) events.Raise(key, at, frame.Listener, frame.Orientation, Master * Effects);
    }

    private static T Create<T>(string what, Func<T> create) where T : class
    {
        try { return create(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException
            or TypeInitializationException or InvalidOperationException) { Console.Error.WriteLine($"{what} disabled: {e.Message}"); return null; }
    }

    private void Configure(PresentationProfile profile)
    {
        if (ambientRevision != profile.SoundRevision) {
            ambient?.Dispose();
            ambientRevision = profile.SoundRevision;
            ambient = OpenAlAudioOutput.TryCreate(AudioContent.Root, Console.Error.WriteLine, profile, playback);
        }
        if (machineRevision != profile.SpatialRevision) {
            machines?.Dispose();
            machineRevision = profile.SpatialRevision;
            machines = OpenAlAudioOutput.TryCreateSpatial(AudioContent.Root, Console.Error.WriteLine, profile, playback);
        }
        bool Exists(string file) => AudioContent.Exists(AudioContent.Root, file);
        if (eventRevision != profile.EventRevision) {
            events?.Dispose();
            eventRevision = profile.EventRevision;
            events = Create("Event sounds", () => new EventSoundPlayer(new OpenAlOneShotOutput(playback, file => AudioContent.Read(AudioContent.Root, file), Console.Error.WriteLine), profile, Exists));
        }
        if (playsMusic && musicRevision != profile.MusicRevision) {
            music?.Dispose();
            musicRevision = profile.MusicRevision;
            music = Create("Music", () => new MusicDirector(new OpenAlMusicOutput(playback, file => AudioContent.Read(AudioContent.Root, file, AudioContent.MaxTrackBytes), Console.Error.WriteLine), profile.Music, Exists));
        }
        if (AudioContent.TakeMissingSummary() is { } absent) Console.Error.WriteLine(absent);
    }

    public void Dispose() { events?.Dispose(); music?.Dispose(); ambient?.Dispose(); machines?.Dispose(); playback.Dispose(); }
}
