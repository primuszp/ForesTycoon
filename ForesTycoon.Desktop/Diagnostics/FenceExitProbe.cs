using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OpenTK.Mathematics;
using ForesTycoon.Engine;

namespace ForesTycoon;

internal interface IWildlifeObservation
{
    bool Check(GameWorld world, FixedStepClock clock, int width, int height, Action<Vector3> focus);
}

// Both branches load the same saved tick. Track the animal by identity and its actual position.
internal sealed class FenceExitProbe(string output, bool repair) : IWildlifeObservation
{
    private sealed record Move(ulong Tick, int From, int To, bool Inside, bool? WireOpen);
    private readonly List<Move> moves = new();
    private readonly HashSet<(int From, int To)> blocked = new();
    private ForestCompartment parcel;
    private ulong start, firstGap;
    private int animalId, tile, frames;
    private double startingWear;
    private bool disappeared;

    public bool Check(GameWorld world, FixedStepClock clock, int width, int height, Action<Vector3> focus)
    {
        if (world.ForegroundPending || world.CommandPending) return false;
        var logistics = world.Logistics;
        if (parcel == null) {
            Directory.CreateDirectory(output);
            parcel = logistics.Compartments.Single();
            var visitor = world.Wildlife.Animals.Single(a => logistics.CompartmentAt(Tile(a)) == parcel);
            animalId = visitor.Id;
            tile = Tile(visitor);
            start = world.SimulationTick;
            startingWear = logistics.FenceDamage(parcel.Number);
            if (logistics.MaintainedFences.Contains(parcel.Number)) throw new InvalidDataException("Expected unscheduled fence.");
            if (repair) {
                world.QueueCompartmentOrder(tile, CompartmentWork.RepairFence);
                world.ExecutePendingCommands();
                if (logistics.FenceDamage(parcel.Number) != 0) throw new InvalidDataException(logistics.Status);
            }
            var fence = world.Wildlife.FenceBlocks;
            world.Wildlife.FenceBlocks = (to, from, seed) => {
                bool stop = fence(to, from, seed);
                if (stop && seed == visitor.Seed && logistics.CompartmentAt(from) == parcel && logistics.CompartmentAt(to) != parcel)
                    blocked.Add((from, to));
                return stop;
            };
            world.Map.TryGetTileCenter(152, out var inside);
            world.Map.TryGetTileCenter(153, out var outside);
            focus((inside + outside) * .5f);
            world.Graphics.ShowGrid = world.Graphics.InspectGrid = false;
        }
        if (frames > 0) {
            if (--frames == 0) FramebufferCapture.SavePng(Path.Combine(output, "comparison.png"), width, height);
            return false;
        }
        for (int i = 0; i < 120; i++) {
            if (world.ForegroundPending || world.CommandPending) break;
            world.Update(FixedStepClock.DefaultStepSeconds);
            ulong tick = world.SimulationTick;
            if (firstGap == 0 && parcel.Outline.Any(s => logistics.FenceWearClock >= logistics.BreachAt(parcel.Number, s.Tile))) firstGap = tick;
            var animal = world.Wildlife.Animals.Find(a => a.Id == animalId);
            if (animal == null) disappeared = true;
            else {
                int next = Tile(animal);
                if (next != tile) {
                    bool inside = logistics.CompartmentAt(next) == parcel;
                    bool wasInside = logistics.CompartmentAt(tile) == parcel;
                    bool? open = inside == wasInside ? null : logistics.FenceWearClock >= logistics.BreachAt(parcel.Number, inside ? next : tile);
                    moves.Add(new(tick, tile, next, inside, open));
                    if (open == false) throw new InvalidDataException("Deer crossed an intact wire at full protection.");
                    tile = next;
                }
            }
            if (tick == start + 525) { frames = 8; break; }
            if (tick == start + 7200) {
                var report = new { start, end = tick, animalId, startingWear, repair, firstGap, disappeared,
                    blockedExitEdges = blocked.OrderBy(p => p.From).ThenBy(p => p.To).Select(p => new { p.From, p.To }), moves };
                File.WriteAllText(Path.Combine(output, "exit.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                return true;
            }
        }
        clock.Reset(world.SimulationTick);
        clock.IsPaused = true;
        return false;

        int Tile(WildlifeSystem.Animal a) {
            if (!world.Map.TryGetTileCoordinates(a.Position.X, a.Position.Y, out int u, out int v, out _, out _))
                throw new InvalidDataException("Deer left the terrain.");
            return world.Map.GetTile(u, v).Id;
        }
    }
}
