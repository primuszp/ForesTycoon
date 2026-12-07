using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using ForesTycoon.Rules;
using OpenTK.Audio.OpenAL;

namespace ForesTycoon.Audio;

internal sealed partial class OpenAlAudioOutput
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ReadDeviceClock(ALDevice outputDevice, GetInteger64 parameter, int length, out long nanoseconds);

    internal double? DeviceLatencyMilliseconds()
    {
        using var lease = Activate();
        if (!ALC.IsExtensionPresent(device, "ALC_SOFT_device_clock")) return null;
        var address = ALC.GetProcAddress(device, "alcGetInteger64vSOFT");
        if (address == IntPtr.Zero) return null;
        Marshal.GetDelegateForFunctionPointer<ReadDeviceClock>(address)(device, GetInteger64.DeviceLatency, 1, out long value);
        return ALC.GetError(device) == AlcError.NoError && value > 0 ? value / 1_000_000d : null;
    }

    internal int SpatialStarts { get; private set; }
    internal int ActiveSpatialVoices { get { int count = 0; foreach (bool active in occupied) if (active) count++; return count; } }
    private readonly Dictionary<string, int> spatialBuffers = new(StringComparer.Ordinal);
    private int contactSource;
    private readonly Dictionary<string, int> contactBuffers = new();
    private int[] spatialSources = Array.Empty<int>();
    private SpatialVoice[] owners = Array.Empty<SpatialVoice>();
    private bool[] occupied = Array.Empty<bool>();
    internal static SpatialMachineAudio TryCreateSpatial(string root, Action<string> log, PresentationProfile profile, OpenAlPlayback playback = null)
    {
        OpenAlAudioOutput output = null;
        try {
            var waves = new Dictionary<string, PcmWave>();
            foreach (var (key, b) in profile.MachineSounds) {
                if (!b.Enabled || b.File.Length == 0) continue;
                var wave = AudioContent.TryRead(root, b.File, key, log);
                if (wave != null) waves[key] = wave;
            }
            if (waves.Count == 0) return null;
            output = new(playback); output.Initialize(new());
            using var lease = output.Activate();
            foreach (var (key, wave) in waves) {
                int buffer = AL.GenBuffer(); output.spatialBuffers.Add(key, buffer);
                var mono = AudioContent.Mono(wave);
                AL.BufferData(buffer, ALFormat.Mono16, mono, wave.SampleRate); CheckError();
            }
            if (profile.SpatialVoiceLimit > 1) foreach (var (key, binding) in profile.MachineSounds) {
                if (!waves.ContainsKey(key) || binding.ContactFile == null) continue;
                var contact = AudioContent.TryRead(root, binding.ContactFile, key, log);
                if (contact == null) continue;
                int buffer = AL.GenBuffer(); output.contactBuffers.Add(key, buffer);
                AL.BufferData(buffer, ALFormat.Mono16, AudioContent.Mono(contact), contact.SampleRate);
                CheckError();
            }
            if (output.contactBuffers.Count != 0) {
                output.contactSource = AL.GenSource();
                AL.Source(output.contactSource, ALSourceb.SourceRelative, true);
                AL.Source(output.contactSource, ALSourcef.RolloffFactor, 0);
                CheckError();
            }
            output.spatialSources = new int[profile.SpatialVoiceLimit - (output.contactSource == 0 ? 0 : 1)];
            output.owners = new SpatialVoice[output.spatialSources.Length]; output.occupied = new bool[output.spatialSources.Length];
            for (int i = 0; i < output.spatialSources.Length; i++) {
                int source = AL.GenSource(); output.spatialSources[i] = source;
                AL.Source(source, ALSourceb.SourceRelative, true); AL.Source(source, ALSourceb.Looping, true);
                AL.Source(source, ALSourcef.RolloffFactor, 0); // Shared CPU attenuation also drives source priority.
                CheckError();
            }
            var effective = profile.Capture();
            foreach (string key in new List<string>(effective.MachineSounds.Keys))
                if (!waves.ContainsKey(key)) effective.MachineSounds[key] = effective.MachineSounds[key] with { Enabled = false };
            return new(output, new(effective));
        } catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException or TypeInitializationException or InvalidOperationException) {
            output?.Dispose(); log("Machine audio disabled: " + e.Message); return null;
        }
    }
    public void Apply(ReadOnlySpan<SpatialVoice> voicesToPlay)
    {
        if (disposed) return;
        voicesToPlay = voicesToPlay[..Math.Min(voicesToPlay.Length, owners.Length)];
        using var lease = Activate();
        // Retain identities when priority order changes; a loop must not restart every frame.
        for (int i = 0; i < owners.Length; i++) {
            if (!occupied[i]) continue;
            bool keep = false;
            foreach (var voice in voicesToPlay) if (voice.Id == owners[i].Id && voice.Event == owners[i].Event) { keep = true; break; }
            if (!keep) { AL.SourceStop(spatialSources[i]); occupied[i] = false; }
        }
        foreach (var voice in voicesToPlay) {
            if (!spatialBuffers.TryGetValue(voice.Event, out int buffer)) continue;
            int slot = -1;
            for (int i = 0; i < owners.Length; i++) if (occupied[i] && owners[i].Id == voice.Id && owners[i].Event == voice.Event) { slot = i; break; }
            bool start = slot < 0;
            if (start) for (int i = 0; i < occupied.Length; i++) if (!occupied[i]) { slot = i; break; }
            if (slot < 0) continue;
            int source = spatialSources[slot];
            if (start) AL.Source(source, ALSourcei.Buffer, buffer);
            AL.Source(source, ALSourcef.Gain, voice.Gain);
            AL.Source(source, ALSource3f.Position, voice.Position.X, voice.Position.Y, voice.Position.Z);
            if (start) { AL.SourcePlay(source); SpatialStarts++; }
            owners[slot] = voice; occupied[slot] = true;
        }
        CheckError();
    }
    public void Contact(SpatialVoice? voice, bool active)
    {
        if (disposed || contactSource == 0 || active && voice == null) return;
        using var lease = Activate();
        AL.SourceStop(contactSource);
        if (active && voice is SpatialVoice hit && contactBuffers.TryGetValue(hit.Event, out int buffer)) {
            AL.Source(contactSource, ALSourcei.Buffer, buffer);
            AL.Source(contactSource, ALSourcef.Gain, hit.Gain);
            AL.Source(contactSource, ALSource3f.Position, hit.Position.X, hit.Position.Y, hit.Position.Z);
            AL.SourcePlay(contactSource);
        }
        CheckError();
    }

    private void DisposeSpatialResources()
    {
        if (contactSource != 0) { AL.SourceStop(contactSource); AL.DeleteSource(contactSource); contactSource = 0; }
        foreach (int buffer in contactBuffers.Values) AL.DeleteBuffer(buffer);
        contactBuffers.Clear();
        foreach (int source in spatialSources) if (source != 0) { AL.SourceStop(source); AL.DeleteSource(source); }
        foreach (int buffer in spatialBuffers.Values) AL.DeleteBuffer(buffer);
        spatialBuffers.Clear(); spatialSources = Array.Empty<int>();
    }
}
