namespace ForesTycoon.Tests;

public class NaturalDisasterTests
{
    private const int RoadStart = 34, RoadEnd = 210, Depot = 67, FireTile = 165;

    internal static GameWorld ForestWorld(ForestSpecies species, bool roads = false, double forestYearSeconds = 0, int oakTile = -1)
    {
        var world = new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false);
        var scene = GameWorld.DefaultScenario(42, 16);
        for (int id = 0; id < 17 * 17; id++) scene.HeightPaint[id] = 4;
        world.StartScenario(scene);
        if (forestYearSeconds > 0) world.Forest.UseEnvironmentTempo(forestYearSeconds);
        world.Forest.Clear();
        if (roads) {
            world.Map.BuildRoadTilePath(RoadStart, RoadEnd, RoadPaving.Macadam);
            Assert.True(world.Logistics.PlaceDepot(Depot), world.Logistics.Status);
        }
        var tiles = Enumerable.Range(0, world.Map.Tiles.Count).Where(t => world.Forest.Habitat.CanPlantForest(t)).ToArray();
        world.Forest.PaintInitialForest(tiles.ToDictionary(t => t, t => t == oakTile ? ForestSpecies.Oak : species));
        return world;
    }

    // These expectations were tuned on a 900-second forest year: run the same forest time on any tempo.
    private static double TempoScale(SimulationWorld world) => world.Environment.ForestYearSeconds / 900;

    internal static void Run(SimulationWorld world, double seconds)
    {
        for (int tick = 0; tick < seconds * 30; tick++) world.Update(1d / 30);
    }

    private static string State(SimulationWorld world) => System.Text.Json.JsonSerializer.Serialize(world.CaptureCheckpoint());

    [Fact]
    public void SlenderShallowRootedSpruceFallsBeforeTaperedOak()
    {
        using var world = ForestWorld(ForestSpecies.Spruce);
        var size = new ForestTreeDimensions(.3f, 28, 3);
        ForestTree Tree(ForestSpecies species, ForestTreeDimensions dims) => new(1, 0, species, 0, 0, 0, 0, world.Forest.ForestYear, dims, default, 1);
        var spruce = Tree(ForestSpecies.Spruce, size);
        var oak = Tree(ForestSpecies.Oak, size with { Diameter = .5f });
        Assert.True(world.Disasters.WindthrowProbability(spruce, 30, 0) > world.Disasters.WindthrowProbability(oak, 30, 0));
        Assert.True(world.Disasters.WindthrowProbability(spruce, 35, 0) > world.Disasters.WindthrowProbability(spruce, 20, 0));
        Assert.True(world.Disasters.WindthrowProbability(spruce, 25, 1) > world.Disasters.WindthrowProbability(spruce, 25, 0));
        Assert.Equal(0, world.Disasters.WindthrowProbability(Tree(ForestSpecies.Spruce, new(.03f, 2, .5f)), 60, 1));
    }

    [Fact]
    public void StormThrowsTreesThatLieOnTheGroundAndCalmWeatherThrowsNone()
    {
        static int Storm(WeatherPreset preset, int intensity)
        {
            using var world = ForestWorld(ForestSpecies.Spruce);
            world.QueueWeather(preset, intensity, 600); world.ExecutePendingCommands();
            Run(world, 40 * TempoScale(world));
            int lying = world.Forest.IndividualTrees.Patches.Sum(p => p.Value.DeadTrees?.Count(d => d.Windthrown && !d.SnowBroken) ?? 0);
            Assert.Equal(world.Disasters.WindthrownTrees, lying);
            return lying;
        }
        int thrown = Storm(WeatherPreset.Storm, 100);
        Assert.True(thrown > 0, $"thrown {thrown}");
        // The logistic hazard never reaches zero: calm air may still drop a rare slender stem.
        int calm = Storm(WeatherPreset.Sunny, 0);
        Assert.True(calm * 20 < thrown, $"calm {calm}, storm {thrown}");
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void FireSpreadsInDryWeatherAndRainPutsItOut()
    {
        static (int Burned, int Burning) Fire(WeatherPreset preset, int intensity)
        {
            using var world = ForestWorld(ForestSpecies.Pine);
            world.QueueWeather(preset, intensity, 600); world.ExecutePendingCommands();
            Assert.True(world.Disasters.Ignite(FireTile, 1));
            Run(world, 90);
            return (world.Disasters.BurnedTiles, world.Disasters.Fires.Count);
        }
        var dry = Fire(WeatherPreset.Sunny, 0);
        var wet = Fire(WeatherPreset.Rain, 100);
        Assert.True(dry.Burned + dry.Burning > 3, $"dry: {dry}");
        Assert.Equal(0, wet.Burning);
        Assert.True(wet.Burned < dry.Burned, $"wet {wet} dry {dry}");
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void BoughtFireTruckDrivesTheRoadsAndLimitsTheFire()
    {
        static (int Burned, bool Fought, string Status) Fire(bool truck)
        {
            using var world = ForestWorld(ForestSpecies.Pine, roads: true);
            world.QueueWeather(WeatherPreset.Sunny, 0, 600); world.ExecutePendingCommands();
            Assert.True(world.Disasters.Ignite(FireTile, 1));
            if (truck) {
                world.QueuePurchase(Depot, FleetVehicleType.FireTruck); world.ExecutePendingCommands();
                Assert.Single(world.Disasters.Trucks);
                world.QueueDispatchFireTruck(world.Disasters.Trucks[0].Id); world.ExecutePendingCommands();
            }
            string status = world.Logistics.Status;
            bool fought = false;
            for (int second = 0; second < 150; second++) {
                Run(world, 1);
                fought |= world.Disasters.Trucks.Any(t => t.Phase == FireTruckPhase.Fighting);
            }
            return (world.Disasters.BurnedTiles + world.Disasters.Fires.Count, fought, status);
        }
        var crew = Fire(true);
        var none = Fire(false);
        Assert.True(crew.Fought, crew.Status);
        Assert.True(crew.Burned < none.Burned, $"with truck {crew.Burned}, without {none.Burned}");
    }

    [Fact]
    public void ACalledFireTruckRefillsAndReturnsUntilTheFireIsOut()
    {
        using var world = ForestWorld(ForestSpecies.Pine, roads: true);
        var project = world.RuleProjectDocument;
        // Tiny tank stress case uses the original accelerated refill cycle.
        project.Tuning["VehicleTimeScale"] = 16;
        project.Tuning["FireTruckWater"] = .5; project.Tuning["FireIgnitionPerYear"] = 0; project.Tuning["FireBurnHours"] = 200;
        project.Tuning["FireSpreadMetresPerMinute"] = 0;
        world.QueueRuleProject(project); world.QueueWeather(WeatherPreset.Drought, 0, 600); world.ExecutePendingCommands();
        Assert.True(world.Disasters.Ignite(FireTile, 1));
        world.QueuePurchase(Depot, FleetVehicleType.FireTruck); world.ExecutePendingCommands();
        var truck = world.Disasters.Trucks[0];
        world.QueueDispatchFireTruck(truck.Id); world.ExecutePendingCommands();
        int trips = 0; var before = FireTruckPhase.Driving;
        for (int step = 0; step < 2400 && (world.Disasters.Fires.Count > 0 || truck.Phase != FireTruckPhase.Parked); step++) {
            Run(world, .1);
            if (truck.Phase == FireTruckPhase.Fighting && before != FireTruckPhase.Fighting) trips++;
            before = truck.Phase;
        }
        Assert.True(trips > 1, $"{trips} trips, {world.Disasters.Fires.Count} burning");
        Assert.Empty(world.Disasters.Fires);
        Assert.Equal(FireTruckPhase.Parked, truck.Phase);
    }

    [Fact]
    public void HostEnemyModelCyclesEveryEightToTwelveYears()
    {
        double x = .001, y = 0; var series = new List<double>();
        for (int year = 0; year < 200; year++) {
            (x, y) = DisasterSystem.PestStep(x, y, 2, 5, .7, 0, .001);
            series.Add(x);
        }
        var peaks = Enumerable.Range(60, 139).Where(i => series[i] > series[i - 1] && series[i] > series[i + 1] && series[i] > .3).ToArray();
        Assert.True(peaks.Length >= 5);
        double period = (peaks[^1] - peaks[0]) / (double)(peaks.Length - 1);
        Assert.InRange(period, 8, 12);
        Assert.True(series.Skip(60).Min() < .05, "Between outbreaks the population collapses.");
    }

    [Fact]
    public void MothsDoNotSpreadIntoSpruceStands()
    {
        using var world = ForestWorld(ForestSpecies.Spruce, forestYearSeconds: 120, oakTile: FireTile);
        Assert.Equal(PestKind.GypsyMoth, world.Disasters.PestAt(FireTile));
        world.Disasters.SeedOutbreak(FireTile, 1.2f);
        Run(world, 125);
        Assert.True(world.Disasters.Defoliation(FireTile) > 0);
        Assert.All(new[] { FireTile - 1, FireTile + 1, FireTile - 16, FireTile + 16 }, n => Assert.Equal(0, world.Disasters.Defoliation(n)));
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void DisastersReplayIdenticallyAndSurviveSaveAndLoad()
    {
        static GameWorld Setup()
        {
            var world = ForestWorld(ForestSpecies.Spruce, roads: true);
            world.QueueWeather(WeatherPreset.Storm, 100, 20);
            world.QueuePurchase(Depot, FleetVehicleType.FireTruck);
            world.ExecutePendingCommands();
            world.Disasters.SeedOutbreak(100, 1.5f);
            Run(world, 30);
            world.QueueWeather(WeatherPreset.Sunny, 0, 600); world.ExecutePendingCommands();
            world.Disasters.Ignite(FireTile, 1);
            Run(world, 10);
            world.QueueDispatchFireTruck(world.Disasters.Trucks[0].Id); world.ExecutePendingCommands();
            Run(world, 10);
            return world;
        }
        using var a = Setup(); using var b = Setup();
        Assert.True(a.Disasters.WindthrownTrees > 0 && a.Disasters.Fires.Count + a.Disasters.BurnedTiles > 0,
            $"thrown {a.Disasters.WindthrownTrees} fires {a.Disasters.Fires.Count} burned {a.Disasters.BurnedTiles}");
        Assert.Equal(State(a), State(b));

        using var stream = new MemoryStream(); a.Save(stream); stream.Position = 0;
        using var restored = new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false);
        restored.Load(stream);
        Assert.Equal(State(a), State(restored));
        Run(a, 5); Run(restored, 5);
        Assert.Equal(State(a), State(restored));
    }

    [Fact]
    public void FireTriggerIgnitesForestTile()
    {
        using var world = ForestWorld(ForestSpecies.Spruce);
        world.QueueDisturbance(DisturbanceTrigger.Fire, FireTile);
        world.ExecutePendingCommands();
        Assert.True(world.Disasters.Fires.ContainsKey(FireTile));
    }

    [Fact]
    public void ClearEffectsExtinguishesFires()
    {
        using var world = ForestWorld(ForestSpecies.Spruce);
        world.QueueDisturbance(DisturbanceTrigger.Fire, FireTile);
        world.ExecutePendingCommands();
        Run(world, 2);
        Assert.NotEmpty(world.Disasters.Fires);
        world.QueueDisturbance(DisturbanceTrigger.ClearEffects, -1);
        world.ExecutePendingCommands();
        Assert.Empty(world.Disasters.Fires);
        Assert.Empty(world.Disasters.Scorched);
    }

    [Fact]
    public void DisturbanceCommandRoundTrips()
    {
        var record = new TriggerDisturbanceCommand(DisturbanceTrigger.Fire, 12).ToRecord(5);
        var again = WorldCommandFactory.Create(record).ToRecord(5);
        Assert.Equal(record, again);
    }

    [Fact]
    public void InvalidDisturbanceTileIsRejected() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new TriggerDisturbanceCommand(DisturbanceTrigger.Fire, -2));

    [Fact]
    public void SnowLoadBreaksSlenderSpruceBeforeOak()
    {
        using var world = ForestWorld(ForestSpecies.Spruce);
        var size = new ForestTreeDimensions(.3f, 28, 3);
        ForestTree Tree(ForestSpecies species, ForestTreeDimensions dims) => new(1, 0, species, 0, 0, 0, 0, world.Forest.ForestYear, dims, default, 1);
        var spruce = Tree(ForestSpecies.Spruce, size);
        var oak = Tree(ForestSpecies.Oak, size with { Diameter = .5f });
        Assert.True(world.Disasters.SnowbreakProbability(spruce, 80) > world.Disasters.SnowbreakProbability(oak, 80));
        Assert.True(world.Disasters.SnowbreakProbability(spruce, 120) > world.Disasters.SnowbreakProbability(spruce, 20));
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void SnowLoadTriggerBreaksSpruce()
    {
        using var world = ForestWorld(ForestSpecies.Spruce);
        world.QueueDisturbance(DisturbanceTrigger.SnowLoad, -1);
        world.ExecutePendingCommands();
        int before = world.Forest.IndividualTrees.Patches.Sum(p => p.Value.Count);
        Run(world, 600 * TempoScale(world)); // past the full thaw of the forced load
        int broken = world.Disasters.SnowBrokenTrees;
        Assert.True(broken > 0);
        Assert.True(broken < before / 2, $"{broken} of {before} broke: the test load should thin, not clear, the stand");
    }

    [Fact]
    public void ClearEffectsLiftsTheForcedSnowLoad()
    {
        using var world = ForestWorld(ForestSpecies.Spruce);
        world.QueueDisturbance(DisturbanceTrigger.SnowLoad, -1);
        world.QueueDisturbance(DisturbanceTrigger.ClearEffects, -1);
        world.ExecutePendingCommands();
        Run(world, 30);
        Assert.Equal(0, world.Disasters.SnowBrokenTrees);
    }

    [Fact]
    public void NoSnowNoBreak()
    {
        using var world = ForestWorld(ForestSpecies.Spruce);
        Run(world, 60);
        Assert.Equal(0, world.Disasters.SnowBrokenTrees);
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void HeavySnowfallBlowsLikeAStormButLightSnowStaysCalm()
    {
        static double Wind(int peak)
        {
            using var world = ForestWorld(ForestSpecies.Spruce);
            world.QueueWeather(WeatherPreset.Snow, peak, 120); world.ExecutePendingCommands();
            Run(world, 5);
            return world.Environment.WindSpeed;
        }
        Assert.True(Wind(60) >= 10, $"blizzard wind {Wind(60)}");
        Assert.True(Wind(10) < 4, $"light snow wind {Wind(10)}");
    }
}
