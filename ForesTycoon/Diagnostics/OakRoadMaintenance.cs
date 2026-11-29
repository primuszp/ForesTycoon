using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ForesTycoon.Ecology;

namespace ForesTycoon;

internal static class OakRoadMaintenance
{
    private const double Step = 1d / 30;
    private const int Loads = 8, BatchVolume = 25;
    private static readonly int[] Road = [146, 162, 178, 194];
    private enum Policy { Never, AtStart, AtTruckDispatch, BelowHalf, Automatic }

    internal static void Run(string input, string output, string weather, bool currentRoadRules)
    {
        bool rain = IsRain(weather);
        Directory.CreateDirectory(output);
        foreach (float initial in new[] { 0f, .5f, .8f })
            foreach (Policy policy in Enum.GetValues<Policy>()) {
                var result = Measure(input, rain, initial, policy, currentRoadRules);
                var path = Path.Combine(output, $"{weather}-{initial * 100:0}-{policy}.json");
                File.WriteAllText(path, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine(path);
            }
    }

    private static bool IsRain(string weather) => weather switch {
        "rain" => true, "dry" => false, _ => throw new ArgumentException("Expected dry or rain.")
    };

    internal static void CompareDensity(string input, string output, string weather)
    {
        bool rain = IsRain(weather);
        Directory.CreateDirectory(output);
        foreach (int loads in new[] { 2, Loads })
            foreach (Policy policy in new[] { Policy.Never, Policy.BelowHalf, Policy.Automatic }) {
                var result = Measure(input, rain, 0, policy, currentRoadRules: true, loads: loads,
                    dispatchInterval: loads == 2 ? 800 : 0, horizon: 2400);
                var path = Path.Combine(output, $"{weather}-{loads}-{policy}.json");
                File.WriteAllText(path, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine(path);
            }
    }

    internal static void CompareRuts(string input, string output)
    {
        Directory.CreateDirectory(output);
        foreach (bool rain in new[] { false, true })
            foreach (bool smooth in new[] { false, true }) {
                var result = Measure(input, rain, 1, Policy.Never, true, compareRuts: true, smoothTrail: smooth);
                string path = Path.Combine(output, $"{(rain ? "rain" : "dry")}-{(smooth ? "smooth" : "ruts")}.json");
                File.WriteAllText(path, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine(path);
            }
    }

    private static object Measure(string input, bool rain, float initial, Policy policy, bool currentRoadRules,
        int loads = Loads, int dispatchInterval = 0, int horizon = 0, bool compareRuts = false, bool smoothTrail = false)
    {
        using var world = WorldLoader.CreateStart(Path.GetFullPath(Path.Combine(input, "plot.project.json")), enableRendering: false);
        using (var save = File.OpenRead(Path.Combine(input, "before-thinning.world.json"))) world.Load(save);
        if (currentRoadRules) {
            var tuning = world.Tuning.ToValues();
            foreach (var key in new[] { Tune.RoadRepairShare, Tune.MacadamWeather, Tune.MacadamRainWeather })
                tuning[key.ToString()] = GameTuning.Default[key];
            world.QueueTuning(tuning);
            world.ExecutePendingCommands();
        }
        if (compareRuts) {
            var project = world.RuleProjectDocument;
            // Keep the same five trail cells present even in the smooth control, where there
            // are no ruts to prevent overgrowth while the truck travels to the mill.
            var removal = project.Rules.Single(r => r.Id == "trail.age").Effects.Single(e => e.Target == "remove");
            foreach (var term in removal.Influence.Terms) term.Enabled = false;
            if (smoothTrail) {
                var wear = project.Rules.Single(r => r.Id == "traffic.wear").Effects.Single(e => e.Target == "trail.wear");
                foreach (var term in wear.Influence.Terms) term.Enabled = false;
            }
            world.QueueRuleProject(project);
            world.ExecutePendingCommands();
        }
        var fleet = world.Logistics;
        var truck = fleet.Trucks.Single();
        var forwarder = fleet.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
        var source = fleet.Stacks.Single(s => s.Tile == 151);
        var landing = fleet.Stacks.Single(s => s.Tile == 147);
        var mill = fleet.Mills.Single();
        if (fleet.Compartments.Single().Tiles.Length != 48 || Road.Any(t => world.Map.GetRoadPaving(t) != RoadPaving.Macadam))
            throw new InvalidDataException("Expected the 8 x 6 oak stand and macadam haul road.");
        foreach (int tile in Road) world.Map.SetRoadCondition(tile, initial);
        double Mean() => Road.Average(t => (double)world.GetRoadCondition(t));
        double roadCost = 0, trailCost = 0, lastFuel = forwarder.FuelUsed, loadedForwarder = 0, loadedTruck = 0;
        var forwarderPaths = new HashSet<string>();
        var truckPaths = new HashSet<string>();
        double conditionSum = 0, rainSum = 0, openingFleet = fleet.RunningCosts;
        int ticks = 0, repairs = 0, truckDrivingTicks = 0;
        if (policy == Policy.Automatic) {
            world.QueueRoadMaintenance(Road[0], Road[^1], true);
            world.ExecutePendingCommands();
            if (world.MaintainedRoadCount != Road.Length || !Road.All(world.IsMaintainedRoad))
                throw new InvalidDataException("Wrong managed haul route.");
            world.RoadMaintained += (_, cost) => { repairs++; roadCost += cost; };
        }
        fleet.FleetCostBooked += (kind, _) => {
            if (kind != ForestMachineKind.Forwarder) return;
            if (forwarder.State == ForestMachineState.Driving && forwarder.Cargo > 0) {
                loadedForwarder += forwarder.FuelUsed - lastFuel;
                forwarderPaths.Add(string.Join(",", forwarder.Path));
            }
            lastFuel = forwarder.FuelUsed;
        };
        int loadedTicks = 0, loadedWaitTicks = 0;
        double loadedRutGrowth = 0;
        world.TrailTraversed += (_, before, after) => {
            if (forwarder.Cargo > 0) loadedRutGrowth += after - before;
        };
        double TrailWear() => Enumerable.Range(131, 5).Average(id => (double)world.GetSkidTrailWear(id));
        var batches = new List<object>();
        for (int batch = 1; batch <= loads; batch++) {
            while (ticks < (batch - 1) * dispatchInterval * 30) Tick(ticks, idle: true);
            double before = Mean();
            bool repair = policy == Policy.AtStart && batch == 1 || policy == Policy.BelowHalf && before < .5;
            if (repair) Repair();
            double afterRepair = Mean();
            Trail();
            source.Add(BatchVolume, BatchVolume * ForestryLogistics.TimberPrice(ForestSpecies.Oak));
            world.QueueSendVehicle(forwarder.Id, source.Tile, landing.Tile, false);
            world.ExecutePendingCommands();
            if (forwarder.Source != source) throw new InvalidDataException(fleet.Status);
            loadedTicks = loadedWaitTicks = 0;
            loadedRutGrowth = 0;
            double startingRut = TrailWear();
            int start = ticks;
            while (landing.Volume < BatchVolume - .001 || forwarder.Working || forwarder.State != ForestMachineState.Parked)
                Tick(start);
            double endingRut = TrailWear();
            double wetness = Enumerable.Range(131, 5).Average(id => world.Environment.Trafficability(id).Wetness);
            double beforeTruck = Mean();
            if (policy == Policy.AtTruckDispatch && batch == 1) Repair();
            double dispatchCondition = Mean();
            world.QueueSendVehicle(truck.Id, landing.Tile, mill.TileId, true); world.ExecutePendingCommands();
            if (truck.Source != landing) throw new InvalidDataException(fleet.Status);
            while (truck.Phase != TruckPhase.Parked || truck.Upkeep.Wear > 0 || forwarder.Upkeep.Wear > 0)
                Tick(start);
            if (Math.Abs(mill.Received - batch * BatchVolume) > .002 || source.Volume + landing.Volume > .001)
                throw new InvalidDataException($"Unbalanced delivery: {mill.Received}.");
            batches.Add(new { batch, startingRut, endingRut, loadedRutGrowth, wetness, loadedForwarderSeconds = loadedTicks * Step, loadedWaitSeconds = loadedWaitTicks * Step, before, afterRepair, beforeTruck, dispatchCondition, end = Mean(), repairs, volume = mill.Received,
                seconds = ticks * Step, loadedTruckSeconds = truckDrivingTicks * Step, loadedForwarder, loadedTruck,
                roadCost, trailCost, fleetCost = fleet.RunningCosts - openingFleet,
                totalCost = roadCost + trailCost + fleet.RunningCosts - openingFleet,
                meanCondition = conditionSum / ticks, meanRain = rainSum / ticks });
        }
        if (horizon > 0 && ticks > horizon * 30) throw new InvalidDataException("Haul exceeds the common observation period.");
        while (ticks < horizon * 30) Tick(ticks, idle: true);
        if (!forwarderPaths.SetEquals(["135,134,133,132,131"]) || !truckPaths.SetEquals([string.Join(",", Road)]))
            throw new InvalidDataException("Loaded vehicles deviated from the comparison route.");
        return new { rain, initial, observedSeconds = ticks * Step, delivered = mill.Received,
            closingCost = roadCost + trailCost + fleet.RunningCosts - openingFleet, repairShare = world.Tuning[Tune.RoadRepairShare],
            dryRate = world.Tuning[Tune.MacadamWeather], rainRate = world.Tuning[Tune.MacadamRainWeather], policy = policy.ToString(), road = Road, forwarderPaths, truckPaths, batches };

        void Repair()
        {
            double expense = world.Expenses;
            world.QueueRoadRepair(Road[0], Road[^1]); world.ExecutePendingCommands();
            roadCost += world.Expenses - expense;
            if (Mean() < .999) throw new InvalidDataException("Repair did not restore the designated road.");
            repairs++;
        }

        void Trail()
        {
            if (Enumerable.Range(131, 5).All(world.Map.IsSkidTrail)) return;
            double expense = world.Expenses;
            world.QueueSkidTrailPath(130, 135, false); world.ExecutePendingCommands();
            trailCost += world.Expenses - expense;
        }
        void Tick(int start, bool idle = false)
        {
            if (ticks - start >= 30000) throw new InvalidDataException($"Delivery stalled: {fleet.Status}, {forwarder.State}, {truck.Phase}, {landing.Volume}, {mill.Received}");
            if (ticks % (600 * 30) == 0) {
                world.QueueWeather(rain ? WeatherPreset.Rain : WeatherPreset.Sunny, rain ? 20 : 0, 600);
                world.ExecutePendingCommands();
            }
            if (!idle && ticks % 300 == 0) Trail();
            var vehicle = truck.Vehicle;
            double fuel = vehicle?.FuelUsed ?? 0;
            bool loaded = vehicle?.CargoAmount > 0;
            bool hauling = forwarder.Cargo > 0 && forwarder.State == ForestMachineState.Driving;
            double previousPosition = forwarder.PathPosition;
            world.Update(Step);
            if (hauling) {
                if (forwarder.PathPosition > previousPosition) loadedTicks++;
                else loadedWaitTicks++;
            }
            if (vehicle != null && (loaded || vehicle.CargoAmount > 0) && vehicle.FuelUsed > fuel) {
                loadedTruck += vehicle.FuelUsed - fuel;
                truckDrivingTicks++;
                truckPaths.Add(string.Join(",", vehicle.Route));
            }
            conditionSum += Mean();
            rainSum += world.Environment.LiquidRainRate;
            ticks++;
        }
    }
}
