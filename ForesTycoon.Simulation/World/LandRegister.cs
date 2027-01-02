using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

/// <summary>Who owns the land, in parcels of 8×8 tiles numbered as tiles are. A map without a register belongs to the player.</summary>
internal sealed class LandRegister(int columns, int rows)
{
    internal const int Side = 8, State = -1;
    private readonly int down = (rows + Side - 1) / Side;
    /// <summary>The estate each parcel belongs to, or <see cref="State"/>.</summary>
    internal readonly int[] Owners = [.. Enumerable.Repeat(State, (columns + Side - 1) / Side * ((rows + Side - 1) / Side))];

    internal int ParcelOf(int tile) => tile / rows / Side * down + tile % rows / Side;
    internal int Owner(int tile) => Owners[ParcelOf(tile)];

    internal int[] Tiles(int parcel)
    {
        int u = parcel / down * Side, v = parcel % down * Side;
        return [.. from du in Enumerable.Range(u, Math.Min(Side, columns - u)) from dv in Enumerable.Range(v, Math.Min(Side, rows - v)) select du * rows + dv];
    }

    /// <summary>Whether a side of the parcel lies on the estate's land.</summary>
    internal bool Touches(int parcel, int estate)
    {
        int u = parcel / down, v = parcel % down;
        bool Theirs(int u, int v) => u >= 0 && v >= 0 && v < down && u * down + v < Owners.Length && Owners[u * down + v] == estate;
        return Theirs(u - 1, v) || Theirs(u + 1, v) || Theirs(u, v - 1) || Theirs(u, v + 1);
    }
}

internal sealed partial class ForestryLogistics
{
    /// <summary>Null on a map that belongs entirely to the player.</summary>
    internal LandRegister Land;
    /// <summary>The acting estate's own: it may fell, plant and build here.</summary>
    internal bool OwnLand(int tile) => Land == null || Land.Owner(tile) == Acting.Number;
    /// <summary>Its own or the state's: roads, trails and landings may lie here.</summary>
    internal bool OpenLand(int tile) => Land == null || Land.Owner(tile) is var owner && (owner == LandRegister.State || owner == Acting.Number);
}

/// <summary>Buys a parcel from the state.</summary>
sealed record BuyLandCommand(int Parcel) : IWorldCommand
{
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.BuyLand, Parcel, 0, 0, 0, false);
}

partial class SimulationWorld
{
    private const double LeastLandPrice = 500;   // thousand forints: bare land has a price too

    internal void QueueBuyLand(int parcel) => Enqueue(new BuyLandCommand(parcel));

    /// <summary>What the wood standing on the parcel is worth as raw logs, thousand forints.</summary>
    internal double LandPrice(int parcel)
    {
        double value = Logistics.Land.Tiles(parcel).Sum(WoodValue);
        return Math.Max(LeastLandPrice, Math.Round(value / 10) * 10);
    }

    /// <summary>The wood standing on the tile as raw logs, thousand forints.</summary>
    internal double WoodValue(int tile)
    {
        double value = 0;
        if (forest.TryGetPresentedPatch(tile, out var patch))
            for (int i = 0; i < patch.Count; i++) value += ForestTree.Volume(patch.Trees[i].At(forest.ForestYear)) * ForestryLogistics.TimberPrice(patch.Trees[i].Species);
        return value;
    }

    /// <summary>Why the acting estate cannot buy the parcel, or null.</summary>
    internal string LandProblem(int parcel)
    {
        if (Logistics.Land is not { } land || (uint)parcel >= (uint)land.Owners.Length) return "Itt nincs megvehető föld.";
        int me = Logistics.Acting.Number;
        if (land.Owners[parcel] == me) return "Ez már a te földed.";
        if (land.Owners[parcel] != LandRegister.State) return "Ez egy másik erdészeté, nem eladó.";
        if (!land.Touches(parcel, me)) return "Nem határos a birtokoddal. Előbb a közte lévő földet vedd meg.";
        return CanAfford(LandPrice(parcel)) ? null : Economy.NoFunds;
    }

    private void ExecuteBuyLand(int parcel)
    {
        if (LandProblem(parcel) is { } problem) { Logistics.Status = problem; return; }
        double price = LandPrice(parcel);
        Expenses += price;
        Logistics.Land.Owners[parcel] = Logistics.Acting.Number;
        Logistics.InvalidateOrderPreviews();
        Logistics.Status = $"Földvásárlás · {price:N0} eFt.";
    }

    /// <summary>The one gate at the border: why the acting estate may not do this on that land, or null. Forest work is cut to the own part where it is carried out.</summary>
    private string LandRefusal(IWorldCommand command, WorldCommandRecord order)
    {
        if (Logistics?.Land is not { } land) return null;
        IEnumerable<int> Plot(int side) => map.TryGetBuildingFootprint(order.A, side, out var plot, out _) ? plot : [order.A];
        IEnumerable<int> Stroke(RoadBend bend = RoadBend.Natural) => map.IsValidTileId(order.A) && map.IsValidTileId(order.B) ? map.RoadPlanSteps(map.Tiles[order.A], map.Tiles[order.B], bend).Select(s => s.TileId) : [];
        var (built, crossed) = order.Kind switch {
            WorldCommandKind.BuildIndustrialPlant or WorldCommandKind.PlaceSawmill => (Plot(((ForestIndustry)order.B).PlotSide()), null),
            WorldCommandKind.PlaceDepot => (Plot(Depot.Side), null),
            WorldCommandKind.PlaceParking => (Plot(Depot.LotSide), null),
            WorldCommandKind.PlaceForestryOffice => (Plot(2), null),
            WorldCommandKind.PlaceGameFixture => ([order.A], null),
            WorldCommandKind.Bulldoze when map.IsValidTileId(order.A) && map.IsValidTileId(order.B) => (AreaTiles(order.A, order.B), null),
            WorldCommandKind.EditElevation => (Brush(order.A, order.C), null),
            WorldCommandKind.DigCanal => (Stroke(), null),
            WorldCommandKind.RailBuild => (((RailBuildCommand)command).Plan.Tiles, null),
            WorldCommandKind.RoadPath when !order.Flag => (null, Stroke((RoadBend)order.D)),
            WorldCommandKind.SkidTrailPath or WorldCommandKind.PassingPlace when !order.Flag => (null, Stroke()),
            WorldCommandKind.StackSite when !order.Flag => (null, [order.A]),
            WorldCommandKind.BuildLandingSiding => (null, Logistics.FindSiding(order.A) is { } siding ? siding.Tiles.Append(siding.Landing) : [order.A]),
            _ => ((IEnumerable<int>)null, (IEnumerable<int>)null) };
        foreach (int tile in built ?? crossed ?? []) {
            if (!map.IsValidTileId(tile) || (built != null ? Logistics.OwnLand(tile) : Logistics.OpenLand(tile))) continue;
            string refusal = land.Owner(tile) == LandRegister.State ? StateLand : ForeignLand;
            if (order.Kind == WorldCommandKind.SkidTrailPath) TrailRefusal = refusal;
            return refusal;
        }
        return null;
    }

    internal const string ForeignLand = "Ez a föld egy másik erdészeté.";
    internal const string StateLand = "Ez állami föld. Építeni, fakitermelni és ültetni csak a saját földeden lehet: vedd meg a Birtokok nézetben.";

    // The tiles whose corners a terrain brush moves.
    private IEnumerable<int> Brush(int node, int radius)
    {
        int rows = map.Settings.TileRows, columns = map.Settings.TileColumns, u = node / (rows + 1), v = node % (rows + 1);
        for (int du = Math.Max(0, u - radius - 1); du <= Math.Min(columns - 1, u + radius); du++)
            for (int dv = Math.Max(0, v - radius - 1); dv <= Math.Min(rows - 1, v + radius); dv++) yield return du * rows + dv;
    }
}
