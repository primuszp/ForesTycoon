using System;
using System.Linq;
using ImGuiNET;
using NVec2 = System.Numerics.Vector2;

namespace ForesTycoon;

// The first-steps card on the forest-year estate: six steps read from the world, each with a button that shows where to act.
sealed partial class Viewport
{
    private int? firstStepsStartConnected;
    private bool savedByPlayer;

    private bool FirstStepsEstate => plainLaunch && session.Scene == Scenarios.All[0].Title && world?.Logistics != null;

    private FirstStepsFacts ReadFirstSteps()
    {
        firstStepsStartConnected ??= FirstSteps.Connected(world);
        return FirstSteps.Read(world, firstStepsStartConnected.Value, savedByPlayer);
    }

    private void DrawFirstSteps()
    {
        if (!FirstStepsEstate || session.FirstStepsClosed || menuPage != MenuPage.Closed || yearReview != null) return;
        int done = FirstSteps.Done(session.FirstStepsDone, ReadFirstSteps());
        if (done != session.FirstStepsDone) session = session with { FirstStepsDone = done };

        BeginPanel("##first-steps", new NVec2(Edge, Height - Edge - 76), new NVec2(0, 1), 330);
        ImGui.TextColored(HudTheme.AmberAccent, $"ELSŐ LÉPÉSEK   {done}/{FirstSteps.Count}");
        ImGui.SameLine(ImGui.GetContentRegionAvail().X - 8);
        if (ImGui.SmallButton("×##close-first-steps")) session = session with { FirstStepsClosed = true };
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Bezárás. A szünetmenüből (Esc) újra megnyitható.");
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 300);
        if (done == FirstSteps.Count) {
            ImGui.TextUnformatted("Megvan az első kör: út, telepítés, gyérítés, fuvar és mentés. A további éves célokat az Erdőnapló mutatja.");
            if (ImGui.Button("Rendben")) session = session with { FirstStepsClosed = true };
        }
        else {
            var draw = ImGui.GetWindowDrawList();
            float line = ImGui.GetTextLineHeight();
            for (int i = 0; i < FirstSteps.Count; i++) {
                var colour = i < done ? HudTheme.Good : i == done ? HudTheme.AmberAccent : HudTheme.Muted;
                var at = ImGui.GetCursorScreenPos() + new NVec2(6, line * .5f);
                if (i <= done) draw.AddCircleFilled(at, 4, GameIcons.Color(colour)); else draw.AddCircle(at, 4, GameIcons.Color(colour));
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 18);
                ImGui.TextColored(i == done ? HudTheme.Parchment : colour, FirstSteps.Steps[i].Title);
                if (i != done) continue;
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 18);
                ImGui.TextColored(HudTheme.Muted, FirstSteps.Steps[i].Hint);
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 18);
                if (ImGui.SmallButton(FirstSteps.Steps[i].Action + "##first-step")) ShowFirstStep(i);
            }
        }
        ImGui.PopTextWrapPos();
        EndPanel();
    }

    /// <summary>Takes the player to the step: the survey's own task when it has one, otherwise the tool the step needs.</summary>
    private void ShowFirstStep(int step)
    {
        ForestTask? Advised(ForestJob job) => yearView == null ? null : yearView.Next.Job == job ? yearView.Next : yearView.Other is { } other && other.Job == job ? other : null;
        switch (step) {
            case 0:
                if (yearView is { Disconnected: > 0 }) OpenForestTask(new(ForestJob.Connect, yearView.IsolatedTile));
                else SelectTool(TerrainEditTool.SkidTrail);
                break;
            case 1: if (Advised(ForestJob.Plant) is { } plant) OpenForestTask(plant); else ChooseVerb(Verb.Tend); break;
            case 2: if (Advised(ForestJob.Thin) is { } thin) OpenForestTask(thin); else ChooseVerb(Verb.Tend); break;
            case 3: if (Advised(ForestJob.Haul) is { } haul) OpenForestTask(haul); else BeginTimberHaul(); break;
            case 4: GameSpeed = 16; simulationClock.IsPaused = false; break;
            default: OpenMenu(); ShowMenuPage(MenuPage.Save); break;
        }
    }
}
