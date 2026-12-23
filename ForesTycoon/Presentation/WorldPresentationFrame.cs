using System;
using System.Collections.Generic;
using ForesTycoon.Audio;
using ForesTycoon.Rules;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>One window's reusable frame. Capture before drawing, collect engine positions in the
/// colour pass before culling, then mix before advancing the world or starting another frame.</summary>
internal sealed class WorldPresentationFrame
{
    private readonly List<ActorSoundSample> emitters = new();
    internal IReadOnlyList<ActorSoundSample> Emitters => emitters;
    internal TerrainMap Map { get; private set; }
    internal TimberInventory Timber { get; private set; }
    internal PresentationProfile Profile { get; private set; }
    internal GameTuning Tuning { get; private set; }
    internal EnvironmentSample Environment { get; private set; }
    internal AmbientState Ambience { get; private set; }
    /// <summary>Set by the presenter once the frame's events are known.</summary>
    internal bool Drama { get; set; }
    internal Vector3 Listener { get; private set; }
    internal Matrix4 Orientation { get; private set; }
    internal RenderContext View { get; private set; }

    internal void Capture(GameWorld world, RenderContext view, Matrix4 orientation, bool paused)
    {
        BindCues(world.MachineSoundSnapshot);
        View = view;
        Map = world.Map;
        Timber = world.Logistics.Inventory;
        Profile = world.Presentation;
        Tuning = world.Tuning;
        Orientation = orientation;
        var inverse = orientation.Inverted();
        var centre = new Vector3((float)((view.ViewMinX + view.ViewMaxX) * .5),
            (float)((view.ViewMinY + view.ViewMaxY) * .5), 0);
        var origin = Vector3.TransformPosition(centre, inverse);
        var direction = Vector3.TransformVector(Vector3.UnitZ, inverse);
        var at = origin - direction * (origin.Z / direction.Z);
        if (Map.TryGetDrivingSurfaceZ(at.X, at.Y, out float z))
            at = origin + direction * ((z - origin.Z) / direction.Z);
        Listener = at;
        WorldEventWatcher.Collect(world, at, emitters);
        Environment = world.PresentationEnvironment;
        Ambience = new(Environment.WindSpeed, Environment.LiquidRainRate, Environment.Preset == WeatherPreset.Storm,
            Environment.YearFraction, world.PresentationDeer,
            paused, Canopy(world, at));
    }

    // The simulation publishes action changes and contact counters together at the end of a tick.
    // Only the source position is replaced by the interpolated, terrain-aligned model origin.
    private IReadOnlyList<ActorSoundSample> published;
    private readonly Dictionary<long, int> emitterIndices = new();
    private void BindCues(IReadOnlyList<ActorSoundSample> current)
    {
        emitters.Clear();
        bool changed = !ReferenceEquals(published, current);
        if (changed) emitterIndices.Clear();
        for (int i = 0; i < current.Count; i++) {
            var cue = current[i];
            emitters.Add(cue);
            if (changed) emitterIndices.Add(cue.Id, i);
        }
        published = current;
    }

    internal void Place(long actorId, Vector3 position)
    {
        if (emitterIndices.TryGetValue(actorId, out int i)) emitters[i] = emitters[i] with { Position = position };
    }

    private static float Canopy(GameWorld world, Vector3 at)
    {
        if (!world.Map.TryGetTileCoordinates(at.X, at.Y, out int col, out int row, out _, out _)) return 0;
        var grid = world.Map.Settings;
        double cover = 0;
        for (int u = Math.Max(0, col - 1); u <= Math.Min(grid.TileColumns - 1, col + 1); u++)
            for (int v = Math.Max(0, row - 1); v <= Math.Min(grid.TileRows - 1, row + 1); v++)
                cover += world.Environment.HydrologyInputs(u * grid.TileRows + v).Cover;
        return (float)(cover / 9);
    }
}
