using ForesTycoon.Ecology;
using Xunit.Abstractions;

namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class TerrainWeatherGameplayTests(ITestOutputHelper output)
{
    private sealed record Trip(double Drive, double Cycle, double Fuel, double Grade, double Ground, double Wear);

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void MachinePullsAwayGraduallyAndBrakesBeforeStopping(bool processor, bool skidder)
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        using var world = new SimulationWorld(map);
        var fleet = world.Logistics;
        map.BuildRoadTilePath(34, 210, RoadPaving.Dirt);
        var machine = new ForestMachine { Id = 1, TuningSource = fleet, Skidder = skidder,
            Kind = processor ? ForestMachineKind.Harvester : ForestMachineKind.Forwarder,
            Path = Enumerable.Range(2, 8).Select(u => u * 16 + 2).ToArray(),
            State = ForestMachineState.Driving, Goal = ForestMachineState.Parked };
        fleet.Machines.Add(machine);
        var speeds = new List<double>();
        for (int i = 0; i < 1800 && !machine.Arrived; i++) {
            double at = machine.PathPosition;
            fleet.Update(1d / 30);
            speeds.Add((machine.PathPosition - at) * fleet.TileMetres * 30);
        }
        Assert.True(machine.Arrived);
        Assert.InRange(speeds[0], .001, .1);
        Assert.True(speeds.Max() > 2);
        Assert.InRange(speeds[^2], 0, .35);
    }

    [Fact]
    public void RoadTruckUsesWheelLoadsAndLosesTractionOnlyOnUnsealedRoads()
    {
        (double Spin, double Distance) Run(bool wet, RoadPaving paving) {
            var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
            using var world = new SimulationWorld(map);
            map.BuildRoadTilePath(34, 210, paving);
            var fleet = world.Logistics.Vehicles;
            if (wet) for (int i = 0; i < map.Tiles.Count; i++) {
                world.Environment.SetWater(i, EnvironmentSystem.WaterStore.Soil, 1000);
                world.Environment.SetWater(i, EnvironmentSystem.WaterStore.Surface, 80);
            }
            var truck = fleet.SpawnTransit(Enumerable.Range(2, 12).Select(u => u * 16 + 2).ToArray());
            for (int i = 0; i < 180; i++) fleet.Update(1d / (30 * fleet.TimeScale));
            var rig = truck.Kinematics;
            Assert.Equal(2 * rig.Profile.Axles.Length, rig.Suspension.Length);
            return (rig.DriveSlip, truck.Distance);
        }
        var dry = Run(false, RoadPaving.Dirt);
        var mud = Run(true, RoadPaving.Dirt);
        Assert.True(mud.Spin > dry.Spin);
        Assert.True(mud.Distance < dry.Distance);
        Assert.Equal(0, Run(true, RoadPaving.Asphalt).Spin);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WetSoilSpinsTheTyresButPavementAndDryGroundDoNot(bool loaded)
    {
        (double Spin, double Metres) Run(bool wet, bool paved) {
            var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
            using var world = new SimulationWorld(map);
            var fleet = world.Logistics;
            map.BuildRoadTilePath(34, 210, paved ? RoadPaving.Asphalt : RoadPaving.Dirt);
            fleet.GroundTrafficability = _ => wet ? .25f : 1;
            var machine = new ForestMachine { Id = 1, Kind = ForestMachineKind.Forwarder, TuningSource = fleet,
                Path = Enumerable.Range(2, 12).Select(u => u * 16 + 2).ToArray(),
                State = ForestMachineState.Driving, Goal = ForestMachineState.Parked };
            if (loaded) machine.Cargo = machine.Capacity;
            fleet.Machines.Add(machine);
            for (int i = 0; i < 120; i++) fleet.Update(1d / 30);
            var rig = machine.Kinematics;
            double roll = 0, distance = 0;
            double prior = rig.DriveSlip;
            for (int i = 0; i < 90; i++) {
                var old = rig.Wheels();
                fleet.Update(1d / 30);
                var wheels = rig.Wheels();
                Assert.InRange(Math.Abs(prior - rig.DriveSlip), 0, .025);
                prior = rig.DriveSlip;
                for (int j = 0; j < wheels.Length; j++) {
                    roll += Math.Abs(VehicleKinematics.Wrap(wheels[j].Roll - old[j].Roll)) * rig.Profile.Axles[j / 2].Radius;
                    distance += (wheels[j].Position - old[j].Position).Length;
                }
            }
            return (roll / distance, distance);
        }
        var dry = Run(false, false);
        var mud = Run(true, false);
        Assert.InRange(dry.Spin, .999, 1.001);
        Assert.InRange(mud.Spin, 1.025, 2);
        Assert.True(mud.Metres < dry.Metres);
        Assert.InRange(Run(true, true).Spin, .999, 1.001);
    }

    [Fact]
    public void LoadedTripCountersResumeAcrossSaveAndFreezeAtArrival()
    {
        static SimulationWorld FlatWorld() => new(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        using var world = FlatWorld();
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(34, 210, RoadPaving.Dirt);
        world.QueuePlaceDepot(51);
        world.QueueStackSite(99, false);
        world.QueueStackSite(195, false);
        world.ExecutePendingCommands();
        var machine = world.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
        world.Logistics.StackAt(99).Add(3, 165);
        world.QueueSendVehicle(machine.Id, 99, 195, false);
        world.ExecutePendingCommands();
        for (int tick = 0; tick < 6000 && machine.LastHaulActual is not { Litres: > 0 }; tick++) world.Update(1d / 30);
        Assert.True(machine.LastHaulActual is { Arrived: false, Seconds: > 0, Litres: > 0 });
        using var stream = new MemoryStream(); world.Save(stream); stream.Position = 0;
        using var restored = FlatWorld(); restored.Load(stream);
        var copy = restored.Logistics.Machines.Single(m => m.Id == machine.Id);
        Assert.Equal(machine.LastHaulActual, copy.LastHaulActual);
        Assert.NotEmpty(machine.Kinematics.Suspension.ToArray());
        Assert.Equal(machine.Kinematics.Suspension.ToArray(), copy.Kinematics.Suspension.ToArray());
        for (int tick = 0; tick < 2000 && machine.LastHaulActual is not { Arrived: true }; tick++) {
            world.Update(1d / 30); restored.Update(1d / 30);
        }
        var finished = machine.LastHaulActual;
        Assert.True(finished is { Arrived: true });
        Assert.Equal(finished, copy.LastHaulActual);
        Assert.Equal(machine.Kinematics.Suspension.ToArray(), copy.Kinematics.Suspension.ToArray());
        for (int tick = 0; tick < 6000 && restored.Logistics.StackAt(195).Volume < 2.999f; tick++) restored.Update(1d / 30);
        Assert.Equal(3, restored.Logistics.StackAt(195).Volume, 4);
        Assert.Equal(finished, copy.LastHaulActual);
    }

    private Trip Haul(bool hill, bool saturated, bool rain, bool asphalt = false, bool disable = false, bool snow = false)
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42),
            (x, _) => 4 + (hill ? Math.Clamp(x - 7, 0, 4) : 0)));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(34, 210, asphalt ? RoadPaving.Asphalt : RoadPaving.Dirt);
        world.QueuePlaceDepot(51);
        world.QueueStackSite(99, false);
        world.QueueStackSite(195, false);
        world.QueueWeather(rain ? WeatherPreset.Rain : WeatherPreset.Sunny, rain ? 20 : 0, 600);
        if (disable) {
            var project = world.RuleProjectDocument;
            foreach (string hook in new[] { "field.uphillDelay", "field.surfaceDelay", "field.rainDelay" })
                project.Behaviors.Graphs.Single(g => g.Hook == hook).Nodes.Single().Value = 0;
            world.QueueRuleProject(EditorProjectLoader.Prepare(project));
        }
        world.ExecutePendingCommands();
        world.Environment.Update(150); // Measure inside the event, after its onset ramp.
        if (rain) Assert.True(world.Environment.LiquidRainRate > 0);
        for (int tile = 0; tile < world.Map.Tiles.Count; tile++) {
            world.Environment.SetWater(tile, EnvironmentSystem.WaterStore.Soil, saturated ? 1000 : 0);
            world.Environment.SetWater(tile, EnvironmentSystem.WaterStore.Surface, saturated ? 80 : 0);
            world.Environment.SetWater(tile, EnvironmentSystem.WaterStore.Snow, snow ? 6 : 0);
        }
        var fleet = world.Logistics;
        var machine = fleet.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
        var landing = fleet.StackAt(195);
        fleet.StackAt(99).Add(3, 165);
        world.QueueSendVehicle(machine.Id, 99, 195, false);
        world.ExecutePendingCommands();
        Assert.True(machine.Working, fleet.Status);
        double drive = 0, loadedLitres = 0, cycle = 0, peakGrade = 0;
        int[]? loadedPath = null;
        // Freeze the prescribed weather and soil state through the trip to isolate each factor.
        const double dt = 1d / 30;
        for (int i = 0; i < 30000 && landing.Volume < 2.999f; i++) {
            bool hauling = machine.Cargo > 0 && machine.State == ForestMachineState.Driving;
            double openingFuel = machine.FuelUsed;
            if (hauling) {
                drive += dt;
                loadedPath ??= machine.Path;
            }
            fleet.Update(dt);
            if (hauling) loadedLitres += machine.FuelUsed - openingFuel;
            cycle = Math.Max(cycle, machine.LogCycleDuration);
        }
        Assert.Equal(3, landing.Volume, 4);
        Assert.Equal(165, landing.Value, 4);
        Assert.NotNull(loadedPath);
        Assert.Equal(new[] { 98, 114, 130, 146, 162, 178, 194 }, loadedPath);
        for (int i = 1; i < loadedPath.Length; i++) {
            Assert.True(world.Map.TryGetNetworkSurface(loadedPath[i-1], out var a, out _));
            Assert.True(world.Map.TryGetNetworkSurface(loadedPath[i], out var b, out _));
            peakGrade = Math.Max(peakGrade, (b.Z - a.Z) / (b.Xy - a.Xy).Length);
        }
        var decision = Assert.IsType<ForwarderRouteDecision>(machine.LastLoadedRoute);
        Assert.Equal((loadedPath[0], loadedPath[1], loadedPath[^1], loadedPath.Length - 1),
            (decision.From, decision.Via, decision.To, decision.Selected.Segments));
        Assert.Equal(3, decision.Cargo, 4);
        Assert.True(decision.Selected.Seconds > 0);
        Assert.Null(decision.Shorter);
        var actual = Assert.IsType<LoadedHaulActual>(machine.LastHaulActual);
        Assert.True(actual.Arrived);
        Assert.Equal(drive / world.Tuning[Tune.VehicleTimeScale], actual.Seconds, 8);
        Assert.Equal(loadedLitres, actual.Litres, 8);
        var trip = new Trip(drive, cycle, machine.FuelUsed, peakGrade, world.Trafficability(146), machine.Upkeep.Wear);
        output.WriteLine($"hill={hill}, wet={saturated}, rain={rain}, asphalt={asphalt}, snow={snow}, disabled={disable}: {trip}");
        return trip;
    }

    [Fact]
    public void SnowfallHasNoLiquidRainErosionTerm()
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Map.BuildRoadTilePath(34, 66, RoadPaving.Macadam);
        var intensity = RuleEngine.Scope("road").Fields.Single(f => f.Name == "rainIntensity");
        foreach (var preset in new[] { WeatherPreset.Rain, WeatherPreset.Snow }) {
            world.QueueWeather(preset, 20, 600);
            world.ExecutePendingCommands();
            world.Environment.Update(150);
            Assert.True(world.Environment.RainRate > 0);
            double expected = preset == WeatherPreset.Rain ? Math.Min(1, world.Environment.LocalClimate(50).RainMultiplier) : 0;
            Assert.Equal(expected, intensity.Read(world, 50), 5);
        }
    }

    [Fact]
    public void RainReducesProcessorOutputAtTheSameMarkedOak()
    {
        static (double Cargo, double LocalRain) Work(bool rain) {
            using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
            world.Forest.Clear();
            world.Map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
            world.Map.MarkSkidTrailPath(130, 135);
            world.Forest.PaintInitialForest(new Dictionary<int, ForestSpecies> { [136] = ForestSpecies.Oak });
            world.QueuePlaceDepot(67);
            world.QueueStackSite(151, false);
            world.QueueHarvestForestArea(136, 136);
            // Rain delays the first cut, so wear would otherwise slow the wet machine more.
            world.QueueTuning(new Dictionary<string, double> { [nameof(Tune.WearPacePenalty)] = 0 });
            world.QueueWeather(rain ? WeatherPreset.Rain : WeatherPreset.Sunny, rain ? 20 : 0, 600);
            world.ExecutePendingCommands();
            world.Environment.Update(150);
            var processor = world.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
            world.QueueSendVehicle(processor.Id, 151, -1, false);
            world.ExecutePendingCommands();
            for (int i = 0; i < 4000 && processor.Cargo == 0; i++) world.Logistics.Update(1d / 30);
            Assert.True(processor.Cargo > 0, world.Logistics.Status);
            return (processor.Cargo, world.Environment.LiquidRainAt(processor.Tile));
        }
        var dry = Work(false);
        var rain = Work(true);
        Assert.True(rain.Cargo < dry.Cargo);
        Assert.Equal(1 / (1 + .018 * rain.LocalRain), rain.Cargo / dry.Cargo, 5);
    }

    [Fact]
    public void WetDirtChangesTheSelectedRouteWhileThePavedDetourStaysOpen()
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        var map = world.Map;
        map.BuildRoadTilePath(34, 226, RoadPaving.Dirt);
        // The 16 asphalt links take longer than 12 dry links, but less than the same route soaked.
        map.BuildRoadTilePath(34, 36, RoadPaving.Asphalt);
        map.BuildRoadTilePath(36, 228, RoadPaving.Asphalt);
        map.BuildRoadTilePath(228, 226, RoadPaving.Asphalt);
        var forwarder = new ForestMachine { Id = 10, Kind = ForestMachineKind.Forwarder };
        var dry = world.Logistics.PreviewMachinePath(34, 225, forwarder);
        Assert.Contains(114, dry);
        for (int tile = 50; tile < 226; tile += 16) {
            world.Environment.SetWater(tile, EnvironmentSystem.WaterStore.Soil, 1000);
            world.Environment.SetWater(tile, EnvironmentSystem.WaterStore.Surface, 80);
        }
        var wet = world.Logistics.PreviewMachinePath(34, 225, forwarder);
        Assert.DoesNotContain(114, wet);
        Assert.Contains(116, wet);
    }

    [Fact]
    public void OnlyTheLoadedForwarderDetoursAroundDeepWetRutsAccordingToTheEditedRule()
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        var map = world.Map;
        foreach (var (from, to) in new[] { (131, 135), (135, 119), (119, 115), (115, 131) })
            map.MarkSkidTrailPath(from, to);
        foreach (int tile in map.SkidTrailTiles.ToArray()) {
            bool muddy = tile is 132 or 133 or 134;
            map.SetSkidTrailState(tile, muddy ? .95f : 0, 0);
            world.Environment.SetWater(tile, EnvironmentSystem.WaterStore.Soil, muddy ? 1000 : 0);
            world.Environment.SetWater(tile, EnvironmentSystem.WaterStore.Surface, muddy ? 80 : 0);
        }
        var machine = new ForestMachine { Id = 10, Kind = ForestMachineKind.Forwarder };
        int[] Route() => world.Logistics.PreviewMachinePath(135, 147, machine);
        Assert.Equal(new[] { 135, 134, 133, 132, 131 }, Route());
        machine.Cargo = machine.Capacity;
        Assert.Equal(new[] { 135, 119, 118, 117, 116, 115, 131 }, Route());
        var project = world.RuleProjectDocument;
        project.Behaviors.Graphs.Single(g => g.Hook == "field.loadedRutDelay").Nodes.Single().Value = 0;
        world.QueueRuleProject(EditorProjectLoader.Prepare(project));
        world.ExecutePendingCommands();
        Assert.Equal(new[] { 135, 134, 133, 132, 131 }, Route());
    }

    [Fact]
    public void RainSlowsOutdoorConstructionWhileCoveredProductionKeepsItsRate()
    {
        static (double Remaining, double Output) Measure(bool rain) {
            using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
            world.Forest.Clear();
            world.QueuePlaceIndustry(99, ForestIndustry.EstateSawmill);
            world.QueuePlantInvestment(195, ForestIndustry.Sawmill);
            world.QueueWeather(rain ? WeatherPreset.Rain : WeatherPreset.Sunny, rain ? 20 : 0, 600);
            world.ExecutePendingCommands();
            world.Environment.Update(150);
            var building = world.Logistics.MillAt(195);
            building.Restock(IndustrySupply.ConstructionMaterials, building.Works.MaterialNeeded);
            var producing = world.Logistics.MillAt(99);
            producing.Stock = producing.Received = 50;
            world.Logistics.Update(5);
            return (building.Works.WorkRemaining, producing.Output);
        }
        var dry = Measure(false);
        var rain = Measure(true);
        Assert.True(rain.Remaining > dry.Remaining);
        Assert.True(dry.Output > 0);
        Assert.Equal(dry.Output, rain.Output, 8);
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void SameLoadedHaulSeparatesGradeSoilAndRainAndHonoursEditedRules()
    {
        var dry = Haul(false, false, false);
        var hill = Haul(true, false, false);
        var wet = Haul(false, true, false);
        var rain = Haul(false, false, true);
        var paved = Haul(false, false, false, asphalt: true);
        var soakedPaved = Haul(false, true, false, asphalt: true);
        Assert.True(hill.Grade > 0 && hill.Drive > dry.Drive && hill.Fuel > dry.Fuel);
        Assert.True(wet.Ground < dry.Ground && wet.Drive > dry.Drive && wet.Wear > dry.Wear);
        Assert.True(rain.Cycle > dry.Cycle);
        Assert.Equal(dry.Cycle, wet.Cycle, 6);
        Assert.Equal(paved.Drive, soakedPaved.Drive, 5);
        var snowy = Haul(false, false, false, asphalt: true, snow: true);
        Assert.True(snowy.Drive > paved.Drive && snowy.Fuel > paved.Fuel);
        var edited = Haul(true, true, true, disable: true);
        Assert.Equal(dry.Cycle, edited.Cycle, 5);
        Assert.True(edited.Drive < hill.Drive && edited.Drive < wet.Drive);
    }
}
