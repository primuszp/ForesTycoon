namespace ForesTycoon;

/// <summary>Month names and season wording shared by the card, the panel, the diary and the editor.</summary>
internal static class WorkSeasons
{
    internal static readonly string[] MonthNames = { "jan.", "febr.", "márc.", "ápr.", "máj.", "jún.", "júl.", "aug.", "szept.", "okt.", "nov.", "dec." };

    /// <summary>"nyitva", the month it opens, or "zárva".</summary>
    internal static string State(WorkSeason season) =>
        season.Open ? "nyitva" : season.NextMonth > 0 ? MonthNames[season.NextMonth - 1] : "zárva";

    /// <summary>Why work waits for its season, or null while the season is open.</summary>
    internal static string Closed(WorkSeason season) => season.Open ? null :
        season.NextMonth > 0 ? $"Idényen kívül · következő nyitás {MonthNames[season.NextMonth - 1]}" : "A munka ebben a naptárban zárva.";
}
