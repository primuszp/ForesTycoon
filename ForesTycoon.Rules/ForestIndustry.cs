namespace ForesTycoon.Rules;

// Zero is the self-staffed sawmill stored by existing projects and command journals.
public enum ForestIndustry { EstateSawmill, Sawmill, PaperMill, PowerPlant }

public static class ForestIndustryNames
{
    public static string Label(this ForestIndustry kind) => kind switch {
        ForestIndustry.EstateSawmill => "Uradalmi fűrészmalom",
        ForestIndustry.Sawmill => "Fűrészmalom",
        ForestIndustry.PaperMill => "Papírüzem",
        ForestIndustry.PowerPlant => "Széntüzelésű hőerőmű",
        _ => throw new System.ArgumentOutOfRangeException(nameof(kind))
    };
}
