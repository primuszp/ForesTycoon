using System;
using System.Collections.Generic;
using ImGuiNET;
using OpenTK.Mathematics;
using Vec2 = System.Numerics.Vector2;

namespace ForesTycoon;

sealed partial class Viewport
{
    private bool showParcelStems;
    private readonly List<(Vec2 Centre, ulong Id)> projectedStems = new();
    private CompartmentThinningPreview projectedPreview;
    private bool stemPointerDown;

    private ulong? PickProjectedStem(Vec2 cursor)
    {
        float distance = 81;
        ulong? hit = null;
        foreach (var (centre,id) in projectedStems) {
            float d = Vec2.DistanceSquared(cursor,centre);
            if (d < distance) { distance = d; hit = id; }
        }
        return hit;
    }

    private bool TryEditTerrainStem(Vec2 cursor, bool reset)
    {
        var selection = management.Selection;
        if (selection.Preview == null) return selection.Computing;
        if (projectedPreview == selection.Preview && PickProjectedStem(cursor) is {} id) selection.ToggleStem(id, reset);
        return true;
    }

    private void DrawParcelStemWindow()
    {
        if (management.Selection.Preview == null) { if (!management.Selection.Computing) showParcelStems = false; return; }
        float width = Math.Min(334, Width-20);
        if (!BeginGameWindow("Törzstérkép · gyérítés", ref showParcelStems, new Vec2(Width-width-18,140),width)) return;
        float mapSpace = Height - 140 - ImGui.GetTextLineHeightWithSpacing() * 10 - 30;
        management.DrawSelectedStemMap(world, Math.Clamp(mapSpace, 100, 265));
        ImGui.End();
    }

    private void CompartmentToolButton(float size)
    {
        if (HudTheme.LabeledIconButton("Erdőrészlet", GameIcon.Inspect, interaction.ActiveTool == TerrainEditTool.Compartment,
            size, "Részlet kiválasztása vagy szabad részlethatár rajzolása a terepen.")) {
            SelectTool(TerrainEditTool.Compartment); showManagement = false;
        }
    }

    private void PickCompartmentPoint(int tile, bool first)
    {
        var selection = management.Selection;
        selection.Select(world, management.SelectedTile);
        if (selection.Drawing) selection.TracePoint(world, tile, first);
        else if (first) { management.SelectTile(tile); selection.Select(world, tile); }
    }

    private bool PreviewPickedCompartment(int tile, int percent)
    {
        if (world.Logistics.CompartmentAt(tile) == null) return false;
        management.SelectTile(tile);
        management.Selection.RequestPreview(world, tile, percent);
        return true;
    }

    private bool PreviewThinGesture(int start, int end, int percent)
    {
        if (start == end && PreviewPickedCompartment(end, percent)) return true;
        management.SelectTile(-1);
        management.Selection.Select(world, -1);
        return false;
    }

    private void FocusCompartment()
    {
        var selection = management.Selection;
        var edges = selection.Drawing ? selection.DraftOutline : selection.Outline;
        if (edges.Length == 0) return;
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        foreach (var edge in edges) {
            var point = world.SelectionPoint(edge.Tile, edge.U0, edge.V0);
            min = Vector3.ComponentMin(min, point); max = Vector3.ComponentMax(max, point);
        }
        new IsometricView(rotx, roty).ProjectBounds(min, max, out var low, out var high);
        float fit = Math.Min(Width * .5f / Math.Max(1f, high.X-low.X), Height * .48f / Math.Max(1f, high.Y-low.Y));
        FocusOn((min+max)*.5f, Math.Min(fit, 70f));
    }

    private void DrawCompartmentTools()
    {
        var selection = management.Selection;
        if (selection.Drawing) {
            CompartmentPanel.DrawBoundaryTools(world, selection, management.SelectTile);
            return;
        }
        if (showTreatmentPlan && selection.PlanningPreview) {
            if (ImGui.SmallButton("Fajelölés bezárása")) selection.ClearPreview();
            if (!showParcelStems && selection.Preview != null) {
                ImGui.SameLine();
                if (ImGui.SmallButton("Törzstérkép")) showParcelStems = true;
                CompartmentPanel.DrawEditStatus(selection);
            }
            return;
        }
        if (ImGui.SmallButton("Új részlethatár")) selection.BeginBoundary();
        if (selection.Parcel == null) { ImGui.TextWrapped("Válassz részletet a terepen, vagy rajzolj új határt."); return; }
        ImGui.SameLine();
        if (ImGui.SmallButton("Határ javítása")) selection.EditBoundary(world);
        ImGui.SameLine();
        if (ImGui.SmallButton("Kezelési terv")) showTreatmentPlan = true;
        if (selection.Preview == null && !selection.Computing) {
            ImGui.SameLine();
            if (ImGui.SmallButton("Gyérítési előnézet"))
                PreviewPickedCompartment(management.SelectedTile, world.Logistics.TreatmentAt(management.SelectedTile).Percent);
        }
        DrawParcelPreviewTools();
    }

    private void DrawParcelPreviewTools()
    {
        var selection = management.Selection;
        if (selection.Computing) { ImGui.TextUnformatted("A részlet fáinak felmérése…"); return; }
        if (selection.Preview is not {} preview) {
            if (selection.Parcel is {} parcel) ImGui.TextUnformatted($"#{parcel.Number} · teljes részlet · {parcel.Tiles.Length} csempe");
            else if (interaction.ActiveTool == TerrainEditTool.ThinForest) ImGui.TextWrapped("Részletre kattintva előnézetet kapsz. Húzással téglalapot jelölhetsz ki.");
            return;
        }
        ImGui.TextUnformatted($"#{preview.Parcel.Number} · {preview.Marks.Count} jelölt fa · {preview.Survey.MarkedPercent:F1}% körlapkivétel");
        if (ImGui.SmallButton("Törzstérkép")) showParcelStems = !showParcelStems;
        ImGui.SameLine();
        if (!selection.PlanningPreview) {
            ImGui.BeginDisabled(!preview.CanIssue);
            if (ImGui.SmallButton("Kijelölés kiadása")) { world.QueuePreviewedThinning(preview); selection.ClearPreview(); }
            ImGui.EndDisabled(); ImGui.SameLine();
        }
        if (ImGui.SmallButton("Bezárás##preview")) selection.ClearPreview();
        if (selection.Preview != null) {
            ImGui.TextWrapped("Kattints egy törzsre a kivétel vagy megtartás jelöléséhez.");
            CompartmentPanel.DrawEditStatus(selection);
        }
    }

    // Projected sizes (zoom × 0.15 px) at which stem marks part from each other and gain their order number.
    private const float StemMarksSeparate = 3f, StemNumbersShown = 7f;
    private const int StemRingPoints = 14;
    private const float StemRingTiles = .09f;

    private bool ShowCompartmentSelection => management.Selection.Drawing || management.Selection.Preview != null ||
        interaction.ActiveTool is TerrainEditTool.Compartment or TerrainEditTool.ThinForest ||
        showManagement && management.Current == ManagementView.Lens.Stand;

    private void DrawCompartmentTerrain()
    {
        var selection = management.Selection;
        selection.Select(world, management.SelectedTile);
        projectedStems.Clear();
        projectedPreview = selection.Preview;
        if (!ShowCompartmentSelection) return;
        var parcel = selection.Parcel;
        var edges = selection.Drawing ? selection.DraftOutline : selection.Outline;
        if (!selection.Drawing && parcel == null) return;
        var draw = ImGui.GetBackgroundDrawList();
        var transform = modelView * projection;
        Vec2 At(int tile, float u, float v) {
            var point = world.SelectionPoint(tile,u,v);
            var clip = new Vector4(point, 1) * transform;
            return new((.5f + .5f * clip.X / clip.W) * Width, (.5f - .5f * clip.Y / clip.W) * Height);
        }
        Vec2 top = new(0, float.PositiveInfinity);
        if (selection.Drawing) return;
        foreach (var edge in edges) {
            var a = At(edge.Tile,edge.U0,edge.V0);
            if (a.X >= 0 && a.X <= Width && a.Y >= 0 && a.Y < top.Y) top = a;
        }
        if (selection.Preview is {} preview) {
            float radius = (float)zoom * .15f;
            // Far away the stem marks would merge into one smudge: the compartment label below carries the count instead.
            bool separate = radius >= StemMarksSeparate;
            int order = 0;
            Span<Vec2> ring = stackalloc Vec2[StemRingPoints];
            foreach (var stem in preview.Stems) {
                bool marked = preview.Marks.Contains(stem.Id);
                if (marked) order++;
                if (!separate) continue;
                var at = At(stem.Tile,stem.U,stem.V);
                if (at.X < -12 || at.X > Width+12 || at.Y < -12 || at.Y > Height+12) continue;
                projectedStems.Add((at, stem.Id));
                if (!marked) { CompartmentPanel.DrawTreeChoice(draw, preview, stem.Id, at, Math.Min(radius, 9)); continue; }
                // A felling mark lies on the ground around the stem foot, so it follows the slope like the boundary does.
                for (int i = 0; i < ring.Length; i++) {
                    float angle = i * MathF.Tau / ring.Length;
                    ring[i] = At(stem.Tile, stem.U + StemRingTiles * MathF.Cos(angle), stem.V + StemRingTiles * MathF.Sin(angle));
                }
                draw.AddPolyline(ref ring[0], ring.Length, 0xff293228, ImDrawFlags.Closed, 3.8f);
                draw.AddPolyline(ref ring[0], ring.Length, 0xff80d2ff, ImDrawFlags.Closed, 1.8f);
                var slash = new Vec2(.7071f, -.7071f) * Math.Min(radius, 9);
                draw.AddLine(at - slash, at + slash, 0xff80d2ff, 1.6f);
                if (radius >= StemNumbersShown) draw.AddText(at + new Vec2(radius + 2, -radius - 6), 0xff80d2ff, order.ToString());
            }
            if (!UiCapturesPointer && PickProjectedStem(ImGui.GetMousePos()) is {} hit) CompartmentPanel.StemHint(preview,hit);
        }
        if (!selection.Drawing && float.IsFinite(top.Y) && !showManagement) {
            string label = selection.Preview is {} plan ? $"#{parcel.Number} · {plan.Marks.Count} jelölt fa" : $"#{parcel.Number} · {parcel.Tiles.Length} csempe";
            var size = ImGui.CalcTextSize(label) + new Vec2(16, 8);
            var pos = new Vec2(Math.Clamp(top.X - size.X/2, 4, Math.Max(4, Width-size.X-4)), top.Y-size.Y-6);
            if (pos.Y > 0) {
                draw.AddRectFilled(pos, pos+size,0xf0253025,5);
                draw.AddText(pos+new Vec2(8,4),0xffd0e7f2,label);
            }
        }
    }
}
