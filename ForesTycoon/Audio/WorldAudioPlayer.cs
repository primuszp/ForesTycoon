using System;
using ForesTycoon.Rules;

namespace ForesTycoon.Audio;

/// <summary>Window-owned device and preferences. Playback only consumes the frame that was presented.</summary>
internal sealed class WorldAudioPlayer(bool keepCurrent = false) : IDisposable
{
    private readonly OpenAlPlayback playback = new(keepCurrent);
    private AmbientSoundscape ambient;
    private SpatialMachineAudio machines;
    private string ambientRevision, machineRevision;
    private TerrainMap map;
    internal float Master = .7f, Ambience = .7f, Wildlife = .6f;
    internal bool Muted;
    internal bool Available => ambient != null || machines != null;
    internal bool MachineAudioAvailable => machines != null;
    internal int ActiveVoices => (machines?.Output as OpenAlAudioOutput)?.ActiveSpatialVoices ?? 0;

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
        if (ambient == null) return;
        ambient.MasterVolume = Master; ambient.AmbienceVolume = Ambience; ambient.WildlifeVolume = Wildlife;
        ambient.Muted = Muted;
        try { ambient.Update(frame?.Ambience ?? default, elapsed, active, frame?.Tuning); }
        catch (InvalidOperationException e) { Console.Error.WriteLine(e.Message); ambient.Dispose(); ambient = null; }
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
    }

    public void Dispose() { ambient?.Dispose(); machines?.Dispose(); playback.Dispose(); }
}
