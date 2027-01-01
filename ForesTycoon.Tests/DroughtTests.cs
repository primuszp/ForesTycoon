namespace ForesTycoon.Tests;

public class DroughtTests
{
    [Fact]
    public void SomeSummersBringARainlessHotDroughtThatMayOutlastTheSeason()
    {
        int droughts = 0; bool outlasted = false;
        for (int seed = 1; seed <= 64; seed++) {
            var weather = new WeatherSystem(seed, 900);
            double counted = -1;
            while (weather.Time < 900 - 1e-8) {
                var interval = weather.AdvanceInterval(Math.Min(1, 900 - weather.Time));
                if (weather.Preset != WeatherPreset.Drought) continue;
                Assert.Equal(0, interval.Rain);
                Assert.True(weather.Humidity < .3);
                if (weather.EventStart != counted) { counted = weather.EventStart; droughts++; Assert.InRange(weather.EventStart, 225 - 1e-6, 450); }
                outlasted |= weather.EventEnd > 450 + 1;
            }
        }
        Assert.InRange(droughts, 6, 32);
        Assert.True(outlasted);
    }

    // Seedlings and grown trees side by side; no fire, so every death below is the drought's.
    private static (double Supply, double Fuel, double Seedlings, double Grown) HalfYear(WeatherPreset preset)
    {
        using var world = NaturalDisasterTests.ForestWorld(ForestSpecies.Pine);
        var project = world.RuleProjectDocument; project.Tuning["FireIgnitionPerYear"] = 0;
        world.QueueRuleProject(project); world.ExecutePendingCommands();
        world.Forest.Clear();
        var tiles = Enumerable.Range(0, world.Map.Tiles.Count).Where(t => world.Forest.Habitat.CanPlantForest(t)).ToArray();
        world.Forest.PaintInitialForest(tiles.Where(t => t % 2 == 0).ToDictionary(t => t, _ => ForestSpecies.Pine));
        foreach (int t in tiles.Where(t => t % 2 == 1)) world.Forest.PlantInArea(t, ForestSpecies.Oak, 1);
        world.Forest.FinishPlantingArea(1);
        var before = Count(world);
        NaturalDisasterTests.Run(world, world.Environment.ForestYearSeconds / 4);
        world.QueueWeather(preset, 0, (int)(world.Environment.ForestYearSeconds / 2)); world.ExecutePendingCommands();
        NaturalDisasterTests.Run(world, world.Environment.ForestYearSeconds / 2 - 1);
        var after = Count(world);
        return (Enumerable.Range(0, world.Environment.CellCount).Average(world.Environment.PeriodSupply), world.Disasters.FuelMoisture(-1),
            1 - after.Planted / (double)before.Planted, 1 - after.Grown / (double)before.Grown);

        static (int Planted, int Grown) Count(GameWorld w)
        {
            var trees = w.Forest.IndividualTrees.Patches.SelectMany(p => p.Value.Trees.Take(p.Value.Count)).ToArray();
            return (trees.Count(t => t.TileId % 2 == 1 && t.Species == ForestSpecies.Oak && t.BirthYear > -2), trees.Count(t => t.BirthYear < -10));
        }
    }

    [Fact]
    public void DroughtDriesTheSoilRaisesTheFireRiskAndKillsSeedlingsFirst()
    {
        var drought = HalfYear(WeatherPreset.Drought);
        var sunny = HalfYear(WeatherPreset.Sunny);
        string all = $"drought {drought}, sunny {sunny}";
        Assert.True(drought.Supply < sunny.Supply * .75, all);
        double Ignition((double, double Fuel, double, double) s) =>
            GameplayProgram.Default.Evaluate("fire.ignition", GameplayProgram.Default.Evaluate("fire.dryness", s.Fuel, .35), .8);
        Assert.True(Ignition(drought) > Ignition(sunny) * 1.5, all);
        Assert.True(drought.Seedlings > .15, all);
        Assert.True(drought.Seedlings > drought.Grown * 3, all);
        Assert.True(sunny.Seedlings < .05, all);
    }

    [Fact]
    public void BurnedTimberIsCountedAsALossInVolumeAndValueAndSurvivesSaveAndLoad()
    {
        using var world = NaturalDisasterTests.ForestWorld(ForestSpecies.Pine);
        world.QueueWeather(WeatherPreset.Sunny, 0, 600); world.ExecutePendingCommands();
        Assert.True(world.Disasters.Ignite(165, 1));
        for (int second = 0; second < 90 && world.Disasters.BurnedTiles == 0; second++) NaturalDisasterTests.Run(world, 1);
        double volume = world.Forest.IndividualTrees.Patches.Sum(p => p.Value.DeadTrees?.Where(d => d.Burned).Sum(d => (double)ForestTree.Volume(d.Tree.Dimensions)) ?? 0);
        Assert.True(volume > 0);
        Assert.Equal(volume, world.Disasters.BurnedVolume, 3);
        Assert.Equal(volume * ForestryLogistics.TimberPrice(ForestSpecies.Pine), world.Disasters.BurnedValue, 1);
        var saved = world.Disasters.Capture();
        world.Disasters.Clear();
        Assert.Equal(0, world.Disasters.BurnedVolume);
        world.Disasters.Restore(saved);
        Assert.Equal(volume, world.Disasters.BurnedVolume, 3);
    }

    [Fact]
    public void AnOlderProjectIsRefusedByItsVersionNotAsDamaged()
    {
        var project = RuleProject.CreateDefault(); project.Version = 1;
        var error = Assert.Throws<InvalidDataException>(() => ForesTycoon.Editor.Core.EditorProjectLoader.Prepare(project));
        Assert.Contains("régebbi", error.Message);
        Assert.Contains("1", error.Message);
    }

    // A scene carries its own copy of the rules: a new default alone would never reach the game.
    [Theory]
    [InlineData("opening")]
    [InlineData("erdoev")]
    [InlineData("kettos-gerinc")]
    [InlineData("palyafutas")]
    [InlineData("tolgyes-fuvar")]
    [InlineData("tolgyes-telepites")]
    public void EveryShippedSceneRunsTheDroughtRules(string scene)
    {
        string path = Path.Combine(Path.GetDirectoryName(WorldLoader.OpeningScenePath()!)!, scene + ".project.json");
        var project = RuleProject.Read(path); var standard = GameWorld.DefaultRuleProject();
        Assert.True(project.Rules.Single(r => r.Id == "tree.drought").Enabled);
        string Weather(RuleProject p) => System.Text.Json.JsonSerializer.Serialize(p.Behaviors.Graphs.Where(g => g.Hook.StartsWith("weather.")).OrderBy(g => g.Id));
        Assert.Equal(Weather(standard), Weather(project));
    }

    // A scene without a binding for a number runs it as zero, or as its lowest allowed value.
    [Theory]
    [InlineData("opening")]
    [InlineData("erdoev")]
    [InlineData("kettos-gerinc")]
    [InlineData("palyafutas")]
    [InlineData("tolgyes-fuvar")]
    [InlineData("tolgyes-telepites")]
    public void EveryShippedSceneRunsTheDisastersAtTheirWrittenStrength(string scene)
    {
        string path = Path.Combine(Path.GetDirectoryName(WorldLoader.OpeningScenePath()!)!, scene + ".project.json");
        using var world = WorldLoader.CreateStart(path, enableRendering: false);
        var wrong = GameTuning.Specs.Where(s => s.Rule.StartsWith("disaster.", StringComparison.Ordinal) || s.Rule == "vehicle.fireTruck")
            .Where(s => world.Tuning[s.Key] != GameTuning.Default[s.Key]).Select(s => $"{s.Id} {world.Tuning[s.Key]}").ToArray();
        Assert.Empty(wrong);
    }

    [Fact]
    public void ARequestedDroughtLastsAsLongAsItsRuleSays()
    {
        using var world = NaturalDisasterTests.ForestWorld(ForestSpecies.Pine);
        world.QueueWeather(WeatherPreset.Drought, 0, -1); world.ExecutePendingCommands();
        NaturalDisasterTests.Run(world, 10);
        Assert.Equal(WeatherPreset.Drought, world.Environment.Preset);
        Assert.Throws<ArgumentOutOfRangeException>(() => world.QueueWeather(WeatherPreset.Drought, 0, 5));
    }

    // The calendar speeds the weather up: a fire left on the machines' clock would neither spread nor meet the rain.
    [Theory]
    [InlineData(1)]
    [InlineData(48)]
    public void AFireSpreadsAndRainPutsItOutAtEveryCalendarSpeed(int speed)
    {
        using var world = NaturalDisasterTests.ForestWorld(ForestSpecies.Pine);
        var project = world.RuleProjectDocument; project.Tuning["FireIgnitionPerYear"] = 0;
        world.QueueRuleProject(project); world.QueueCalendarSpeed(speed);
        world.QueueWeather(WeatherPreset.Drought, 0, 600); world.ExecutePendingCommands();
        Assert.True(world.Disasters.Ignite(165, 1));
        NaturalDisasterTests.Run(world, 60d / speed);
        Assert.True(world.Disasters.BurnedTiles + world.Disasters.Fires.Count > 3, $"{world.Disasters.BurnedTiles} burned, {world.Disasters.Fires.Count} burning");
        Assert.NotEmpty(world.Disasters.Fires);
        world.QueueWeather(WeatherPreset.Rain, 25, 60); world.ExecutePendingCommands();
        NaturalDisasterTests.Run(world, 55d / speed);
        Assert.Empty(world.Disasters.Fires);
    }
}
