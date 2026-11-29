using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ForesTycoon.Ecology;

namespace ForesTycoon;

internal static class OakTrailChoice
{
    private static readonly int[] Direct = [135, 134, 133, 132, 131];
    private static readonly int[] Detour = [135, 119, 118, 117, 116, 115, 131];
    private enum Access { Both, DirectOnly, DetourOnly }
    private sealed record Trip(string Route, double Seconds, double Litres, float Volume, ForwarderRouteDecision Decision, LoadedHaulActual Actual);
    private const double Step = 1d / 60;

    internal static void Run(string input, string output)
    {
        using var world = WorldLoader.CreateStart(Path.GetFullPath(Path.Combine(input, "plot.project.json")), enableRendering: false);
        using (var save = File.OpenRead(Path.Combine(input, "before-thinning.world.json"))) world.Load(save);
        var fleet = world.Logistics;
        if (fleet.Compartments.Single().Tiles.Length != 48) throw new InvalidDataException("Expected the 8×6 oak stand.");
        foreach (var (a, b) in new[] { (130, 135), (135, 119), (119, 115), (115, 131) }) {
            world.QueueSkidTrailPath(a, b, false);
            world.ExecutePendingCommands();
        }
        if (!Direct.Concat(Detour).All(world.Map.IsSkidTrail)) throw new InvalidDataException("Incomplete fork.");
        var machine = fleet.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
        float volume = machine.Capacity;
        fleet.StackAt(151).Add(volume, volume * ForestryLogistics.TimberPrice(ForestSpecies.Oak));
        world.QueueSendVehicle(machine.Id, 151, 147, false);
        world.ExecutePendingCommands();
        for (int tick = 0; machine.State != ForestMachineState.Loading; tick++) {
            if (tick >= 18000) throw new InvalidDataException(fleet.Status);
            world.Update(Step);
        }
        if (machine.Tile != Direct[0]) throw new InvalidDataException("Unexpected source dock.");
        using var start = new MemoryStream();
        world.Save(start);
        var rows = new List<object>();
        string Compare(bool rain, double rut)
        {
            Trip auto = Drive(rain, rut, Access.Both);
            Trip direct = Drive(rain, rut, Access.DirectOnly);
            Trip detour = Drive(rain, rut, Access.DetourOnly);
            if (auto.Seconds > Math.Min(direct.Seconds, detour.Seconds) + Step)
                throw new InvalidDataException($"Slower choice at {rut}: {auto}, direct {direct}, detour {detour}.");
            rows.Add(new { rain, rut, auto, direct, detour });
            Console.WriteLine($"{rain} {rut:F2} {auto.Route} {direct.Seconds:F3}/{direct.Litres:F3} {detour.Seconds:F3}/{detour.Litres:F3}");
            return auto.Route;
        }
        var traffic = RainTraffic();
        Compare(false, 0);
        int lastShort = -1, firstLong = -1;
        for (int sample = 0; sample <= 100; sample += 10) {
            if (Compare(true, sample / 100d) == "direct") lastShort = sample;
            else if (firstLong < 0) firstLong = sample;
        }
        if (lastShort < 0 || firstLong <= lastShort) throw new InvalidDataException("Missing crossover.");
        while (firstLong - lastShort > 1) {
            int midpoint = (firstLong + lastShort) / 2;
            if (Compare(true, midpoint / 100d) == "direct") lastShort = midpoint;
            else firstLong = midpoint;
        }
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "route-choice.json"), JsonSerializer.Serialize(new { volume, Direct, Detour, lastShortPercent = lastShort, firstDetourPercent = firstLong, rows, traffic },
            new JsonSerializerOptions { WriteIndented = true }));

        List<object> RainTraffic()
        {
            start.Position = 0;
            world.Load(start);
            var logistics = world.Logistics;
            var vehicle = logistics.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
            var source = logistics.StackAt(151);
            var landing = logistics.StackAt(147);
            const int loads = 8;
            source.Add((loads - 1) * volume, (loads - 1) * volume * ForestryLogistics.TimberPrice(ForestSpecies.Oak));
            // Keep both alignments open while the seasonal clock advances between loads.
            var project = world.RuleProjectDocument;
            var remove = project.Rules.Single(r => r.Id == "trail.age").Effects.Single(e => e.Target == "remove");
            foreach (var term in remove.Influence.Terms) term.Enabled = false;
            world.QueueRuleProject(project);
            world.ExecutePendingCommands();
            var trips = new List<object>();
            string route = null;
            double seconds = 0, litres = 0, depth = 0;
            bool usedShort = false, switched = false;
            using var beforeLoading = new MemoryStream();
            bool loading = false;
            int departureTick = 0;
            Trip alternate = null;
            ForwarderRouteDecision previousDecision = null;
            for (int tick = 0; landing.Volume < loads * volume - .001; tick++) {
                if (tick > 180000) throw new InvalidDataException($"Rain trial stalled: {logistics.Status}.");
                if (tick % 18000 == 0) {
                    world.QueueWeather(WeatherPreset.Rain, 20, 600);
                    world.ExecutePendingCommands();
                }
                if (vehicle.State == ForestMachineState.Loading && !loading) {
                    beforeLoading.Position = 0;
                    beforeLoading.SetLength(0);
                    world.Save(beforeLoading);
                    previousDecision = vehicle.LastLoadedRoute;
                    departureTick = tick;
                }
                loading = vehicle.State == ForestMachineState.Loading;
                bool hauling = vehicle.State == ForestMachineState.Driving && vehicle.Cargo > 0;
                if (hauling && route == null) {
                    route = RouteName(vehicle.Path);
                    depth = Direct.Skip(1).Take(3).Average(t => world.Map.GetSkidTrailWear(t));
                    if (route == "direct") usedShort = true;
                    else if (usedShort) {
                        switched = true;
                        alternate = ReplayDirect(beforeLoading, departureTick, previousDecision);
                    }
                }
                double fuel = vehicle.FuelUsed;
                world.Update(1d / 30);
                if (hauling) {
                    seconds += 1d / 30;
                    litres += vehicle.FuelUsed - fuel;
                    if (vehicle.State == ForestMachineState.Unloading) {
                        trips.Add(new { load = trips.Count + 1, route, depth, seconds, litres, actual = Finished(vehicle), alternate });
                        if (alternate != null) {
                            if (seconds > alternate.Seconds + 1d / 30)
                                throw new InvalidDataException($"Live detour was slower than its direct replay: {seconds} vs {alternate.Seconds}.");
                            Console.WriteLine($"Direct replay: {alternate.Seconds:F3}s {alternate.Litres:F3}l");
                            alternate = null;
                        }
                        Console.WriteLine($"Load {trips.Count}: {route} {depth:F3} {seconds:F3}s {litres:F3}l");
                        route = null; seconds = litres = 0;
                    }
                }
            }
            if (!switched || trips.Count != loads) throw new InvalidDataException("No observed switch between full loads.");
            return trips;
        }

        Trip ReplayDirect(MemoryStream snapshot, int startTick, ForwarderRouteDecision previousDecision)
        {
            using var replay = WorldLoader.CreateStart(Path.GetFullPath(Path.Combine(input, "plot.project.json")), enableRendering: false);
            snapshot.Position = 0;
            replay.Load(snapshot);
            replay.Map.RemoveSkidTrail(117);
            var vehicle = replay.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
            if (previousDecision == null || previousDecision != vehicle.LastLoadedRoute)
                throw new InvalidDataException("Loaded route decision was lost across save and reload.");
            double seconds = 0, litres = 0;
            for (int tick = startTick; tick < startTick + 18000; tick++) {
                // A renewal on startTick is already recorded in the loading snapshot.
                if (tick != startTick && tick % 18000 == 0) {
                    replay.QueueWeather(WeatherPreset.Rain, 20, 600);
                    replay.ExecutePendingCommands();
                }
                bool driving = vehicle.State == ForestMachineState.Driving && vehicle.Cargo > 0;
                double fuel = vehicle.FuelUsed;
                if (driving && !vehicle.Path.SequenceEqual(Direct)) throw new InvalidDataException("Unexpected replay path.");
                replay.Update(1d / 30);
                if (driving) {
                    seconds += 1d / 30;
                    litres += vehicle.FuelUsed - fuel;
                    if (vehicle.State == ForestMachineState.Unloading) return new("direct", seconds, litres, vehicle.Cargo, vehicle.LastLoadedRoute, Finished(vehicle));
                }
            }
            throw new InvalidDataException("Direct replay stalled.");
        }

        Trip Drive(bool rain, double rut, Access access)
        {
            start.Position = 0;
            world.Load(start);
            var logistics = world.Logistics;
            var vehicle = logistics.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
            world.QueueWeather(rain ? WeatherPreset.Rain : WeatherPreset.Sunny, rain ? 20 : 0, 600);
            world.ExecutePendingCommands();
            int[] tiles = Direct.Concat(Detour).Distinct().ToArray();
            void SetTrialSurface() {
                foreach (int tile in tiles) {
                    bool low = Direct.Contains(tile) && tile != Direct[0] && tile != Direct[^1];
                    world.Map.SetSkidTrailState(tile, low ? (float)rut : 0, 0);
                    world.Environment.SetWater(tile, EnvironmentSystem.WaterStore.Soil, rain && low ? 1000 : 0);
                    world.Environment.SetWater(tile, EnvironmentSystem.WaterStore.Surface, rain && low ? 80 : 0);
                    world.Environment.SetWater(tile, EnvironmentSystem.WaterStore.Snow, 0);
                }
            }
            if (access != Access.Both) world.Map.RemoveSkidTrail(access == Access.DirectOnly ? 117 : 133);
            string route = null;
            double seconds = 0, litres = 0;
            var landing = logistics.StackAt(147);
            // Keep the paired surfaces fixed while using the normal simulation clock and fuel accounting.
            for (int tick = 0; landing.Volume < volume - .001; tick++) {
                if (tick >= 36000) throw new InvalidDataException($"Delivery stalled: {logistics.Status}");
                bool driving = vehicle.State == ForestMachineState.Driving && vehicle.Cargo > 0;
                double fuel = vehicle.FuelUsed;
                if (driving) {
                    route ??= RouteName(vehicle.Path);
                }
                SetTrialSurface();
                world.Update(Step);
                if (driving) { seconds += Step; litres += vehicle.FuelUsed - fuel; }
            }
            if (route == null || access == Access.DirectOnly && route != "direct" || access == Access.DetourOnly && route != "detour")
                throw new InvalidDataException("Unexpected loaded route.");
            var decision = vehicle.LastLoadedRoute;
            bool compared = access == Access.Both && route == "detour";
            if (decision == null || decision.From != Direct[0] || decision.To != Direct[^1] ||
                decision.Via != (route == "direct" ? Direct[1] : Detour[1]) || decision.Selected.Seconds is not > 0 ||
                decision.Selected.Segments != (route == "direct" ? Direct.Length : Detour.Length) - 1 ||
                (decision.Shorter != null) != compared || compared && (decision.Shorter.Segments != Direct.Length - 1 ||
                decision.Shorter.Score < decision.Selected.Score))
                throw new InvalidDataException("Displayed route decision disagrees with the loaded haul.");
            var actual = Finished(vehicle);
            if (Math.Abs(actual.Seconds - seconds) > Step + 1e-8)
                throw new InvalidDataException("Displayed duration differs from the independent tick count.");
            if (rain && rut == .7 && access == Access.Both) {
                Directory.CreateDirectory(output);
                using var save = File.Create(Path.Combine(output, "completed-detour.world.json"));
                world.Save(save);
            }
            return new(route, seconds, litres, landing.Volume, decision, actual);
        }
    }
    private static LoadedHaulActual Finished(ForestMachine machine) =>
        machine.LastHaulActual is { Arrived: true } actual && actual.Seconds > 0 && actual.Litres > 0
            ? actual : throw new InvalidDataException("Missing completed loaded haul measurement.");

    private static string RouteName(int[] path) => path.SequenceEqual(Direct) ? "direct"
        : path.SequenceEqual(Detour) ? "detour" : throw new InvalidDataException(string.Join(",", path));

}
