using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OpenTK.Mathematics;

namespace ForesTycoon;

// Observe the existing herd at each completed fixed step. Births and despawns are not crossings.
internal sealed class FreeWildlifeProbe(string output, bool saveInside = false) : IViewProbe
{
    private sealed record Crossing(ulong Tick, int Animal, int From, int To, bool Entering, bool Open);
    private sealed record Query(ulong Tick, int Animal, int From, int To);
    private readonly List<Query> route = new();
    private readonly List<ulong> damageTicks = new();
    private int captureFrames;
    private readonly List<Crossing> crossings = new();
    private readonly Dictionary<int, int> positions = new();
    private readonly Dictionary<ulong, float> previousLoss = new();
    private readonly Dictionary<(bool After, int Tile), Dictionary<ulong, double>> damage = new();
    private readonly Dictionary<(int Animal, int From, int To), Query> denied = new();
    private readonly HashSet<int> visitors = new();
    private ForestCompartment parcel;
    private Func<int, int, uint, bool> fence;
    private ulong start, repair;
    private int[] insideAtRepair;
    private int maxPostRepairGaps;

    public float FocusScale => 60;
    public bool PausesOnLoad => true;
    public void SetCamera(IsometricCamera camera) => ProcessorPickupProbe.SetInspectionAngle(camera);

    public bool Check(GameWorld world, WorldPresentationFrame frame, int width, int height, FixedStepClock clock, Action<Vector3> focus)
    {
        if (parcel == null) {
            Directory.CreateDirectory(output);
            parcel = world.Logistics.Compartments.Single();
            start = world.SimulationTick;
            if (!world.Logistics.MaintainedFences.Contains(parcel.Number) || world.Logistics.FenceDamage(parcel.Number) > 1e-8)
                throw new InvalidDataException("Start from the maintained oak estate.");
            world.QueueCompartmentOrder(parcel.Tiles[0], CompartmentWork.SetFenceMaintenance, 0);
            world.ExecutePendingCommands();
            SurveyTrees(world, true);
            ObserveAnimals(world);
            fence = world.Wildlife.FenceBlocks;
            world.Wildlife.FenceBlocks = (to, from, seed) => {
                bool blocked = fence(to, from, seed);
                if (repair != 0 && blocked && from >= 0 && Inside(to) && !Inside(from)) {
                    var animal = world.Wildlife.Animals.Find(a => a.Seed == seed && a.TileId == from && visitors.Contains(a.Id) &&
                        world.Map.TryGetTileCoordinates(a.Position.X, a.Position.Y, out int u, out int v, out _, out _) && !Inside(world.Map.GetTile(u,v).Id));
                    if (animal != null) denied.TryAdd((animal.Id, from, to), new(world.SimulationTick + 1, animal.Id, from, to));
                }
                return blocked;
            };
        }
        if (captureFrames > 0) {
            if (--captureFrames == 0) FramebufferCapture.SavePng(Path.Combine(output, "entry.png"), width, height);
            return false;
        }
        for (int step = 0; step < 120; step++) {
            world.Update(1d / 30);
            int previousCrossings = crossings.Count;
            ObserveAnimals(world);
            SurveyTrees(world, false);
            if (previousCrossings == 0 && crossings.Count == 1 && crossings[0].Entering) {
                if (saveInside) {
                    world.Wildlife.FenceBlocks = fence;
                    using var stream = File.Create(Path.Combine(output, "inside.world.json"));
                    world.Save(stream);
                    return true;
                }
                var visitor = world.Wildlife.Animals.Single(a => a.Id == crossings[0].Animal);
                world.Graphics.InspectGrid = false;
                world.Graphics.ShowGrid = false;
                focus(visitor.Position);
                captureFrames = 8;
                break;
            }
            if (repair == 0 && (crossings.Any(c => c.Entering) && damage.Count > 0 && world.SimulationTick >= crossings.First(c => c.Entering).Tick + 900 ||
                world.SimulationTick >= start + 18000)) {
                insideAtRepair = positions.Where(p => Inside(p.Value)).Select(p => p.Key).Order().ToArray();
                world.QueueCompartmentOrder(parcel.Tiles[0], CompartmentWork.RepairFence);
                world.QueueCompartmentOrder(parcel.Tiles[0], CompartmentWork.SetFenceMaintenance, 1);
                world.ExecutePendingCommands();
                if (world.Logistics.FenceDamage(parcel.Number) != 0) throw new InvalidDataException("Fence repair failed.");
                repair = world.SimulationTick;
            }
            if (repair != 0) {
                int gaps = parcel.Tiles.Count(t => world.Logistics.OutlineAt(t) != null && world.Logistics.FenceWearClock >= world.Logistics.BreachAt(parcel.Number,t));
                maxPostRepairGaps = Math.Max(maxPostRepairGaps, gaps);
                if (world.SimulationTick - repair >= 7200) {
                    world.Wildlife.FenceBlocks = fence;
                    var losses = damage.OrderBy(p => p.Key.After).ThenBy(p => p.Key.Tile).Select(p => new {
                        p.Key.After, p.Key.Tile, Trees = p.Value.Count, Metres = p.Value.Values.Sum() });
                    var report = new { start, repair, end = world.SimulationTick, insideAtRepair, maxPostRepairGaps, crossings, route, damageTicks, rejectedDestinations = denied.Values, losses };
                    File.WriteAllText(Path.Combine(output, "observation.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                    return true;
                }
            }
        }
        clock.Reset(world.SimulationTick);
        clock.IsPaused = true;
        return false;
    }

    private bool Inside(int tile) => Array.BinarySearch(parcel.Tiles, tile) >= 0;

    private void ObserveAnimals(GameWorld world)
    {
        foreach (var animal in world.Wildlife.Animals) {
            if (!world.Map.TryGetTileCoordinates(animal.Position.X, animal.Position.Y, out int u, out int v, out _, out _)) continue;
            int tile = world.Map.GetTile(u, v).Id;
            bool known = positions.TryGetValue(animal.Id, out int old);
            if (known && old != tile && (Inside(old) || Inside(tile)))
                route.Add(new(world.SimulationTick, animal.Id, old, tile));
            if (known && Inside(old) != Inside(tile)) {
                bool entering = Inside(tile);
                int edge = entering ? tile : old;
                bool open = world.Logistics.FenceWearClock >= world.Logistics.BreachAt(parcel.Number, edge);
                crossings.Add(new(world.SimulationTick, animal.Id, old, tile, entering, open));
                if (entering) visitors.Add(animal.Id);
            }
            positions[animal.Id] = tile;
        }
        if (positions.Count > world.Wildlife.Animals.Count)
            foreach (int id in positions.Keys.Where(id => !world.Wildlife.Animals.Exists(a => a.Id == id)).ToArray()) positions.Remove(id);
    }

    private void SurveyTrees(GameWorld world, bool initial)
    {
        foreach (int tile in parcel.Tiles) {
            if (!world.Forest.IndividualTrees.TryGet(tile, out var patch)) continue;
            for (int i = 0; i < patch.Count; i++) {
                var tree = patch.Trees[i];
                float delta = tree.BrowsedHeight - previousLoss.GetValueOrDefault(tree.Id);
                previousLoss[tree.Id] = tree.BrowsedHeight;
                if (initial || delta <= 0) continue;
                if (damageTicks.Count == 0 || damageTicks[^1] != world.SimulationTick) damageTicks.Add(world.SimulationTick);
                var key = (repair != 0, tile);
                if (!damage.TryGetValue(key, out var trees)) damage.Add(key, trees = new());
                trees[tree.Id] = trees.GetValueOrDefault(tree.Id) + delta;
            }
        }
    }
}
