namespace ForesTycoon.Rules;

// Zero is the self-staffed sawmill stored by existing projects and command journals.
// The last three are source plants: they give a supply instead of working wood up. Append only: saves store the number.
public enum ForestIndustry { EstateSawmill, Sawmill, PaperMill, PowerPlant, KaolinPit, ChemicalWorks, CoalMine }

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
        _ => throw new System.ArgumentOutOfRangeException(nameof(kind))
    };
}
