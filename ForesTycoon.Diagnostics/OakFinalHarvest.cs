using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ForesTycoon;

internal static class OakFinalHarvest
{
    private const double Step = 1d / 30;
    internal sealed record Harvest(ulong OrderTick, int Standing, int Marked, int Felled, int DiedBeforeFelling, double FelledM3, double DeliveryDifferenceM3, double ThinningM3, double FinalM3);

    internal static void Compare(string directory, int age, string project, bool areaTrial = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(age, 45);
        OakPlayerRotation.Run(directory, project, saveBeforeThinning: true, prepareOnly: areaTrial);
        using var thinned = Open(areaTrial ? "before-thinning.world.json" : "settled.world.json");
        using var control = Open("before-thinning.world.json");
        using var initial = WorldLoader.CreateStart(WorldLoader.ResolveSceneProjectPath(project), enableRendering: false);
        var target = checked((ulong)Math.Round(age * initial.Environment.ForestYearSeconds / Step));
        Harvest thinning = areaTrial ? Finish(thinned, thinned.SimulationTick, thin: true) : null;
        Harvest a = Finish(thinned, target);
        Harvest b = Finish(control, target);
        ulong closing = Math.Max(thinned.SimulationTick, control.SimulationTick);
        Advance(thinned, closing);
        Advance(control, closing);
        object Account(GameWorld world, Harvest harvest, string name)
        {
            var mill = world.Logistics.Mills.Single();
            double sales = world.Income - initial.Income;
            double costs = world.Expenses - initial.Expenses + world.Logistics.RunningCosts - initial.Logistics.RunningCosts;
            using var stream = File.Create(Path.Combine(directory, name + ".world.json"));
            world.Save(stream);
            return new { Harvest = harvest, ClosingTick = closing, TotalM3 = mill.Received, ProcessedM3 = mill.Processed,
                RevenueEFt = sales, CostEFt = costs, NetEFt = sales - costs, BalanceChangeEFt = world.Balance - initial.Balance };
        }
        double areaHa = initial.Logistics.Compartments.Single().Tiles.Length * initial.TileArea / 10000;
        string json = JsonSerializer.Serialize(new { FinalHarvestAge = age, AreaHa = areaHa, Thinning = thinning, Thinned = Account(thinned, a, "thinned-final"),
            Unthinned = Account(control, b, "unthinned-final") }, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(directory, "comparison.json"), json);
        Console.WriteLine(json);

        GameWorld Open(string file)
        {
            var world = WorldLoader.CreateStart(WorldLoader.ResolveSceneProjectPath(project), enableRendering: false);
            try { using var stream = File.OpenRead(Path.Combine(directory, file)); world.Load(stream); return world; }
            catch { world.Dispose(); throw; }
        }
    }

    private static void Advance(GameWorld world, ulong tick)
    {
        if (world.SimulationTick > tick) throw new InvalidDataException("Comparison age precedes completion of forestry work.");
        while (world.SimulationTick < tick) world.Update(Step);
    }

    internal static Harvest Finish(GameWorld world, ulong tick, bool thin = false, bool applyPlan = false)
    {
        Advance(world, tick);
        var fleet = world.Logistics;
        var parcel = fleet.Compartments.Single();
        var mill = fleet.Mills.Single();
        var source = fleet.Stacks[0];
        var landing = fleet.Stacks[1];
        var truck = fleet.Trucks.Single();
        var processor = fleet.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        var forwarder = fleet.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
        double earlier = mill.Received;
        int standing = 0;
        foreach (int tile in parcel.Tiles)
            if (world.Forest.TryGetPresentedPatch(tile, out var patch)) standing += patch.Count;
        world.QueueCompartmentOrder(parcel.Tiles[0], applyPlan ? CompartmentWork.ApplyTreatment : thin ? CompartmentWork.Thin : CompartmentWork.Harvest, thin ? 30 : 0);
        world.ExecutePendingCommands();
        if (world.LastForestryArea.Applied == 0) throw new InvalidDataException(fleet.Status);
        var site = fleet.Sites.Last();
        if (site.CompartmentNumber != parcel.Number) throw new InvalidDataException("Unexpected harvest compartment.");
        world.QueueSkidTrailPath(130, 135, false);
        world.QueueSendVehicle(processor.Id, source.Tile, -1, false);
        world.QueueSendVehicle(forwarder.Id, source.Tile, landing.Tile, false);
        world.ExecutePendingCommands();
        if (processor.Target != source || forwarder.Source != source) throw new InvalidDataException(fleet.Status);
        var cut = new HashSet<ulong>();
        double felled = 0;
        var dead = new HashSet<ulong>();
        for (int i = 0; i < 120000; i++) {
            world.Update(Step);
            double ground = 0;
            foreach (int tile in site.Tiles) {
                if (!world.Forest.TryGetPresentedPatch(tile, out var patch)) continue;
                ground += patch.Depot;
                if (patch.DeadTrees != null) foreach (var tree in patch.DeadTrees)
                    if (site.MarkedTrees.Contains(tree.Tree.Id)) dead.Add(tree.Tree.Id);
                if (patch.Stumps == null) continue;
                foreach (var stump in patch.Stumps)
                    if (site.MarkedTrees.Contains(stump.Felled.Id) && cut.Add(stump.Felled.Id))
                        felled += ForestTree.Volume(stump.Felled.Dimensions);
            }
            if (landing.Volume > .0001 && truck.Phase == TruckPhase.Parked) {
                world.QueueSendVehicle(truck.Id, landing.Tile, mill.TileId, true);
                world.ExecutePendingCommands();
                if (truck.Source != landing) throw new InvalidDataException(fleet.Status);
            }
            if (i % 300 == 0 && Enumerable.Range(131, 5).Any(id => !world.Map.IsSkidTrail(id))) {
                world.QueueSkidTrailPath(130, 135, false);
                world.ExecutePendingCommands();
            }
            if (i % 3600 == 0) Console.WriteLine($"Work {tick}+{i}: {cut.Count} cut, {dead.Count} lost / {site.MarkedTrees.Count}, mill {mill.Received:F3}, processor {processor.State} tile {processor.Tile} load {processor.Cargo:F2} pos {processor.PathPosition:F3} reason {processor.SteeringDriver?.BlockedReason}; forwarder {forwarder.State} {forwarder.SteeringDriver?.BlockedReason}, truck {truck.Phase}.");
            // Close the accounts on physical exhaustion. Record any transfer loss separately;
            // receipts and income always come from the mill, including for partial logs.
            if (cut.Count + dead.Count == site.MarkedTrees.Count && ground <= 1e-6 && source.Volume <= 1e-6 &&
                landing.Volume <= 1e-6 && fleet.Machines.All(m => m.Cargo <= 1e-6 && m.LogTransferVolume <= 1e-6) &&
                mill.Stock < 1e-6 && truck.Phase == TruckPhase.Parked && fleet.Machines.All(m => !m.Working && m.State == ForestMachineState.Parked) &&
                fleet.Machines.All(m => m.Upkeep.Wear == 0) && truck.Upkeep.Wear == 0)
                return new(tick, standing, site.MarkedTrees.Count, cut.Count, dead.Count, felled, felled - (mill.Received - earlier), earlier, mill.Received - earlier);
        }
        throw new InvalidDataException($"Incomplete harvest: {cut.Count}/{site.MarkedTrees.Count}, felled {felled}, mill {mill.Received-earlier}, stacks {source.Volume}/{landing.Volume}, truck {truck.Phase}, machines {processor.State}/{forwarder.State}, status {fleet.Status}");
    }
}
