using System;
using System.Collections.Generic;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
using Vec4 = System.Numerics.Vector4;

namespace ForesTycoon.Editor;

internal sealed partial class MapEditorView
{
    private int railwayStart = -1, railwayEdit = -1;
    private readonly SlicedPreviewCache<(int From, int To, int Replacing), RailPlan> railwayPreviews = new(4, 120);
    private static readonly Vec4 RailColour = new(.35f, .9f, .81f, 1);

    private void CancelRailway()
    {
        railwayStart = railwayEdit = -1;
        railwayPreviews.Clear();
    }

    internal void BeginRailwayEdit(int index)
    {
        CancelMapGesture();
        structureTool = StructureTool.Railway;
        railwayEdit = index;
    }

    private static int RailwayStart(GameWorld world, int tile) => world.Logistics.SupplyYard(tile)?.TileId ?? tile;
    private static string StartName(GameWorld world, int tile) => $"{world.Logistics.MillAt(tile)?.Kind.Label() ?? (world.Logistics.DepotAt(tile) != null ? "Telephely" : "Rakodó")} #{tile}";

    private string RailwayStartProblem(GameWorld world, int tile)
    {
        tile = RailwayStart(world, tile);
        var lines = scene.World.Railways;
        if (railwayEdit < 0 && lines.Count >= 32) return "A pályán legfeljebb 32 kisvasúti vonal lehet.";
        int index = lines.FindIndex(line => line.From == tile);
        if (index >= 0 && index != railwayEdit) return "Innen már indul kisvasút. Áthelyezéshez válaszd ki a vonalat a listán.";
        if (index < 0 && world.Logistics.Railways.Exists(line => line.From == tile))
            return "Ezt a kiindulópontot a rögzített jelenet egyik vonala használja.";
        if (world.Logistics.SupplyYard(tile) == null && world.Logistics.StackAt(tile) == null && !world.Logistics.CanPlaceStack(tile))
            return "Válassz telephelyet, rakodót vagy szabad csempét egy út vagy közelítőnyom mellett.";
        return null;
    }

    // Keep pathfinding within the frame budget, even on a large map with no available route.
    internal RailPlan PreviewRailway(GameWorld world, int tile)
    {
        var logistics = world.Logistics;
        int from = railwayStart, to = logistics.MillAt(tile)?.TileId ?? tile;
        int replacing = railwayEdit < 0 ? -1 : scene.World.Railways[railwayEdit].From;
        railwayPreviews.BeginFrame((logistics, world.Map.NavigationVersion, world.Forest.EditRevision,
            logistics.Stacks.Count, logistics.Railways.Count, world.Tuning));
        IEnumerable<int> Plan(WorkResult<RailPlan> result) =>
            logistics.PlanRailwayWork(from, to, result, allowNewStack: true, ignoreFrom: replacing);
        if (!railwayPreviews.Request((from, to, replacing), Plan, out var plan)) {
            railwayPreviews.Advance(1024);
            railwayPreviews.Request((from, to, replacing), Plan, out plan);
        }
        return plan;
    }

    internal void RailwayClick(GameWorld world, int tile)
    {
        if (railwayStart < 0) {
            if (RailwayStartProblem(world, tile) is string problem) { message = problem; return; }
            railwayStart = RailwayStart(world, tile);
            message = $"{StartName(world, railwayStart)} kijelölve. Válassz üzemet.";
            return;
        }
        var plan = PreviewRailway(world, tile);
        if (plan == null) { message = "A nyomvonal tervezése folyamatban."; return; }
        if (plan.Problem != null) { message = plan.Problem; return; }
        scene.EditWorld(model => {
            var line = new RailwayConnection { From = plan.From, To = plan.To };
            if (railwayEdit < 0) model.Railways.Add(line);
            else model.Railways[railwayEdit] = line;
        });
        CancelRailway();
        ApplyScenario(world, $"Kisvasút #{plan.From} → #{plan.To} · {plan.Tiles.Length} csempe.");
    }

    internal void RemoveRailway(GameWorld world, int index)
    {
        CancelMapGesture();
        scene.EditWorld(model => model.Railways.RemoveAt(index));
        ApplyScenario(world, "A kisvasúti vonal törölve. A Ctrl+Z visszaállítja.");
    }

    // Sample a quadratic bend between the two tile edges. The tangent also orients the rolling stock.
    private (Vec2 Point, Vec2 Along, Vec2 Across) RailPoint(int[] tiles, int i, float t)
    {
        Vec2 p = TileCentre(tiles[i]);
        Vec2 enter = i > 0 ? p - TileCentre(tiles[i - 1]) : TileCentre(tiles[1]) - p;
        Vec2 leave = i + 1 < tiles.Length ? TileCentre(tiles[i + 1]) - p : enter;
        var tangent = Vec2.Normalize(Vec2.Lerp(enter, leave, t));
        return (p + (leave * (t * t) - enter * ((1 - t) * (1 - t))) * .5f, tangent, new(tangent.Y, -tangent.X));
    }

    private void DrawTrack(ImDrawListPtr draw, int[] tiles, uint colour)
    {
        float cell = mapGeometry.Cell;
        int steps = cell < 12 ? 2 : Math.Max(4, (int)cell / 7);
        for (int i = 0; i < tiles.Length; i++) {
            var a = RailPoint(tiles, i, 0);
            for (int j = 1; j <= steps; j++) {
                var b = RailPoint(tiles, i, j / (float)steps);
                if (cell < 12) draw.AddLine(a.Point, b.Point, colour, 2);
                else {
                    var sleeper = a.Across * (cell * .29f);
                    draw.AddLine(a.Point - sleeper, a.Point + sleeper, EditorStyle.Canvas, 3);
                    var offsetA = a.Across * (cell * .12f);
                    var offsetB = b.Across * (cell * .12f);
                    draw.AddLine(a.Point - offsetA, b.Point - offsetB, colour, 2);
                    draw.AddLine(a.Point + offsetA, b.Point + offsetB, colour, 2);
                }
                a = b;
            }
        }
    }

    private void DrawTrain(ImDrawListPtr draw, RailLine line)
    {
        float cell = mapGeometry.Cell;
        int last = line.Tiles.Length - 1;
        float progress = (float)Math.Clamp(line.Position / last, 0, 1);
        float centre = .42f + progress * (last - .84f);
        void Car(float position, bool engine) {
            int i = (int)(position + .5f);
            var (point, along, _) = RailPoint(line.Tiles, i, position + .5f - i);
            Vec2 half = along * (cell * .33f);
            draw.AddLine(point - half, point + half, EditorStyle.Canvas, cell * .48f);
            draw.AddLine(point - half, point + half, engine ? EditorStyle.Selection : EditorStyle.TextMuted, cell * .33f);
            if (engine) {
                draw.AddCircleFilled(point + half * .5f, cell * .11f, EditorStyle.Canvas);
                draw.AddLine(point - half * .75f, point - half * .2f, EditorStyle.TextBright, cell * .43f);
            } else if (line.Cargo > 0)
                GameIcons.Draw(draw, line.Supply == null ? GameIcon.Timber : GameIcon.Sawmill, point - new Vec2(cell * .33f), cell * .66f, EditorStyle.TextBright);
        }
        if (cell >= 16) { Car(centre - .40f, false); Car(centre + .40f, true); }
        else draw.AddCircleFilled(TileCentre(line.Tiles[(int)Math.Round(line.Position)]), 2.5f, EditorStyle.Selection);
    }

    private void DrawRailways(GameWorld world, ImDrawListPtr draw)
    {
        int focus = highlighted == null ? railwayEdit : scene.World.Railways.FindIndex(line => highlighted == "rail:" + line.From);
        int from = focus < 0 ? -1 : scene.World.Railways[focus].From;
        foreach (var line in world.Logistics.Railways) {
            bool lit = line.From == from;
            DrawTrack(draw, line.Tiles, lit ? EditorStyle.TextBright : EditorStyle.U(RailColour));
            DrawTrain(draw, line);
            if (!lit) continue;
            FootprintOutline(draw, line.To, EditorStyle.TextBright, 3);
            if (world.Logistics.SupplyYard(line.From) != null) FootprintOutline(draw, line.From, EditorStyle.TextBright, 3, world.Logistics.DepotAt(line.From) == null ? 2 : Depot.Side);
        }
        foreach (var stack in world.Logistics.Stacks) {
            Vec2 p = TileCentre(stack.Tile);
            float r = Math.Clamp(mapGeometry.Cell * .31f, 2, 12);
            draw.AddCircleFilled(p, r + 1, EditorStyle.Canvas);
            draw.AddCircleFilled(p, r, stack.Tile == from ? EditorStyle.TextBright : EditorStyle.U(HudTheme.Good));
            if (r >= 6) GameIcons.Draw(draw, GameIcon.Timber, p - new Vec2(r), r * 2, EditorStyle.TextBright);
        }
    }

    private void RailwayCanvas(GameWorld world, int hovered, ImDrawListPtr draw)
    {
        if (railwayStart >= 0)
            draw.AddCircleFilled(TileCentre(railwayStart), Math.Max(3, mapGeometry.Cell * .35f), EditorStyle.Selection);
        if (hovered < 0) return;
        string problem;
        if (railwayStart < 0) {
            problem = RailwayStartProblem(world, hovered);
            int start = RailwayStart(world, hovered);
            bool existing = world.Logistics.StackAt(start) != null || world.Logistics.SupplyYard(start) != null;
            ImGui.SetTooltip(problem ?? (existing ? $"{StartName(world, start)} · Kattints a kijelöléshez." : $"Új rakodó #{hovered} · Kattints a kijelöléshez."));
        } else {
            var mill = world.Logistics.MillAt(hovered);
            var plan = mill == null ? null : PreviewRailway(world, hovered);
            problem = mill == null ? "Kattints egy üzemre." : plan == null ? "Nyomvonal keresése…" : plan.Problem;
            if (problem == null) {
                DrawTrack(draw, plan.Tiles, EditorStyle.Selection);
                FootprintOutline(draw, plan.To, EditorStyle.Selection, 3);
                ImGui.SetTooltip($"{mill.Kind.Label()} · {plan.Tiles.Length} csempe\nJátékbeli építési ár {plan.Cost:N0} eFt\nKattintással ingyen felveszed a kezdőpályára.");
            } else ImGui.SetTooltip(problem);
        }
        Vec2 at = TileCentre(hovered), half = new(mapGeometry.Cell * .5f);
        draw.AddRect(at - half, at + half, EditorStyle.U(problem == null ? HudTheme.Good : HudTheme.Bad), 2, ImDrawFlags.None, 2);
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left)) RailwayClick(world, hovered);
    }

    private void RailwayPanel(GameWorld world, bool current)
    {
        if (structureTool == StructureTool.Railway) {
            if (railwayEdit >= 0) EditorStyle.Text(HudTheme.AmberAccent, $"Áthelyezés · {railwayEdit + 1}. vonal");
            if (railwayStart < 0) ImGui.TextWrapped("1. Kattints a telephelyre, egy rakodóra vagy egy üres csempére az út mellett.");
            else ImGui.TextWrapped($"2. {StartName(world, railwayStart)} · Kattints az üzemre a vonal rögzítéséhez.");
            if ((railwayStart >= 0 || railwayEdit >= 0) && ImGui.SmallButton("Mégse · Esc")) CancelRailway();
            if (current && world.Logistics.Mills.Count == 0)
                ImGui.TextWrapped("Előbb helyezz el egy ipari üzemet.");
        }
        var connections = scene.World.Railways;
        if (connections.Count == 0) return;
        EditorStyle.Section($"Kisvasút · {connections.Count} vonal");
        for (int i = 0; i < connections.Count; i++) {
            var (from, to) = (connections[i].From, connections[i].To);
            var line = current ? world.Logistics.Railways.Find(r => r.From == from) : null;
            ImGui.PushID("rail" + i);
            ImGui.BeginGroup();
            EditorStyle.Text(RailColour, $"#{from} → #{to}" + (line == null ? "" : $" · {line.Tiles.Length} csempe"));
            if (line != null)
                ImGui.TextWrapped($"{(line.Running ? "Üzemben" : "Áll")} · Rakomány {(line.Supply is { } goods ? $"{(goods == IndustrySupply.Export ? IndustryPanel.ProductName(world.Logistics.MillAt(to).Kind) : IndustryPanel.CargoName(goods))} {line.Cargo:0} egység" : HudTheme.Timber(line.Cargo))}");
            else if (current) EditorStyle.Text(HudTheme.Bad, "A vonal nem épült meg.");
            ImGui.BeginDisabled(!current);
            if (ImGui.SmallButton("Áthelyezés")) BeginRailwayEdit(i);
            ImGui.EndDisabled();
            ImGui.SameLine();
            bool remove = ImGui.SmallButton("Törlés");
            if (line != null) {
                ImGui.SameLine();
                if (ImGui.SmallButton(line.Running ? "Leállítás" : "Indítás")) world.QueueRailService(from, !line.Running);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Csak a tesztvilágban. A jelenetben a vonat álló helyzetből indul.");
            }
            ImGui.EndGroup();
            if (ImGui.IsItemHovered()) highlighted = "rail:" + from;
            ImGui.PopID();
            if (remove) { RemoveRailway(world, i); break; }
        }
    }
}
