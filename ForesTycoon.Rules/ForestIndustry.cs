namespace ForesTycoon.Rules;

// Zero is the self-staffed sawmill stored by existing projects and command journals.
// From KaolinPit on come the plants that only trade: three sources that give a supply, then two buyers that take a product.
// Append only: saves store the number.
public enum ForestIndustry { EstateSawmill, Sawmill, PaperMill, PowerPlant, KaolinPit, ChemicalWorks, CoalMine, TimberMerchant, PrintWorks }

public static class ForestIndustryNames
{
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
