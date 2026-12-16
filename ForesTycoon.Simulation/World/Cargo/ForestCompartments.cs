using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace ForesTycoon;

internal sealed record ForestCompartment(int Number, int[] Corners, int[] Tiles, ForestBoundary.Span[] Outline);
internal enum CompartmentWork { Plant, Tend, Thin, Harvest, BuildFence, RepairFence, SetFenceMaintenance, PlanRotation, PlanContinuousCover, ApplyTreatment, PlanConversion, SavePlan, SaveTemplate, IssueStep, Reshape, Rename }

internal sealed partial class ForestryLogistics
{
    internal readonly List<ForestCompartment> Compartments = new();
    internal const int NameLength = 32;
    internal readonly Dictionary<int, string> CompartmentNames = new();
    internal string CompartmentName(int number) => CompartmentNames.TryGetValue(number, out var name) ? name : $"{number}. részlet";
    internal void RenameCompartment(int number, string name)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) CompartmentNames.Remove(number);
        else CompartmentNames[number] = name.Length > NameLength ? name[..NameLength] : name;
        Status = $"#{number} · {CompartmentName(number)}";
    }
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

    internal string BoundaryChangeProblem(ForestCompartment parcel, int[] tiles)
    {
        if (FencedCompartments.Contains(parcel.Number) && !tiles.SequenceEqual(parcel.Tiles))
            return "A megépült vadkerítés rögzíti ennek a részletnek a határát.";
        var proposed = tiles.ToHashSet();
        if (Sites.Any(s => s.CompartmentNumber == parcel.Number && !s.Tiles.All(proposed.Contains) ||
            s.CompartmentNumber == 0 && s.Tiles.Any(t => proposed.Contains(t) && CompartmentAt(t) != parcel) && !s.Tiles.All(proposed.Contains)))
            return "A határ nem vághat ketté kijelölt munkaterületet.";
        return null;
    }

    internal bool DefineCompartment(int[] corners, ForestCompartment replacing = null)
    {
        if (!ForestBoundary.TryFill(corners, terrain.Settings.TileColumns, terrain.Settings.TileRows, out var tiles)) {
            Status = "Legalább három különböző határpont és önmagát nem metsző, zárt terület szükséges.";
            return false;
        }
        if (tiles.Any(t => CompartmentAt(t) is {} owner && owner != replacing)) {
            Status = "A kijelölés érint egy meglévő erdőrészletet.";
            return false;
        }
        if (replacing != null && BoundaryChangeProblem(replacing, tiles) is {} problem) { Status = problem; return false; }
        var parcel = new ForestCompartment(replacing?.Number ?? Compartments.Count + 1, (int[])corners.Clone(), tiles, ForestBoundary.Outline(tiles, terrain.Settings.TileRows).ToArray());
        if (replacing == null) Compartments.Add(parcel);
        else {
            foreach (int tile in replacing.Tiles) {
                compartmentAt.Remove(tile);
                if (outlines.TryGetValue(tile, out var edges)) {
                    edges.RemoveAll(edge => edge.Number == replacing.Number);
                    if (edges.Count == 0) outlines.Remove(tile);
                }
            }
            Compartments[parcel.Number-1] = parcel;
            FenceRevision++;
        }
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

/// <summary>A compartment order. <paramref name="supervised"/>: a forester has prepared it, so it runs without waiting again.</summary>
internal sealed class CompartmentOrderCommand(int tile, CompartmentWork work, int option, string previewMarks = null, bool supervised = false) : IWorldCommand
{
    public void Execute(IWorldCommandTarget world) => world.ExecuteCompartmentOrder(tile, work, option, previewMarks);
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.CompartmentOrder, tile, (int)work, option, 0, supervised, previewMarks);
}

internal sealed record PlaceForestryOfficeCommand(int Tile) : IWorldCommand
{
    public void Execute(IWorldCommandTarget world) => throw new NotSupportedException("Queue the office through the world command queue.");
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.PlaceForestryOffice, Tile, 0, 0, 0, false);
}

internal sealed record HireForesterCommand(int Office) : IWorldCommand
{
    public void Execute(IWorldCommandTarget world) => throw new NotSupportedException("Queue the hire through the world command queue.");
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.HireForester, Office, 0, 0, 0, false);
}

/// <summary>Asks the office that reaches the compartment for a stand survey.</summary>
internal sealed record RequestSurveyCommand(int Tile) : IWorldCommand
{
    public void Execute(IWorldCommandTarget world) => throw new NotSupportedException("Queue the survey through the world command queue.");
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.RequestSurvey, Tile, 0, 0, 0, false);
}

partial class SimulationWorld
{
    internal void QueueCompartment(int[] corners) => Enqueue(new DefineCompartmentCommand(corners));
    internal void QueueBoundaryChange(ForestCompartment parcel, int[] corners) =>
        Enqueue(new CompartmentOrderCommand(parcel.Corners[0], CompartmentWork.Reshape, parcel.Number, JsonSerializer.Serialize(corners)));
    internal void QueueCompartmentRename(ForestCompartment parcel, string name) =>
        Enqueue(new CompartmentOrderCommand(parcel.Tiles[0], CompartmentWork.Rename, parcel.Number, JsonSerializer.Serialize(name ?? "")));
    internal void QueueCompartmentOrder(int tile, CompartmentWork work, int option = 0) => Enqueue(new CompartmentOrderCommand(tile, work, option));
    public void QueuePlaceForestryOffice(int tile) => Enqueue(new PlaceForestryOfficeCommand(tile));
    internal void QueueHireForester(int office) => Enqueue(new HireForesterCommand(office));
    internal void QueueSurvey(int tile) => Enqueue(new RequestSurveyCommand(tile));
    internal void QueuePreviewedThinning(CompartmentThinningPreview preview) =>
        Enqueue(new CompartmentOrderCommand(preview.Parcel.Corners[0], CompartmentWork.Thin, preview.Percent,
            JsonSerializer.Serialize(preview.Order())));
    void IWorldCommandTarget.ExecuteDefineCompartment(int[] corners) => ExecuteCommandSynchronously(new DefineCompartmentCommand(corners));
    void IWorldCommandTarget.ExecuteCompartmentOrder(int tile, CompartmentWork work, int option, string previewMarks) => ExecuteCommandSynchronously(new CompartmentOrderCommand(tile, work, option, previewMarks));
}
