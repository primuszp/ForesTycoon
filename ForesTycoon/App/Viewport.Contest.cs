using System;
using System.Collections.Generic;
using System.Linq;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
using Vec4 = System.Numerics.Vector4;

namespace ForesTycoon;

/// <summary>The contest with the other estate: how the two stand, and the news of what the rival does.</summary>
sealed partial class Viewport
{
    private readonly record struct Standing(double Worth, double Balance, int Parcels, double Hectares, double Delivered, double Health, int Machines);

    private bool showRanking;
    private (double Time, object Map, Standing[] Of) ranking;
    private object newsOf;
    private int[] newsOwners;
    private readonly HashSet<int> newsPlants = new();
    private bool newsMarketFull;
    private int newsDissolved;

    private static readonly Vec4 PlayerColour = new(1, .84f, .36f, 1), RivalColour = new(.93f, .42f, .33f, 1);

    private Standing StandingOf(Estate estate)
    {
        var l = world.Logistics;
        var (worth, balance) = world.WorthOf(estate);
        int parcels = 0, tiles = 0, trees = 0; double health = 0;
        if (l.Land is { } land) for (int p = 0; p < land.Owners.Length; p++) {
            if (land.Owners[p] != estate.Number) continue;
            parcels++;
            foreach (int tile in land.Tiles(p)) {
                tiles++;
                if (!world.Forest.TryGetPresentedPatch(tile, out var patch)) continue;
                for (int i = 0; i < patch.Count; i++) { trees++; health += patch.Trees[i].Health; }
            }
        }
        return new(worth, balance, parcels, tiles * world.TileArea / 10000, estate.Number == 0 ? world.DeliveredTimber : estate.Delivered, trees == 0 ? 0 : health / trees,
            l.Machines.Count(m => m.Estate == estate.Number) + l.Trucks.Count(t => t.Estate == estate.Number));
    }

    /// <summary>A few lines a year: land, plants, the buyer's demand and the end of a rival, not every machine it buys.</summary>
    private void TrackRival()
    {
        if (!world.Contest || world.Logistics.Land is not { } land) { newsOf = null; return; }
        var l = world.Logistics;
        bool fresh = newsOf != world.Map; newsOf = world.Map;
        if (fresh) { newsPlants.Clear(); newsOwners = (int[])land.Owners.Clone(); }
        bool full = l.Mills.Exists(m => l.YearlyDemand(m) is double demand && m.YearReceived >= demand);
        int dissolved = l.Estates.Count(e => e.Dissolved);
        if (!land.Owners.AsSpan().SequenceEqual(newsOwners)) {
            for (int p = 0; p < land.Owners.Length; p++)
                if (land.Owners[p] is > 0 and var owner && newsOwners[p] != owner) {
                    var tiles = land.Tiles(p);
                    AddJournal($"{l.Estates[owner].Name} földet vett: már {land.Owners.Count(o => o == owner)} részlete van.", RivalColour, tiles[tiles.Length / 2 + LandRegister.Side / 2]);
                }
            newsOwners = (int[])land.Owners.Clone();
        }
        foreach (var mill in l.Mills)
            if (mill is { Works: not null, Estate: > 0 } && newsPlants.Add(mill.TileId) && !fresh)
                AddJournal($"{l.Estates[mill.Estate].Name} üzemet alapított: {mill.Kind.Label()}.", RivalColour, mill.TileId);
        if (full && !newsMarketFull && !fresh) AddJournal("Betelt a közös piac éves kerete: a fűrészmalom március 1-jéig fél árat fizet a fáért. Ami a saját üzemedbe megy, azt ez nem érinti.", HudTheme.AmberAccent);
        if (dissolved > newsDissolved && !fresh) AddJournal($"{l.Estates.Last(e => e.Dissolved).Name} csődbe ment. A gépei eltűntek, a földje újra megvehető.", HudTheme.Good, sound: GameSounds.MissionReached);
        (newsMarketFull, newsDissolved) = (full, dissolved);
    }

    /// <summary>What the year close says of the contest, and whether it has just been decided: won, lost, or null.</summary>
    private (string Line, bool? Won) ContestAtYearClose(long closedYear)
    {
        if (!world.Contest || world.Logistics.Estates.Exists(e => e.Worth.Count < closedYear)) return default;
        string line = "Birtokérték: " + string.Join(", ", world.Logistics.Estates.Select(e => $"{(e.Number == 0 ? "te" : e.Name)} {e.Worth[(int)closedYear - 1]:N0} eFt")) + ".";
        return (line, closedYear == SimulationWorld.ContestYears ? world.ContestWinner.Number == 0 : null);
    }

    private void DrawRankingWindow()
    {
        if (!showRanking) return;
        if (!world.Contest) { showRanking = false; return; }
        if (!BeginGameWindow("Rangsor", ref showRanking, new Vec2(20, toolbarBottom + 10), 430)) return;
        var l = world.Logistics; var estates = l.Estates;
        if (ranking.Map != world.Map || ImGui.GetTime() - ranking.Time > 1) ranking = (ImGui.GetTime(), world.Map, [.. estates.Select(StandingOf)]);
        int left = SimulationWorld.ContestYears - (int)Calendar().Year + 1;
        if (world.ContestWinner is { } winner) PlainText.Colored(winner.Number == 0 ? HudTheme.Good : HudTheme.Bad,
            winner.Number == 0 ? $"Megnyerted a {SimulationWorld.ContestYears} éves versenyt." : $"A {SimulationWorld.ContestYears} éves versenyt {winner.Name} nyerte.");
        else PlainText.Colored(HudTheme.AmberAccent, left > 1 ? $"Még {left} erdőév a verseny végéig" : "Ez a verseny utolsó éve");

        if (ImGui.BeginTable("##ranking", estates.Count + 1, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.RowBg)) {
            ImGui.TableNextColumn();
            foreach (var e in estates) {
                ImGui.TableNextColumn();
                PlainText.Colored(e.Number == 0 ? PlayerColour : RivalColour, e.Number == 0 ? "Te" : e.Name);
                if (e.Forester != null) PlainText.Colored(HudTheme.Muted, Scenarios.LevelName(e.Forester.Level));
                else if (e.Dissolved) PlainText.Colored(HudTheme.Muted, "csődbe ment");
            }
            Row("Birtokérték", s => $"{s.Worth:N0} eFt", "Pénz + a földön álló fa nyers rönkára + a gépek és üzemek vételárának fele.");
            Row("Pénz", s => $"{s.Balance:N0} eFt");
            Row("Föld", s => $"{s.Parcels} részlet · {s.Hectares:0.#} ha");
            Row("Leszállított fa", s => HudTheme.Timber(s.Delivered));
            Row("Erdőállapot", s => s.Parcels == 0 ? "–" : $"{s.Health * 100:0}%");
            Row("Jármű", s => s.Machines.ToString());
            ImGui.EndTable();
        }
        foreach (var mill in l.Mills)
            if (l.YearlyDemand(mill) is double demand and > 0) {
                ImGui.Separator();
                ImGui.TextUnformatted("Közös piac idén");
                ImGui.ProgressBar((float)Math.Clamp(mill.YearReceived / demand, 0, 1), new Vec2(-1, 20), $"{HudTheme.Timber(mill.YearReceived)} / {HudTheme.Timber(demand)} teljes áron");
                if (ImGui.IsItemHovered()) PlainText.Tooltip("A fűrészmalom évente ennyi fáért fizet teljes árat a két erdészetnek együtt, a többiért a felét.");
            }
        if (estates[0].Worth.Count > 1) DrawWorthLines(estates);
        ImGui.End();

        void Row(string label, Func<Standing, string> text, string tip = null)
        {
            ImGui.TableNextRow(); ImGui.TableNextColumn();
            PlainText.Colored(HudTheme.Muted, label);
            if (tip != null && ImGui.IsItemHovered()) PlainText.Tooltip(tip);
            foreach (var standing in ranking.Of) { ImGui.TableNextColumn(); ImGui.TextUnformatted(text(standing)); }
        }
    }

    private static void DrawWorthLines(List<Estate> estates)
    {
        ImGui.Separator();
        double low = Math.Min(0, estates.Min(e => e.Worth.Min())), high = Math.Max(1, estates.Max(e => e.Worth.Max()));
        int years = Math.Max(SimulationWorld.ContestYears, estates[0].Worth.Count);
        ImGui.TextUnformatted("Birtokérték évente"); ImGui.SameLine();
        PlainText.Colored(HudTheme.Muted, $"legfeljebb {high:N0} eFt");
        const float Height = 96;
        var at = ImGui.GetCursorScreenPos(); float width = ImGui.GetContentRegionAvail().X;
        var draw = ImGui.GetWindowDrawList();
        Vec2 Point(int year, double value) => at + new Vec2(4 + (width - 8) * year / Math.Max(1, years - 1), 4 + (Height - 8) * (float)((high - value) / (high - low)));
        draw.AddRectFilled(at, at + new Vec2(width, Height), ImGui.GetColorU32(HudTheme.PanelLight), 6);
        draw.AddLine(Point(0, 0), Point(years - 1, 0), ImGui.GetColorU32(HudTheme.Muted with { W = .35f }));
        foreach (var e in Enumerable.Reverse(estates)) {
            uint colour = ImGui.GetColorU32(e.Number == 0 ? PlayerColour : RivalColour);
            for (int i = 1; i < e.Worth.Count; i++) draw.AddLine(Point(i - 1, e.Worth[i - 1]), Point(i, e.Worth[i]), colour, 2.2f);
            draw.AddCircleFilled(Point(e.Worth.Count - 1, e.Worth[^1]), 3.5f, colour);
        }
        ImGui.Dummy(new Vec2(width, Height));
        PlainText.Colored(HudTheme.Muted, "1. év");
        string last = $"{years}. év";
        ImGui.SameLine(at.X + width - ImGui.GetWindowPos().X - ImGui.CalcTextSize(last).X);
        PlainText.Colored(HudTheme.Muted, last);
    }
}
