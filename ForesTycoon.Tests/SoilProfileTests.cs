namespace ForesTycoon.Tests;

public sealed class SoilProfileTests
{
    [Fact]
    public void AuthoredHorizonsReplaceTheBuiltInProfileAndInvalidOnesAreRefused()
    {
        var soil = GameWorld.DefaultScenario().SoilTypes.Single(s => s.Id == "loam");
        Assert.Equal(4, soil.Profile().Count);
        soil.Horizons = new() { new() { Name = "A", Depth = .4, Color = "#553311" } };
        Assert.Single(soil.Profile());

        var scenario = GameWorld.DefaultScenario();
        scenario.SoilTypes[0].Horizons = new() { new() { Name = "A", Depth = 0, Color = "#553311" } };
        Assert.Throws<InvalidDataException>(scenario.Validate);
        scenario.SoilTypes[0].Horizons = new();
        scenario.ProfileScale = 0;
        Assert.Throws<InvalidDataException>(scenario.Validate);
    }
}
