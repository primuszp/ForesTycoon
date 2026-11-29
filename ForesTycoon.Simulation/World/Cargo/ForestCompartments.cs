using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace ForesTycoon;

internal sealed record ForestCompartment(int Number, int[] Corners, int[] Tiles, ForestBoundary.Span[] Outline);
internal enum CompartmentWork { Plant, Tend, Thin, Harvest, BuildFence, RepairFence, SetFenceMaintenance, PlanRotation, PlanContinuousCover, ApplyTreatment, PlanConversion }

internal sealed partial class ForestryLogistics
{
    internal readonly List<ForestCompartment> Compartments = new();
    internal readonly Dictionary<int, StandTreatment> Treatments = new();
    internal readonly Dictionary<int, double> LastSelection = new();
    internal double NextSelection(ForestCompartment parcel) =>
        parcel != null && LastSelection.TryGetValue(parcel.Number, out double last)
            ? last + Gameplay.Evaluate("forest.selectionInterval") : 0;
    internal StandTreatment TreatmentAt(int tile) => CompartmentAt(tile) is { } parcel
        ? Treatments.GetValueOrDefault(parcel.Number, StandTreatment.Default) : StandTreatment.Default;
    private readonly Dictionary<int, double> fenceServicedAt = new();
    internal ICollection<int> FencedCompartments => fenceServicedAt.Keys;
    internal readonly SortedSet<int> MaintainedFences = new();
    internal double FenceWearClock { get; private set; }
    internal int FenceRevision { get; private set; }
    internal void AdvanceFenceWear(double years)
    {
        if (fenceServicedAt.Count != 0) FenceWearClock += years * Gameplay.Evaluate("forest.fenceWear");
    }
    internal void RestoreFence(int number)
    {
        fenceServicedAt[number] = FenceWearClock;
        FenceRevision++;
    }
    internal double FenceDamage(int number) => Math.Clamp(FenceWearClock - fenceServicedAt[number], 0, 1);
    internal double FenceRepairPrice(int number, double metres) =>
        FenceDamage(number) * metres * Gameplay.Evaluate("forest.fenceRepairCost");

    // A boundary tile always opens at the same level of deterioration, including after reload.
    internal double BreachAt(int number, int tile)
    {
        uint rank = unchecked(((uint)tile * 2654435761u ^ (uint)number) * 2246822519u);
        return fenceServicedAt[number] + (1 + rank % 100) / 100d;
    }
    internal double FenceLength(ForestCompartment parcel)
    {
        double length = 0;
        foreach (var s in parcel.Outline) {
            var tile = terrain.Tiles[s.Tile];
            TerrainMap.SurfacePoint(tile, s.U0, s.V0, out float ax, out float ay, out float az);
            TerrainMap.SurfacePoint(tile, s.U1, s.V1, out float bx, out float by, out float bz);
            double dx = bx - ax, dy = by - ay, dz = bz - az;
            length += Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
        return length / WorldScale.MetresToWorld;
    }

    internal bool FenceBlocks(int destination, int origin, uint seed)
    {
        if (FencedCompartments.Count == 0 || origin == destination) return false;
        var source = CompartmentAt(origin);
        var target = CompartmentAt(destination);
        return source != target && (BlocksAt(source, origin, seed) || BlocksAt(target, destination, seed));
    }

    private bool BlocksAt(ForestCompartment parcel, int tile, uint seed)
    {
        if (parcel == null || !FencedCompartments.Contains(parcel.Number)) return false;
        if (OutlineAt(tile) != null && FenceWearClock >= BreachAt(parcel.Number, tile)) return false;
        uint rank = unchecked((seed ^ (uint)parcel.Number * 2654435761u) * 2246822519u);
        return rank / 4294967296d < Gameplay.Evaluate("forest.fenceProtection");
    }

    private readonly Dictionary<int, ForestCompartment> compartmentAt = new();
    private readonly Dictionary<int, List<(int Number, ForestBoundary.Span Span)>> outlines = new();
    internal List<(int Number, ForestBoundary.Span Span)> OutlineAt(int tile) => outlines.GetValueOrDefault(tile);
    internal ForestCompartment CompartmentAt(int tile) => compartmentAt.GetValueOrDefault(tile);

    internal bool DefineCompartment(int[] corners)
    {
        if (!ForestBoundary.TryFill(corners, terrain.Settings.TileColumns, terrain.Settings.TileRows, out var tiles)) {
            Status = "Legalább három különböző határpont és önmagát nem metsző, zárt terület szükséges.";
            return false;
        }
        if (tiles.Any(compartmentAt.ContainsKey)) {
            Status = "A kijelölés érint egy meglévő erdőrészletet.";
            return false;
        }
        var parcel = new ForestCompartment(Compartments.Count + 1, (int[])corners.Clone(), tiles, ForestBoundary.Outline(tiles, terrain.Settings.TileRows).ToArray());
        Compartments.Add(parcel);
        foreach (int tile in tiles) compartmentAt.Add(tile, parcel);
        foreach (var span in parcel.Outline) {
            if (!outlines.TryGetValue(span.Tile, out var lines)) outlines.Add(span.Tile, lines = new());
            lines.Add((parcel.Number, span));
        }
        foreach (var site in Sites)
            if (site.CompartmentNumber == 0 && Array.TrueForAll(site.Tiles, t => CompartmentAt(t) == parcel)) site.CompartmentNumber = parcel.Number;
        Status = $"Erdőrészlet #{parcel.Number} · {tiles.Length} csempe.";
        return true;
    }
}

internal sealed class DefineCompartmentCommand(int[] corners) : IWorldCommand
{
    private readonly int[] points = (int[])corners.Clone();
    public void Execute(IWorldCommandTarget world) => world.ExecuteDefineCompartment(points);
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.DefineCompartment, 0, 0, 0, 0, false, JsonSerializer.Serialize(points));
}

internal sealed class CompartmentOrderCommand(int tile, CompartmentWork work, int option) : IWorldCommand
{
    public void Execute(IWorldCommandTarget world) => world.ExecuteCompartmentOrder(tile, work, option);
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.CompartmentOrder, tile, (int)work, option, 0, false);
}

partial class SimulationWorld
{
    internal void QueueCompartment(int[] corners) => Enqueue(new DefineCompartmentCommand(corners));
    internal void QueueCompartmentOrder(int tile, CompartmentWork work, int option = 0) => Enqueue(new CompartmentOrderCommand(tile, work, option));
    void IWorldCommandTarget.ExecuteDefineCompartment(int[] corners) => ExecuteCommandSynchronously(new DefineCompartmentCommand(corners));
    void IWorldCommandTarget.ExecuteCompartmentOrder(int tile, CompartmentWork work, int option) => ExecuteCommandSynchronously(new CompartmentOrderCommand(tile, work, option));
}
