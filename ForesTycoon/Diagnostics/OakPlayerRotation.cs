using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ForesTycoon;

internal static class OakPlayerRotation
{
    internal static void Run(string directory, string projectPath = OakHaulScenario.PlantingScenePath, bool saveBeforeThinning = false, bool prepareOnly = false)
    {
        Directory.CreateDirectory(directory);
        using var world = WorldLoader.CreateStart(WorldLoader.ResolveSceneProjectPath(projectPath), enableRendering: false);
        var logistics = world.Logistics;
        var parcel = logistics.Compartments.Single();
        int selected = parcel.Tiles[0];
        var mill = logistics.Mills.Single();
        var processor = logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        var forwarder = logistics.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
        var truck = logistics.Trucks.Single();
        var source = logistics.Stacks[0];
        var landing = logistics.Stacks[1];
        Require(!Trees().Any() && logistics.Sites.Count == 0 && mill.Received == 0, "The planting parcel must start empty.");
        double openingExpenses = world.Expenses, openingBalance = world.Balance;
        double openingRunning = logistics.RunningCosts, openingIncome = world.Income;
        double harvest = 0, forwarding = 0, roadHaul = 0, care = 0;
        logistics.FleetCostBooked += (kind, cost) => {
            if (kind == ForestMachineKind.Harvester) harvest += cost;
            else if (kind == ForestMachineKind.Forwarder) forwarding += cost;
            else roadHaul += cost;
        };
        Order(CompartmentWork.Plant, (int)ForestSpecies.Oak);
        var planted = Trees().Select(t => t.Id).ToHashSet();
        Require(planted.Count > 0 && Trees().All(t => t.Species == ForestSpecies.Oak), logistics.Status);
        Console.WriteLine($"Plant: parcel #{parcel.Number}, {world.LastForestryArea.Applied} tiles, {planted.Count} oak seedlings.");
        double planting = world.Expenses - openingExpenses;
        Order(CompartmentWork.BuildFence);
        double fence = world.Expenses - openingExpenses - planting;
        Order(CompartmentWork.SetFenceMaintenance, 1);
        Require(logistics.FencedCompartments.Contains(parcel.Number) && logistics.MaintainedFences.Contains(parcel.Number), logistics.Status);
        using var history = File.CreateText(Path.Combine(directory, "cohort.csv"));
        history.WriteLine(ForestFollowup.Columns);
        world.Forest.MonthlyTreeObserved += sample => {
            if (planted.Contains(sample.Id)) ForestFollowup.Write(history, sample, world.Forest.ResponseRules);
        };
        double maintenance = 0;
        bool tended = false;
        int ticksPerMonth = (int)Math.Round(world.Environment.ForestYearSeconds * 30 / 12);
        for (int month = 1; month <= 100 * 12; month++) {
            double beforeMonth = world.Expenses;
            for (int step = 0; step < ticksPerMonth; step++) world.Update(1d / 30);
            maintenance += world.Expenses - beforeMonth;
            if (!tended && month <= 24) {
                double beforeCare = world.Expenses;
                Order(CompartmentWork.Tend);
                care += world.Expenses - beforeCare;
                tended = world.LastForestryArea.Applied > 0;
                if (tended) Console.WriteLine($"Tend: month {month}, {world.LastForestryArea.Applied} tiles.");
            }
            if (month % 12 != 0 || month < 45 * 12) continue;
            if (saveBeforeThinning) {
                using var common = File.Create(Path.Combine(directory, "before-thinning.world.json"));
                world.Save(common);
                if (prepareOnly) return;
            }
            Order(CompartmentWork.Thin, 30);
            if (logistics.Sites.Count > 0) break;
        }
        Require(tended && logistics.Sites.Count == 1, $"No tending or thinning at year {world.Forest.ForestYear}: {logistics.Status}");
        var site = logistics.Sites.Single();
        Require(site.CompartmentNumber == parcel.Number && site.MarkedTrees.Count > 0 && site.MarkedTrees.All(planted.Contains), "Marks outside the planted cohort.");
        Console.WriteLine($"Thin: year {world.Forest.ForestYear:F2}, {Trees().Count()} living, {site.MarkedTrees.Count} marked, {site.InitialVolume:F5} m3.");
        Require(logistics.CheckProcessorStack(processor, source.Tile) != null, "The unused trail unexpectedly remained passable.");
        double beforeTrail = world.Expenses;
        world.QueueSkidTrailPath(130, 135, false);
        world.ExecutePendingCommands();
        double trail = world.Expenses - beforeTrail;
        Require(logistics.CheckProcessorStack(processor, source.Tile) == null, "Processor route still blocked after trail restoration.");
        world.QueueSendVehicle(processor.Id, source.Tile, -1, false);
        world.ExecutePendingCommands();
        Require(processor.Target == source, "Processor: " + logistics.Status);
        world.QueueSendVehicle(forwarder.Id, source.Tile, landing.Tile, false);
        world.ExecutePendingCommands();
        Require(forwarder.Source == source, "Forwarder: " + logistics.Status);
        using (var stream = File.Create(Path.Combine(directory, "dispatch.world.json"))) world.Save(stream);
        var observed = new HashSet<string>();
        var cuts = new HashSet<ulong>();
        double felled = 0, revenue = world.Income;
        for (int tick = 0; tick < 120000; tick++) {
            double beforeWork = world.Expenses;
            world.Update(1d / 30);
            maintenance += world.Expenses - beforeWork;
            double ground = 0;
            foreach (int tile in parcel.Tiles) {
                if (!world.Forest.TryGetPresentedPatch(tile, out var patch)) continue;
                ground += patch.Depot;
                if (patch.Stumps == null) continue;
                foreach (var stump in patch.Stumps) {
                    Require(site.MarkedTrees.Contains(stump.Felled.Id), "Felled an unmarked stem.");
                    if (cuts.Add(stump.Felled.Id)) felled += ForestTree.Volume(stump.Felled.Dimensions);
                }
            }
            var inventory = logistics.Inventory;
            double truckLoad = inventory.Trucks.Values.Sum(t => t.Volume);
            if (cuts.Count > 0 && observed.Add("cut"))
                Console.WriteLine($"First marked oak felled at tick {world.SimulationTick}.");
            Seen("processor", processor.Cargo);
            Seen("forest stack", source.Volume);
            Seen("forwarder", forwarder.Cargo);
            Seen("road landing", landing.Volume);
            Seen("truck", truckLoad);
            Seen("mill", mill.Received);
            if (landing.Volume > 0 && truck.Source == null && !observed.Contains("truck")) {
                world.QueueSendVehicle(truck.Id, landing.Tile, mill.TileId, true);
                world.ExecutePendingCommands();
                Require(truck.Source == landing, logistics.Status);
                using var haulSave = File.Create(Path.Combine(directory, "road-haul.world.json"));
                world.Save(haulSave);
            }
            double inTransit = ground + source.Volume + landing.Volume + processor.Cargo + processor.LogTransferVolume
                + forwarder.Cargo + forwarder.LogTransferVolume + truckLoad;
            Require(Math.Abs(felled - inTransit - mill.Received) < .000001 && Math.Abs(mill.Received - mill.Stock - mill.Processed) < .000001, $"Unbalanced timber at tick {tick}: {felled} vs {inTransit} + {mill.Received}.");
            if (cuts.SetEquals(site.MarkedTrees) && inTransit < .000001 && mill.Processed > 0 && mill.Stock < .000001) {
                Require(observed.SetEquals(new[] { "cut", "processor", "forest stack", "forwarder", "road landing", "truck", "mill" }) && world.Income > revenue, $"Incomplete haul: {string.Join(", ", observed)}; income {world.Income - revenue}.");
                Require(world.MissionStatus().Single().State == MissionState.Reached, "First delivery mission still active.");
                Console.WriteLine($"Settled: {cuts.Count} planted stems, tick {world.SimulationTick}, received {mill.Received:F5}, processed {mill.Processed:F5}, stock {mill.Stock:F5} m3, income {world.Income - revenue:F5} eFt.");
                double sales = world.Income - openingIncome;
                double operating = harvest + forwarding + roadHaul;
                double total = planting + care + fence + maintenance + trail + operating;
                Require(Math.Abs(operating - (logistics.RunningCosts - openingRunning)) < .000001 &&
                    Math.Abs(total - operating - (world.Expenses - openingExpenses)) < .000001, "Costs do not reconcile with the estate ledger.");
                var accounts = new {
                    AreaHa = parcel.Tiles.Length * world.TileArea / 10000, VolumeM3 = mill.Received,
                    Planting = planting, Tending = care, FenceConstruction = fence, FenceMaintenance = maintenance,
                    TrailRestoration = trail, Processor = harvest, Forwarder = forwarding, Truck = roadHaul,
                    TotalCost = total, Revenue = sales, Result = sales - total, BalanceChange = world.Balance - openingBalance,
                    ThinningCost = trail + operating, ThinningResult = sales - trail - operating,
                    ThinningBreakEvenPerM3 = (trail + operating) / mill.Received, CycleBreakEvenPerM3 = total / mill.Received
                };
                File.WriteAllText(Path.Combine(directory, "economics-eft.json"), System.Text.Json.JsonSerializer.Serialize(accounts,
                    new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                using var final = File.Create(Path.Combine(directory, "settled.world.json"));
                world.Save(final);
                return;
            }
        }
        throw new InvalidDataException($"Stalled with {cuts.Count}/{site.MarkedTrees.Count} cuts, {mill.Received} delivered: {logistics.Status}.");

        IEnumerable<ForestTree> Trees() {
            foreach (int tile in parcel.Tiles) {
                if (!world.Forest.TryGetPresentedPatch(tile, out var patch)) continue;
                for (int i = 0; i < patch.Count; i++) yield return patch.Trees[i];
            }
        }
        void Order(CompartmentWork work, int option = 0) {
            world.QueueCompartmentOrder(selected, work, option);
            world.ExecutePendingCommands();
        }
        void Seen(string stage, double volume) {
            if (volume > 0 && observed.Add(stage)) Console.WriteLine($"{stage}: tick {world.SimulationTick}, {volume:F5} m3.");
        }
        static void Require(bool valid, string reason) {
            if (!valid) throw new InvalidDataException(reason);
        }
    }
}
