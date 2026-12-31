namespace ForesTycoon.Rules;

// Zero is the self-staffed sawmill stored by existing projects and command journals.
// From KaolinPit on come the plants that only trade: three sources that give a supply, then two buyers that take a product.
// Append only: saves store the number.
public enum ForestIndustry { EstateSawmill, Sawmill, PaperMill, PowerPlant, KaolinPit, ChemicalWorks, CoalMine, TimberMerchant, PrintWorks }

public static class ForestIndustryNames
{
    /// <summary>The side of the square plot, in tiles. Plants of older saves keep their two-tile plot.</summary>
    public static int PlotSide(this ForestIndustry kind) => kind switch {
        ForestIndustry.PowerPlant => 4,
        ForestIndustry.PaperMill or ForestIndustry.KaolinPit or ForestIndustry.ChemicalWorks or ForestIndustry.CoalMine => 3,
        _ => 2
    };

    /// <summary>
    /// Where lorries stop on the receiving lane: the lane tile, and metres past its middle. The first stand takes timber, the last one everything else.
    /// The bed of a rig is 3.8 m behind that point; docs/fogadoutak-terv.hu.md has the plan of every plant.
    /// </summary>
    public static (int Tile, float Shift)[] Stands(this ForestIndustry kind) => kind switch {
        ForestIndustry.PaperMill => [(1, 5.2f), (3, -3)],
        ForestIndustry.PowerPlant => [(1, 5.2f), (3, 1)],
        ForestIndustry.CoalMine => [(3, -.2f)], // under the bunker
        ForestIndustry.ChemicalWorks => [(2, -5.4f)],
        _ => [(1, 5.2f)]
    };

    public static string Label(this ForestIndustry kind) => kind switch {
        ForestIndustry.EstateSawmill => "Uradalmi fűrészmalom",
        ForestIndustry.Sawmill => "Fűrészmalom",
        ForestIndustry.PaperMill => "Papírüzem",
        ForestIndustry.PowerPlant => "Széntüzelésű hőerőmű",
        ForestIndustry.KaolinPit => "Kaolinbánya",
        ForestIndustry.ChemicalWorks => "Vegyiüzem",
        ForestIndustry.CoalMine => "Szénbánya",
        ForestIndustry.TimberMerchant => "Fatelep",
        ForestIndustry.PrintWorks => "Nyomda",
        _ => throw new System.ArgumentOutOfRangeException(nameof(kind))
    };
}
