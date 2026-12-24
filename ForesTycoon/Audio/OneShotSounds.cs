using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;
using OpenTK.Mathematics;

namespace ForesTycoon.Audio;

/// <summary>Turns game events into sounds: which variant, how loud, and not too often.</summary>
internal sealed class EventSoundPlayer : IDisposable
{
    // A placed event is full loudness this near and silent beyond the far limit, metres.
    private static readonly SpatialSoundBinding Reach = new() { ReferenceDistance = 25, MaxDistance = 400 };
    private readonly IOneShotOutput output;
    private readonly PresentationProfile profile;
    private readonly Random random = new();
    private readonly Dictionary<string, string[]> files;
    private readonly Dictionary<string, double> quietUntil = new();
    private double now;

    internal EventSoundPlayer(IOneShotOutput output, PresentationProfile profile, Func<string, bool> exists)
    {
        this.output = output; this.profile = profile;
        files = profile.EventSounds.ToDictionary(e => e.Key, e => e.Value.Enabled ? e.Value.Files.Where(exists).ToArray() : Array.Empty<string>());
        output.Prepare(files.Values.SelectMany(f => f).Distinct());
    }

    internal void Update(double seconds) { now += double.IsFinite(seconds) ? Math.Max(0, seconds) : 0; output.Update(); }

    internal void Raise(string key, Vector3? at, Vector3 listener, Matrix4 orientation, float volume)
    {
        if (!files.TryGetValue(key, out var variants) || variants.Length == 0 || now < quietUntil.GetValueOrDefault(key)) return;
        var binding = profile.EventSounds[key];
        float gain = AmbientSoundscape.Unit(volume * binding.Gain);
        Vector3? relative = null;
        if (at is { } place && GameSounds.Find(key).Placed) {
            var delta = (place - listener) / Engine.WorldScale.MetresToWorld;
            gain *= SpatialMachineAudio.Attenuation(delta.Length, Reach);
            var turned = Vector3.TransformVector(delta, orientation); turned.Z = -turned.Z; relative = turned;
        }
        if (!(gain > .001f)) return;
        quietUntil[key] = now + binding.Pause;
        output.Play(variants[random.Next(variants.Length)], gain, relative);
    }

    internal void Silence() => output.Silence();

    public void Dispose() => output.Dispose();
}
