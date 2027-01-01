using ForesTycoon.Rules;

namespace ForesTycoon.Tests;

/// <summary>An own plant has to earn more than selling its wood to a stranger's mill, or nobody builds one.</summary>
public sealed class IndustryPriceTests
{
    private static ForestryLogistics Rules(out GameWorld world)
    {
        world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        return world.Logistics;
    }

    // What one batch leaves after everything but the wood is bought at the depot.
    private static double Batch(ForestryLogistics l, ForestIndustry kind, bool kaolin, bool chemicals)
    {
        int paper = kind == ForestIndustry.PaperMill ? 1 : 0, power = kind == ForestIndustry.PowerPlant ? 1 : 0;
        double Buy(string input, IndustrySupply cargo, params double[] of) => l.Gameplay.Evaluate("industry.purchaseCost", l.Gameplay.Evaluate(input, of), (int)cargo);
        double made = l.Gameplay.Evaluate("industry.yield", paper, power, kaolin ? 1 : 0, chemicals ? 1 : 0);
        return l.Gameplay.Evaluate("industry.payout", made, paper, power) - Buy("industry.labour", IndustrySupply.Labour, paper, power)
            - (kaolin ? Buy("industry.kaolin", IndustrySupply.Kaolin, paper) : 0) - (chemicals ? Buy("industry.chemicals", IndustrySupply.Chemicals, paper) : 0);
    }

    private static double Wood(ForestryLogistics l, double volume, ForestSpecies species) =>
        l.Gameplay.Evaluate("economy.sale", volume * ForestryLogistics.TimberPrice(species), l.Tuning[Tune.TimberPriceFactor], volume, 0);

    [Fact]
    public void SawnTimberEarnsMoreThanTheLog()
    {
        var l = Rules(out var world); using var owned = world;
        foreach (var species in new[] { ForestSpecies.Spruce, ForestSpecies.Beech, ForestSpecies.Oak })
            Assert.True(Batch(l, ForestIndustry.Sawmill, false, false) > Wood(l, 1, species), species.ToString());
    }

    [Fact]
    public void PaperPaysOnceItsAdditivesCome()
    {
        var l = Rules(out var world); using var owned = world;
        double wood = Wood(l, l.Gameplay.Evaluate("industry.batchInput", 1, 0), ForestSpecies.Spruce);
        double plain = Batch(l, ForestIndustry.PaperMill, false, false), clay = Batch(l, ForestIndustry.PaperMill, true, false), both = Batch(l, ForestIndustry.PaperMill, true, true);
        Assert.True(plain < wood && clay > wood && both > 1.8 * wood, $"{wood} {plain} {clay} {both}");
    }

    [Fact]
    public void BoughtCoalIsNoMoneyMachine()
    {
        var l = Rules(out var world); using var owned = world;
        double coal = l.Gameplay.Evaluate("industry.purchaseCost", 1, (int)IndustrySupply.Coal), power = l.Gameplay.Evaluate("industry.payout", 1, 0, 1);
        Assert.InRange(power - coal, 1, .1 * coal);   // the lorry still has to be paid out of it
        Assert.True(power > Wood(l, 1, ForestSpecies.Spruce));   // burning weak wood beats selling it
        // A mine of one's own needs no forest either: at the half prices and 900-second years of the career it takes seven forest years to pay for itself and the plant.
        double year = 900 * ForestryLogistics.SourceOutput(ForestIndustry.CoalMine) * power;
        Assert.InRange((l.PlantPrice(ForestIndustry.PowerPlant) + l.PlantPrice(ForestIndustry.CoalMine)) / 2 / year, 7, 12);
    }

    [Theory]
    [InlineData(ForestIndustry.Sawmill, 20000)]
    [InlineData(ForestIndustry.PowerPlant, 35000)]
    [InlineData(ForestIndustry.PaperMill, 60000)]
    [InlineData(ForestIndustry.KaolinPit, 15000)]
    [InlineData(ForestIndustry.ChemicalWorks, 15000)]
    [InlineData(ForestIndustry.CoalMine, 15000)]
    [InlineData(ForestIndustry.TimberMerchant, 8000)]
    [InlineData(ForestIndustry.PrintWorks, 25000)]
    public void EveryPlantHasItsPrice(ForestIndustry kind, double price)
    {
        var l = Rules(out var world); using var owned = world;
        Assert.Equal(price, l.PlantPrice(kind), 6);
    }
}
