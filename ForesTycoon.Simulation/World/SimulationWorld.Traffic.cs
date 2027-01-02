using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

internal enum TrafficVehicleKind { Truck, Processor, Forwarder }
internal sealed record TrafficPassage(int TileId, TrafficVehicleKind Kind, int VehicleId, double Mass, double Fill)
{
    internal void Validate()
    {
        if (TileId < 0 || !Enum.IsDefined(Kind) || VehicleId < 0 || !double.IsFinite(Mass) || Mass < 0 || Mass > 1000000
            || !double.IsFinite(Fill) || Fill < 0 || Fill > 1) throw new ArgumentException("Invalid traffic passage.");
    }
}

/// <param name="Estate">Who ordered the upkeep and pays for it.</param>
internal sealed record RoadMaintenanceState(double Traffic, double Year,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int Estate = 0);

partial class SimulationWorld
{
    private ref Dictionary<int, RoadMaintenanceState> roadMaintenance => ref state.RoadMaintenance;
    internal int MaintainedRoadCount => roadMaintenance.Values.Count(r => r.Estate == Logistics.Acting.Number);
    internal bool IsMaintainedRoad(int tile) => roadMaintenance.ContainsKey(tile);
    internal event Action<int, double> RoadMaintained;
    internal event Action<int, double, double> TrailTraversed;
    public void QueueRoadMaintenance(int start, int end, bool enabled) => Enqueue(new RoadMaintenanceCommand(start, end, enabled));

    private void MaintainRoadAfterPassage(TrafficPassage passage)
    {
        int tile = passage.TileId;
        if (!roadMaintenance.TryGetValue(tile, out var state) || !map.IsRoadTile(tile)) return;
        double year = forest.ForestYear;
        var policy = behaviorPolicy.Gameplay;
        double traffic = policy.Evaluate("road.recentTraffic", state.Traffic, Math.Max(0, year - state.Year), passage.Fill);
        roadMaintenance[tile] = state with { Traffic = traffic, Year = year };
        float condition = map.GetRoadCondition(tile);
        float damage = 1 - condition;
        if (!TerrainMap.NeedsRepair(condition, Tuning[Tune.MinimumServiceCondition]) || policy.Evaluate("road.maintain", damage, traffic, Environment.LiquidRainAt(tile)) < .5) return;
        double cost = RoadTileRepairCost(tile, damage);
        int outside = Logistics.Acting.Number;
        Logistics.Act(state.Estate);
        bool paid = Fundable(cost);
        if (paid) Expenses += cost;
        Logistics.Act(outside);
        if (!paid) return;
        map.SetRoadCondition(tile, 1);
        RoadMaintained?.Invoke(tile, cost);
    }

    private ref Queue<TrafficPassage> trafficPassages => ref state.Passages;
    private ref TrafficPassage activePassage => ref state.ActivePassage;
    internal void QueuePassage(TrafficPassage passage) => Enqueue(new TrafficPassageCommand(passage));
    internal int PendingTrafficPassages => trafficPassages.Count;
    internal string LastRuleSample { get; private set; } = "Még nem történt áthaladás.";
    internal IReadOnlyList<RuleEngine.InfluencePreview> PreviewPassage(string ruleId, TrafficPassage passage)
    {
        if (BoundaryPending) throw new InvalidOperationException("Wait for the current world operation before previewing a passage.");
        ValidatePassage(passage);
        activePassage = passage;
        try { return ruleEngine.PreviewInfluences(this, ruleId, passage.TileId, 0); }
        finally { activePassage = null; }
    }
    private void ValidatePassage(TrafficPassage passage)
    {
        ArgumentNullException.ThrowIfNull(passage);
        passage.Validate();
        if (!map.IsValidTileId(passage.TileId)) throw new ArgumentException("Invalid passage tile.", nameof(passage));
    }

    internal void RecordPassage(TrafficPassage passage)
    {
        ValidatePassage(passage);
        if (map.IsNetworkTile(passage.TileId)) trafficPassages.Enqueue(passage);
    }

    private double SurfaceCondition(int id) => map.IsRoadTile(id) ? map.GetRoadCondition(id) : map.GetSkidTrailWear(id);

    /// <summary>Events stay in occurrence order. No snapshot or project replacement may overtake this work.</summary>
    internal IEnumerable<int> TrafficWork()
    {
        while (trafficPassages.TryPeek(out var passage)) {
            activePassage = passage;
            double before = SurfaceCondition(passage.TileId);
            ruleEngine.Begin(this, 0, forest.ForestYear, "passage", passage.TileId);
            foreach (int unit in ruleEngine.ContinueWork(this)) yield return unit;
            double after = SurfaceCondition(passage.TileId);
            LastRuleSample = $"Áthaladás: {passage.Kind} #{passage.VehicleId}, csempe {passage.TileId}; állapot {before:F4} → {after:F4}.";
            if (passage.Kind == TrafficVehicleKind.Forwarder && passage.Fill > 0 && Logistics.Machines.Exists(m => m.Id == passage.VehicleId && m.Skidder))
                map.DragOverSkidTrail(passage.TileId, (float)passage.Fill);
            if (map.IsSkidTrail(passage.TileId)) TrailTraversed?.Invoke(passage.TileId, before, after);
            MaintainRoadAfterPassage(passage);
            trafficPassages.Dequeue(); activePassage = null;
            yield return 1;
        }
    }
}
