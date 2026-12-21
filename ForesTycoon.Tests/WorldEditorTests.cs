namespace ForesTycoon.Tests;

public sealed class RuleFormulaTests
{
    private static readonly BehaviorHook Traffic = WorldBehaviorPolicy.Hooks.Single(h => h.Id == "trail.trafficability");
    private static BehaviorGraph Target(BehaviorHook hook) => new() { Id = "g", Name = hook.Name, Hook = hook.Id, Kind = hook.Kind };
    private static double Run(string text, double wetness, double bearing, double native = 1)
    {
        var graph = RuleFormula.Compile(text, Target(Traffic), RuleFormula.Names(Traffic));
        var model = new CompiledBehaviorModel(new BehaviorModel { Graphs = { graph } }, WorldBehaviorPolicy.Hooks);
        return model.Evaluate("trail.trafficability", Traffic.Kind, 1, new BehaviorInputs(native, 0, 0, wetness, bearing));
    }

    [Fact]
    public void TheMovedTrafficabilityRuleComputesWhatTheGameComputed()
    {
        var response = EcologyResponseProgram.FromModel(WorldBehaviorPolicy.DefaultDocument());
        Assert.Equal(1 - 0.8 * (1 - 0.3), response.Environment(EnvironmentResponse.Trafficability, [.8, .3]), 9);
        Assert.Equal(1, response.Environment(EnvironmentResponse.Trafficability, [0, .3]), 9);
    }

    [Fact]
    public void SpreadsheetSyntaxWithLocalsCommaDecimalsAndFunctions()
    {
        string text = "# köztes érték\nlágyulás = átnedvesedés * (1 - talaj.teherbírás)\nkorlát(1 - lágyulás * 1,5; 0,1; 1)";
        Assert.Equal(Math.Clamp(1 - 0.8 * 0.7 * 1.5, 0.1, 1), Run(text, 0.8, 0.3), 9);
        Assert.Equal(0.25, Run("ha(átnedvesedés > 0,5; 0,25; beépített)", 0.9, 0.5, 0.75), 9);
        Assert.Equal(0.75, Run("ha(átnedvesedés > 0,5; 0,25; beépített)", 0.1, 0.5, 0.75), 9);
        Assert.Equal(0.3, Run("min(max(-1; 0,3); 2)", 0, 0), 9);
    }

    [Fact]
    public void ErrorsNameTheLineAndSuggestTheIntendedName()
    {
        var error = Assert.Throws<FormulaException>(() => RuleFormula.Compile("x = 1\n1 - átnedvesedes", Target(Traffic), RuleFormula.Names(Traffic)));
        Assert.Equal(2, error.Line);
        Assert.Contains("átnedvesedés", error.Message);
        Assert.Throws<FormulaException>(() => RuleFormula.Compile("max(1)", Target(Traffic), RuleFormula.Names(Traffic)));
        Assert.Throws<FormulaException>(() => RuleFormula.Compile("", Target(Traffic), RuleFormula.Names(Traffic)));
    }

    [Fact]
    public void GraphsReadBackAsFormulas()
    {
        var names = RuleFormula.Names(Traffic);
        var graph = RuleFormula.Compile("1 - átnedvesedés * (1 - talaj.teherbírás)", Target(Traffic), names);
        string text = RuleFormula.Decompile(graph, names);
        Assert.Equal("1 - átnedvesedés * (1 - talaj.teherbírás)", text);
        Assert.Equal(Run(text, 0.6, 0.4), Run("1 - átnedvesedés * (1 - talaj.teherbírás)", 0.6, 0.4), 12);
    }

    [Fact]
    public void EveryHookHasUsableDistinctNames()
    {
        foreach (var hook in WorldBehaviorPolicy.Hooks) {
            var names = RuleFormula.Names(hook);
            Assert.Equal(names.Count, names.Select(n => n.Name).Distinct().Count());
            _ = RuleFormula.Compile(RuleFormula.Default(hook), Target(hook), names);
        }
    }
}

public sealed class WorldScenarioTests
{
    private static GameWorld Create() => new(GameWorld.ScenarioSettings(GameWorld.DefaultScenario()), enableRendering: false);

    [Fact]
    public void DefaultScenarioReproducesTheBuiltInSoilsAndKeepsOldSavesValid()
    {
        var scenario = GameWorld.DefaultScenario();
        var model = GameWorld.SoilModel(scenario);
        Assert.Equal(SoilCatalog.Default.Profiles.Length, model.Catalog.Profiles.Length);
        for (int i = 0; i < model.Catalog.Profiles.Length; i++)
            Assert.Equal(EnvironmentSystem.BearingCapacity(SoilCatalog.Default[i].Properties), EnvironmentSystem.BearingCapacity(model.Catalog[i].Properties), 2);
        // The built-in catalog has no explicit bearing: its JSON and hash are unchanged for existing saves.
        Assert.DoesNotContain("bearing", SoilCatalog.Default.Json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ABundleOlderThanTheCodeIsIgnoredInsteadOfBlockingTheGame()
    {
        string folder = Path.Combine(Path.GetTempPath(), "forest-stale-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try {
            string workspace = ForesTycoon.RuleCompiler.AlgorithmBuild.FindWorkspace()!;
            var bundle = new ForesTycoon.RuleCompiler.AlgorithmBundle();
            bundle.Files.Add(ForesTycoon.RuleCompiler.AlgorithmBundle.Import("ForesTycoon.Simulation/World/Economy.cs", File.ReadAllText(Path.Combine(workspace, "ForesTycoon.Simulation/World/Economy.cs"))));
            var reference = ForesTycoon.RuleCompiler.AlgorithmBuild.Store(bundle, workspace, Path.Combine(folder, "project.json"));
            string? reason = ForesTycoon.RuleCompiler.AlgorithmBuild.StaleReason(reference);
            Assert.NotNull(reason);
            Assert.Contains("hiányzik", reason);
            Assert.Null(ForesTycoon.RuleCompiler.AlgorithmBuild.StaleReason(null));
        } finally { Directory.Delete(folder, recursive: true); }
    }
}

/// <summary>Gives each test its own species book, so worlds in parallel tests never install edits into each other.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class SpeciesBookAttribute : Xunit.Sdk.BeforeAfterTestAttribute
{
    // The AsyncLocal context ends with the test's own async flow; nothing to undo in After.
    public override void Before(System.Reflection.MethodInfo methodUnderTest) => _ = ForestSpeciesBook.EnterContext(null);
}

[SpeciesBook]
public sealed class WorldPaintingTests
{
    private static GameWorld Create(WorldScenario scenario) => new(GameWorld.ScenarioSettings(scenario), enableRendering: false);

    [Fact]
    public void WaterTerrainAndForestPaintBuildTheWorldAndSurviveSaving()
    {
        var scenario = GameWorld.DefaultScenario(11, 32);
        using var world = Create(scenario); world.StartScenario(scenario);
        int tiles = world.TileGrid.Columns * world.TileGrid.Rows;
        int dry = Enumerable.Range(0, tiles).First(t => !world.IsWaterTile(t) && t % world.TileGrid.Rows is > 3 and < 28 && t / world.TileGrid.Rows is > 3 and < 28);
        foreach (var (node, height) in world.LakeTargets(new[] { dry, dry + 1 }, scenario.HeightPaint)) scenario.HeightPaint[node] = height;
        int forest = Enumerable.Range(0, tiles).First(t => t != dry && !world.IsWaterTile(t) && world.IsUnpaved(t) && Math.Abs(t - dry) > 70);
        scenario.ForestPaint[forest] = "Oak";
        int cleared = Enumerable.Range(0, tiles).First(t => world.TileSpecies(t) != ForestSpecies.None && t != forest && Math.Abs(t - dry) > 70);
        scenario.ForestPaint[cleared] = "";
        world.StartScenario(scenario);
        Assert.True(world.IsWaterTile(dry));
        Assert.Equal(ForestSpecies.Oak, world.TileSpecies(forest));
        Assert.Equal(ForestSpecies.None, world.TileSpecies(cleared));
        using var stream = new MemoryStream(); world.Save(stream); stream.Position = 0;
        using var loaded = Create(scenario); loaded.Load(stream);
        Assert.True(loaded.IsWaterTile(dry));
        Assert.Equal(ForestSpecies.Oak, loaded.TileSpecies(forest));
    }

    [Fact]
    public void AProjectSavedWithRetiredSpeciesFieldsStillLoads()
    {
        var project = GameWorld.DefaultRuleProject(); project.World = GameWorld.DefaultScenario(5, 32);
        string old = project.ToJson().Replace("\"maximumBiomass\":",
            "\"annualGrowthRate\": 0.065, \"preferredMoisture\": 0.7, \"moistureTolerance\": 0.34, \"woodDensity\": 0.92, \"maximumBiomass\":");
        Assert.Contains("woodDensity", old);
        Assert.Equal(project.ToJson(), RuleProject.FromProjectJson(old).ToJson());
    }

    [Fact]
    public void EditedSpeciesNumbersReachTheProfileAndTheTimberPriceAndResetWithTheProject()
    {
        var scenario = GameWorld.DefaultScenario(5, 32);
        var oak = scenario.Species.Single(s => s.Id == "Oak");
        double biomass = oak.MaximumBiomass, price = oak.TimberPrice;
        oak.MaximumBiomass = biomass * 2; oak.TimberPrice = 99;
        using var world = Create(scenario);
        try {
            world.StartScenario(scenario);
            Assert.Equal((float)(biomass * 2), world.WithSpecies(() => ForestSpeciesProfile.For(ForestSpecies.Oak).MaximumBiomass), 5);
            Assert.Equal(99, world.WithSpecies(() => ForestryLogistics.TimberPrice(ForestSpecies.Oak)));
            Assert.Equal(ForestSpeciesTraits.Builtin(ForestSpecies.Beech).Name, world.WithSpecies(() => ForestSpeciesTraits.For(ForestSpecies.Beech).Name));
            Assert.Single(GameWorld.SpeciesEdits(scenario));
            world.QueueRuleProject(GameWorld.DefaultRuleProject()); world.ExecutePendingCommands();
            Assert.Equal((float)(biomass * 2), world.WithSpecies(() => ForestSpeciesProfile.For(ForestSpecies.Oak).MaximumBiomass), 5);
            Assert.Equal(99, world.WithSpecies(() => ForestryLogistics.TimberPrice(ForestSpecies.Oak)));
            var reset = GameWorld.DefaultRuleProject();
            reset.World = world.RuleProjectDocument.World;
            reset.World.Species.Clear();
            world.QueueRuleProject(reset); world.ExecutePendingCommands();
            Assert.Equal((float)biomass, world.WithSpecies(() => ForestSpeciesProfile.For(ForestSpecies.Oak).MaximumBiomass), 5);
            Assert.Equal(price, world.WithSpecies(() => ForestryLogistics.TimberPrice(ForestSpecies.Oak)));
        } finally { ForestSpeciesBook.Apply(null); }
    }

    [Fact]
    public void RoadWeatheringRatesAreTunable()
    {
        double Condition(Dictionary<string, double> tuning)
        {
            using var world = new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false);
            world.QueueTuning(tuning); world.ExecutePendingCommands();
            for (int id = 0; id < world.Map.Tiles.Count - 1 && world.RoadCount == 0; id++) { world.QueueRoadPath(id, id + 1, false, RoadPaving.Macadam); world.ExecutePendingCommands(); }
            int tile = world.CaptureCheckpoint().Terrain.Roads[0].TileId;
            for (int i = 0; i < 600; i++) world.Update(1.0 / 30);
            return world.GetRoadCondition(tile);
        }
        Assert.True(Condition(new()) < 1);
        Assert.Equal(1, Condition(new() { ["MacadamWeather"] = 0, ["MacadamRainWeather"] = 0 }), 6);
    }
}

public sealed class GrowthWaterResponseTests
{

    [Fact]
    public void GrowthWaterResponseHasAnExecutableGraphAndEnglishInputs()
    {
        foreach (var hook in WorldBehaviorPolicy.Hooks.Where(h => h.Id == "water.stress")) {
            var graph = RuleProject.DefaultGraph(hook);
            Assert.All(hook.Inputs!, input => Assert.Contains(".", input));
            Assert.DoesNotContain(graph.Nodes, n => n.Operation == BehaviorOperation.Native);
        }
    }
}
