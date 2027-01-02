using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Effects;
using ForesTycoon.Rules;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>Tells what happened in the world between two presented frames, as game sound events. It only reads the world;
/// a replaced or loaded world starts from its present state, so nothing old sounds again.</summary>
internal sealed class WorldEventWatcher
{
    /// <summary>Trees felled by one storm before it counts as a disaster.</summary>
    internal const int DramaticWindthrow = 20;

    private object map;
    private int season, floods, fallen, calmFallen;
    private bool burning;
    private double delivered;
    private long effects;
    private readonly HashSet<long> broken = new(), brokenNow = new();
    private readonly Dictionary<int, ulong> stems = new();
    private readonly Dictionary<RailLine, bool> trains = new();

    /// <summary>A fire burns, or the storm is taking the forest down.</summary>
    internal bool Drama { get; private set; }

    internal void Watch(GameWorld world, Action<string, Vector3?> raise)
    {
        if (world.Environment == null || world.Logistics == null || world.Disasters == null) return;
        bool fresh = !ReferenceEquals(map, world.Map); map = world.Map;
        if (fresh) { broken.Clear(); stems.Clear(); trains.Clear(); }
        void Raise(string key, Vector3? at = null) { if (!fresh) raise(key, at); }
        Vector3? Centre(int tile) => world.Map.TryGetTileCenter(tile, out var at) ? at : null;

        Operations(world, fresh, Raise);
        Forest(world, fresh, Raise, Centre);

        int quarter = (int)Math.Floor(world.PresentationEnvironment.YearFraction * 4);
        if (quarter != season) Raise(GameSounds.Season);
        season = quarter;
        if (world.DeliveredTimber > delivered + 1e-6) Raise(GameSounds.Delivery);
        delivered = world.DeliveredTimber;
        if (world.Map.FloodsStarted > floods) Raise(GameSounds.Flood);
        floods = world.Map.FloodsStarted;

        brokenNow.Clear();
        foreach (var truck in world.Logistics.OwnTrucks) if (truck.Upkeep.Broken) brokenNow.Add(-truck.Id - 1L);
        foreach (var machine in world.Logistics.OwnMachines) if (machine.Upkeep.Broken) brokenNow.Add(machine.Id);
        foreach (long id in brokenNow) if (!broken.Contains(id)) Raise(GameSounds.Breakdown);
        broken.Clear(); broken.UnionWith(brokenNow);

        foreach (var line in world.Logistics.Railways) {
            bool moving = Moving(line);
            if (moving && trains.TryGetValue(line, out bool before) && !before) Raise(GameSounds.TrainDeparts, TrainAt(world.Map, line));
            trains[line] = moving;
        }
    }

    private void Operations(GameWorld world, bool fresh, Action<string, Vector3?> raise)
    {
        var system = world.PresentedEffects;
        long added = system.Spawned - effects; effects = system.Spawned;
        if (fresh || added <= 0) return;
        var active = system.Active;
        for (int i = (int)Math.Max(0, active.Count - added); i < active.Count; i++)
            if (active[i].Kind != WorldEffectKind.RoadWorks) raise(active[i].Kind switch {
                WorldEffectKind.TerrainChanged => GameSounds.Terrain, WorldEffectKind.RoadChanged => GameSounds.Road,
                WorldEffectKind.VehicleSpawned => GameSounds.NewVehicle, WorldEffectKind.TreePlanted => GameSounds.Plant,
                WorldEffectKind.ForestHarvested => GameSounds.Harvest, WorldEffectKind.StructurePlaced => GameSounds.Build,
                _ => GameSounds.Refused }, active[i].Position);
    }

    private void Forest(GameWorld world, bool fresh, Action<string, Vector3?> raise, Func<int, Vector3?> centre)
    {
        foreach (var machine in world.Logistics.Machines) {
            if (machine.ProcessorStem is not { FallRemaining: > 0 } stem) continue;
            if (!fresh && stems.GetValueOrDefault(machine.Id) != stem.Id) raise(GameSounds.TreeFalls, centre(machine.Tile));
            stems[machine.Id] = stem.Id;
        }
        var disasters = world.Disasters;
        bool fire = disasters.Fires.Count > 0;
        if (fire != burning) raise(fire ? GameSounds.FireStarts : GameSounds.FireEnds, null);
        burning = fire;

        int down = disasters.WindthrownTrees + disasters.SnowBrokenTrees;
        if (down > fallen && disasters.RecentFalls.Any()) raise(GameSounds.StormBreaks, centre(disasters.RecentFalls.Last().Tile));
        // Counted from the last calm moment: a few trees a day are no disaster.
        if (fresh || world.PresentationEnvironment.Preset != WeatherPreset.Storm) calmFallen = down;
        fallen = down;
        Drama = fire || down - calmFallen >= DramaticWindthrow;
    }

    internal static bool Moving(RailLine line) =>
        line.Running && !line.Waiting && line.Dwell <= 0 && (line.Returning || line.Cargo > 0 || line.Position > 0);

    internal static Vector3? TrainAt(TerrainMap map, RailLine line)
    {
        int at = Math.Clamp((int)line.Position, 0, line.Tiles.Length - 1);
        if (!map.TryGetTileCenter(line.Tiles[at], out var a)) return null;
        return map.TryGetTileCenter(line.Tiles[Math.Min(at + 1, line.Tiles.Length - 1)], out var b) ? Vector3.Lerp(a, b, (float)(line.Position - at)) : a;
    }

    // Identities apart from the trucks and machines the simulation publishes.
    private const long TrainId = 2L << 32, FireTruckId = 3L << 32, MillId = 4L << 32, FireId = 5L << 32;

    /// <summary>The estate's standing sound sources: trains, fire engines, working mills and the nearest burning tile.</summary>
    internal static void Collect(GameWorld world, Vector3 listener, List<ActorSoundSample> into)
    {
        if (world.Logistics == null || world.Disasters == null) return;
        var map = world.Map;
        for (int i = 0; i < world.Logistics.Railways.Count; i++)
            if (Moving(world.Logistics.Railways[i]) && TrainAt(map, world.Logistics.Railways[i]) is { } train) into.Add(new(TrainId + i, "train.driving", train));
        foreach (var truck in world.Disasters.Trucks)
            if (truck.Phase is FireTruckPhase.Driving or FireTruckPhase.Returning && map.TryGetTileCenter(truck.Path.Length > 0 ? truck.Path[Math.Clamp(truck.PathIndex, 0, truck.Path.Length - 1)] : truck.Tile, out var at))
                into.Add(new(FireTruckId + truck.Id, "firetruck.driving", at));
        foreach (var mill in world.Logistics.Mills) if (mill.Stock > 0) into.Add(new(MillId + mill.TileId, "mill.working", mill.Position));
        // One voice for the whole fire: hundreds of burning tiles would silence every machine.
        Vector3 nearest = default; float best = float.MaxValue;
        foreach (int tile in world.Disasters.Fires.Keys)
            if (map.TryGetTileCenter(tile, out var place) && (place - listener).LengthSquared is var far && far < best) { best = far; nearest = place; }
        if (best < float.MaxValue) into.Add(new(FireId, "fire.burning", nearest));
    }
}
