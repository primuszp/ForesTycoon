using System;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;
using NVec2 = System.Numerics.Vector2;
using NVec4 = System.Numerics.Vector4;

namespace ForesTycoon;

// The yearly review: the closed year's figures, the bankruptcy warning and its end, and the estate-completed card.
sealed partial class Viewport
{
    private YearReview yearReview;
    private bool resumeAfterReview, yearReviewShown;
    private double? yearStartStock;

    /// <summary>March 1 in a menu-started game. The missions are last frame's: the annual counters have already turned.</summary>
    private void ReviewYear(EstateYear closed, EstateYear opened)
    {
        double stock = world.ForestStatistics.TotalTimber;
        double? stockChange = stock - yearStartStock;
        yearStartStock = stock;
        if (!plainLaunch || smokeTestFrameLimit.HasValue || captureDirectory != null || !EstateStakes.Due(session, closed.Year)) return;
        var missions = annualProgress.Concat(missionProgress).Select(mission => mission.State).ToArray();
        double balance = opened.OpeningBalance ?? world.Balance, creditLimit = world.Tuning[Tune.CreditLimit];
        var (judged, outcome) = EstateStakes.AtYearClose(session, balance, creditLimit);
        var (after, completed) = EstateStakes.Completion(judged, missions);
        session = after with { StakesYear = closed.Year };
        var (standings, won) = ContestAtYearClose(closed.Year);
        if (outcome == YearOutcome.Fine && !completed && won == null && !yearReviews) return;
        double income = (opened.OpeningIncome - closed.OpeningIncome) ?? 0, change = (opened.OpeningBalance - closed.OpeningBalance) ?? 0;
        int reached = missions.Count(state => state == MissionState.Reached);
        yearReview = new(closed.Year, income, income - change, balance, opened.OpeningDeliveries - closed.OpeningDeliveries,
            closed.PlantedTiles * world.TileArea / 10000, stockChange, reached, missions.Length, outcome, completed,
            EstateStakes.Verdict(reached, missions.Length, change, outcome), creditLimit,
            world.Logistics.OpeningDensity(), world.Logistics.LastHaulProfit, world.Logistics.LastExtractionMetres) { Standings = standings, Won = won };
        yearReviewShown = false;
    }

    private void CloseYearReview()
    {
        yearReview = null;
        if (resumeAfterReview) simulationClock.IsPaused = false;
    }

    private void DrawYearReview()
    {
        if (yearReview is not { } review) return;
        if (!yearReviewShown) {
            // Like the season card: an ordinary year waits until the tool is down. A warning or the end does not.
            if (review.Outcome == YearOutcome.Fine && ToolInHand) return;
            yearReviewShown = true;
            resumeAfterReview = !simulationClock.IsPaused;
        }
        simulationClock.IsPaused = true;   // the card holds the year: the tempo buttons cannot play past it
        bool bankrupt = review.Outcome == YearOutcome.Bankrupt;
        ImGui.SetNextWindowPos(new NVec2(Width * 0.5f, Height * 0.45f), ImGuiCond.Always, new NVec2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new NVec2(540, 0), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 18f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new NVec2(28, 24));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, HudTheme.Panel with { W = 0.97f });
        ImGui.Begin("##year-review", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings);
        PlainText.Colored(bankrupt ? HudTheme.Bad : HudTheme.AmberAccent, $"{review.Year}. ERDŐÉV MÉRLEGE");
        TitleText(bankrupt ? "Csőd" : review.Won is bool won ? won ? "Megnyerted a versenyt" : "A versenyt elvesztetted" : review.Completed ? "Birtok teljesítve" : "Évzárás", large: true);
        ImGui.Spacing();
        Row("Bevétel", $"{review.Income:N0} eFt", HudTheme.Parchment);
        Row("Kiadás", $"{review.Spent:N0} eFt", HudTheme.Parchment);
        Row("Egyenleg", $"{review.Balance:N0} eFt", review.Balance >= 0 ? HudTheme.Good : review.Outcome == YearOutcome.Fine ? HudTheme.AmberAccent : HudTheme.Bad);
        Row("Leszállított faanyag", HudTheme.Timber(review.Delivered), HudTheme.Parchment);
        Row("Telepítés", $"{review.PlantedHectares:0.##} ha", HudTheme.Parchment);
        if (review.StockChange is double stock) Row("Élőfakészlet", $"{(stock >= 0 ? "+" : "")}{stock:N0} m³", stock >= 0 ? HudTheme.Good : HudTheme.AmberAccent);
        Row("Fuvar eredménye", $"{review.HaulProfit:N0} eFt", review.HaulProfit >= 0 ? HudTheme.Good : HudTheme.Bad);
        Row("Feltártság", $"{review.OpeningDensity:0.#} fm/ha", HudTheme.Parchment);
        if (review.ExtractionMetres > 0) Row("Átlagos közelítési táv", $"{review.ExtractionMetres:0} m", HudTheme.Parchment);
        if (review.Goals > 0) Row("Célok", $"{review.GoalsReached} / {review.Goals}", review.GoalsReached == review.Goals ? HudTheme.Good : HudTheme.Parchment);
        ImGui.Spacing();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 480);
        if (review.Completed && !bankrupt) ImGui.TextColored(HudTheme.Good, "A birtok minden kitűzött célja teljesült. A játék folytatható.");
        if (review.Standings != null) PlainText.Colored(review.Won switch { true => HudTheme.Good, false => HudTheme.Bad, _ => HudTheme.Parchment }, review.Standings);
        if (review.Won != null && !bankrupt) ImGui.TextUnformatted($"Lejárt a {SimulationWorld.ContestYears}. erdőév: véget ért a verseny. A játék folytatható.");
        PlainText.Colored(review.Outcome == YearOutcome.Fine ? HudTheme.Parchment : bankrupt ? HudTheme.Bad : HudTheme.AmberAccent, review.Verdict);
        if (review.Outcome != YearOutcome.Fine) PlainText.Colored(HudTheme.Muted, $"Hitelkeret: {review.CreditLimit:N0} eFt.");
        ImGui.PopTextWrapPos();
        ImGui.Spacing(); ImGui.Spacing();
        if (bankrupt) {
            if (ImGui.Button("Mentés betöltése", new NVec2(150, 40))) { OpenMenu(); ShowMenuPage(MenuPage.Load); }
            ImGui.SameLine();
            if (ImGui.Button("Új játék", new NVec2(110, 40))) { OpenMenu(); ShowMenuPage(MenuPage.NewGame); }
            ImGui.SameLine();
            if (ImGui.Button("Folytatás szabad játékként", new NVec2(210, 40))) {
                session = session with { FreePlay = true, Warned = false };
                CloseYearReview();
            }
        }
        else {
            if (ImGui.Button($"Tovább: {review.Year + 1}. erdőév", new NVec2(220, 40))) CloseYearReview();
            ImGui.SameLine(0, 18);
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 10);
            ImGui.Checkbox("Éves értékelő", ref yearReviews);
        }
        ImGui.End();
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(2);

        static void Row(string label, string value, NVec4 colour)
        {
            ImGui.TextUnformatted(label);
            ImGui.SameLine(240);
            PlainText.Colored(colour, value);
        }
    }
}
