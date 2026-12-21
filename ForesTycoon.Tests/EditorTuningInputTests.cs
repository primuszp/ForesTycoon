using ForesTycoon.Editor;

namespace ForesTycoon.Tests;

public sealed class EditorTuningInputTests
{
    private static RuleParameter[] Tunable() =>
        CurrentGameRules.Build().Rules.SelectMany(r => r.Parameters).Where(p => p.Tunable).ToArray();

    [Fact]
    public void EveryNumberHasOnePlace()
    {
        Assert.False(Enum.IsDefined(typeof(EditorPage), "Surfaces"));
        foreach (string key in TuningEditorView.SurfaceKeys) {
            var spec = GameTuning.Spec(key);
            Assert.NotNull(spec);
            Assert.Equal(EditorPage.Parameters, NumberPlaces.Page(spec.Rule, key));
        }
        var upkeep = GameTuning.Specs.First(s => s.Rule.StartsWith("upkeep.", StringComparison.Ordinal));
        Assert.Equal(EditorPage.Parameters, NumberPlaces.Page(upkeep.Rule, upkeep.Id));
        var processor = GameTuning.Specs.First(s => s.Rule == "machine.processor");
        Assert.Equal(EditorPage.Vehicles, NumberPlaces.Page(processor.Rule, processor.Id));
    }

    [Fact]
    public void EveryVehicleNumberBelongsToOneVehicleOrToAll()
    {
        Assert.Equal(3, NumberPlaces.VehicleKind("vehicle.fireTruck"));
        Assert.Equal(2, NumberPlaces.VehicleKind("machine.processor"));
        Assert.Equal(1, NumberPlaces.VehicleKind("machine.geometry.forwarder"));
        Assert.Equal(0, NumberPlaces.VehicleKind("vehicle.mass"));
        Assert.Null(NumberPlaces.VehicleKind("machine.movement"));
        Assert.Null(NumberPlaces.VehicleKind("upkeep.repair"));
    }

    [Fact]
    public void ASharedVehicleNumberOpensOnAVehicleThatShowsIt()
    {
        string movement = GameTuning.Specs.First(s => s.Rule == "machine.movement").Id;
        Assert.Equal(1, NumberPlaces.VehicleFor("vehicle.modelBinding", "ForwarderModelTrack", 0));
        Assert.Equal(2, NumberPlaces.VehicleFor("vehicle.modelBinding", "ProcessorModelTrack", 3));
        Assert.Equal(0, NumberPlaces.VehicleFor("vehicle.modelBinding", "TruckModelTrack", 1));
        Assert.Equal(1, NumberPlaces.VehicleFor("machine.movement", movement, 0));
        Assert.Equal(2, NumberPlaces.VehicleFor("machine.movement", movement, 2));
        Assert.Equal(1, NumberPlaces.VehicleFor("machine.movement", movement, 3));
        Assert.Equal(2, NumberPlaces.VehicleFor("machine.processor", "x", 0));
    }

    [Fact]
    public void EachVehicleShowsOnlyItsOwnOperatingNumbers()
    {
        Assert.True(NumberPlaces.ShowsOnVehicle("vehicle.fireTruck", 3));
        Assert.False(NumberPlaces.ShowsOnVehicle("vehicle.mass", 3));
        Assert.False(NumberPlaces.ShowsOnVehicle("machine.movement", 0));
        Assert.True(NumberPlaces.ShowsOnVehicle("machine.movement", 1));
        Assert.False(NumberPlaces.ShowsOnVehicle("vehicle.geometry", 0));
        Assert.False(NumberPlaces.ShowsOnVehicle("upkeep.repair", 0));
    }

    [Fact]
    public void AFixedDecimalFieldSavesWhatItShowsWithoutSinglePrecisionNoise()
    {
        var price = new NumberSpec(0, 1000, null, TuningInputKind.Number, "%.1f", []);
        Assert.Equal(12.3, TuningInput.Accept(price, (float)12.3));
        Assert.Equal(0.15, TuningInput.Accept(price with { Format = "%.2f" }, (float)0.15));
        Assert.Equal(0.123456, TuningInput.Accept(price with { Format = "%.6g" }, 0.123456));
    }

    [Fact]
    public void ACountSpecRoundsAndClampsAndANumberSpecRestoresTheExactDefault()
    {
        var count = new NumberSpec(1, 10, 3, TuningInputKind.Count, "%d", []);
        Assert.Equal(4, TuningInput.Accept(count, 3.6)); Assert.Equal(10, TuningInput.Accept(count, 99));
        var number = new NumberSpec(0, 1, 0.1, TuningInputKind.Number, "%.6g", []);
        Assert.Equal(0.1, TuningInput.Accept(number, (float)0.1)); Assert.Equal(0, TuningInput.Accept(number, -3));
    }

    [Fact]
    public void EveryTunableNumberIsAcceptedTheSameThroughItsSpec()
    {
        foreach (var p in Tunable())
            foreach (double raw in new[] { p.Min - 1, p.Max + 1, (p.Min + p.Max) / 2, (float)p.Default })
                Assert.Equal(TuningInput.Accept(p, raw), TuningInput.Accept(TuningInput.Spec(p), raw));
    }

    [Fact]
    public void ANewStockReadsItsInitialValueUntilTheTestWorldKnowsIt()
    {
        var state = new DynamicsEditorState(); string id = state.CreateStock();
        state.EditStock(state.Stocks[0], s => s.Initial = 12);
        double World(string key) => key == "world.treeCount" ? 3 : throw new ArithmeticException(key);
        Assert.Equal(12, state.ReadStock("stock." + id, World, new Dictionary<string, double>()));
        Assert.Equal(5, state.ReadStock("stock." + id, World, new Dictionary<string, double> { [id] = 5 }));
        Assert.Equal(3, state.ReadStock("world.treeCount", World, new Dictionary<string, double>()));
    }

    [Fact]
    public void EveryTunableNumberAcceptsWhatItsFieldCanProduce()
    {
        foreach (var p in Tunable())
            foreach (double raw in new[] { p.Min, p.Max, p.Min + (p.Max - p.Min) * .37, p.Min - 1, p.Max + 1 })
                _ = GameTuning.FromOverrides(new Dictionary<string, double> { [p.Key] = TuningInput.Accept(p, raw) });
    }

    [Fact]
    public void ReturningToTheDisplayedDefaultRestoresTheExactDefault()
    {
        var p = new RuleParameter("", 1, "", "key", 0, 1, .1);
        Assert.Equal(.1, TuningInput.Accept(p, (float).1));
    }

    [Theory]
    [InlineData("SeasonalForestry", "Toggle")]
    [InlineData("ForestryOfficeRequired", "Toggle")]
    [InlineData("TruckTrailerLayout", "Choice")]
    [InlineData("ProcessorSteeringModel", "Choice")]
    [InlineData("DieselPrice", "Number")]
    public void TheFieldFollowsTheParameter(string key, string kind)
    {
        var p = Tunable().First(p => p.Key == key);
        Assert.Equal(kind, TuningInput.Kind(p).ToString());
        if (kind == "Choice") Assert.Equal(p.Max - p.Min + 1, TuningInput.Choices(key).Length);
    }

    [Fact]
    public void EverySurfaceRowNamesExistingParameters()
    {
        var known = Tunable().Select(p => p.Key).ToHashSet();
        Assert.All(TuningEditorView.SurfaceKeys, key => Assert.Contains(key, known));
    }
}
