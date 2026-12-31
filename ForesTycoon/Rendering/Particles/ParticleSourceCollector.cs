using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    internal enum ParticleKind : byte { Flame, Smoke, Ember, Dust, Fume, Steam }

    /// <summary>One emitter: the GPU derives every particle of it from time and <see cref="Seed"/>, so it holds no state.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct ParticleSource(Vector3 Position, float Radius, float Intensity, float Seed, float Age, float Kind);

    /// <summary>Gathers the particle emitters of the disturbances, nearest the camera first when over the cap.</summary>
    internal static class ParticleSourceCollector
    {
        internal const int MaxSources = 2048;
        // Dust rings show for this long after a tree falls, in presentation seconds.
        internal const float DustSeconds = 3;

        internal static void Collect(IReadOnlyDictionary<int, FireCell> fires, IReadOnlyList<(int Tile, float Age)> falls,
            Func<int, (Vector3 Centre, float Span)?> tile, Vector3 camera, List<ParticleSource> into)
        {
            into.Clear();
            foreach (var (id, fire) in fires) {
                if (tile(id) is not { } t) continue;
                // A freshly caught tile starts at a low simulated intensity; show it as a real blaze from the first frame.
                float intensity = Math.Clamp(.45f + .55f * fire.Intensity, 0, 1);
                into.Add(new(t.Centre, t.Span * .42f, intensity, id, 0, (float)ParticleKind.Flame));
                into.Add(new(t.Centre, t.Span * .3f, intensity, id + .5f, 0, (float)ParticleKind.Smoke));
                into.Add(new(t.Centre, t.Span * .35f, intensity, id + .25f, 0, (float)ParticleKind.Ember));
            }
            foreach (var (id, age) in falls)
                if (age < DustSeconds && tile(id) is { } t) into.Add(new(t.Centre, t.Span * .4f, 1, id, age, (float)ParticleKind.Dust));
            if (into.Count > MaxSources) {
                into.Sort((a, b) => (a.Position - camera).LengthSquared.CompareTo((b.Position - camera).LengthSquared));
                into.RemoveRange(MaxSources, into.Count - MaxSources);
            }
        }
    }
}
