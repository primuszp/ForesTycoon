using System;
using System.Linq;
using ImGuiNET;
using OpenTK.Mathematics;
using Vec2 = System.Numerics.Vector2;

namespace ForesTycoon;

sealed partial class Viewport
{
    private void ReviewCompartmentHarvest(int tile)
    {
        showManagement = false;
        SelectTool(TerrainEditTool.HarvestForest);
        interaction.ReviewHarvest(tile, tile);
    }

    private void ConfirmFieldWork()
    {
        if (interaction.Pending is not { } work) return;
        if (!interaction.ConfirmPending()) {
            ShowToast("A kijelölés megváltozott. Jelöld ki újra a területet.", HudTheme.Bad);
            return;
        }
        if (interaction.ActiveTool == TerrainEditTool.HarvestForest) forestryReleaseTile = work.End;
    }

    private void DrawWorkConfirmation()
    {
        var (start, end) = interaction.Pending.Value;
        if (interaction.ActiveTool == TerrainEditTool.Bulldoze) {
            var plan = world.PlanBulldoze(start, end, interaction.BulldozeFilter);
            PlainText.Colored(HudTheme.Bad, BulldozeSummary(plan) + " · nem vonható vissza");
            if (HudTheme.PrimaryButton("Bontás · Enter")) ConfirmFieldWork();
            ImGui.SameLine();
            if (ImGui.Button("Mégse · Esc")) interaction.CancelGesture();
            return;
        }
        bool road = interaction.ActiveTool == TerrainEditTool.RoadRemove;
        string summary = road ? $"{world.RoadPreviewCount} útcsempe" : ForestSummary(start, end);
        PlainText.Colored(HudTheme.AmberAccent, summary);
        if (ImGui.GetContentRegionAvail().X > ImGui.CalcTextSize(summary).X + 330) ImGui.SameLine(0, 24);
        if (HudTheme.PrimaryButton(road ? "Út bontása · Enter" : "Teljes kitermelés · Enter")) ConfirmFieldWork();
        ImGui.SameLine();
        if (ImGui.Button("Mégse · Esc")) interaction.CancelGesture();
    }

    private string BulldozeSummary(BulldozePlan plan)
    {
        if (plan == null || plan.Empty) return "Nincs mit lebontani";
        var parts = new System.Collections.Generic.List<string>();
        if (plan.Trees.Length > 0) parts.Add($"{plan.Trees.Length} csempe erdő ({plan.Timber:0.#} m³ sarangra)");
        if (plan.Roads.Length > 0) parts.Add($"{plan.Roads.Length} útcsempe");
        if (plan.SkidTrails.Length > 0) parts.Add($"{plan.SkidTrails.Length} nyom");
        if (plan.Stacks.Length > 0) parts.Add($"{plan.Stacks.Length} sarang" + (plan.Stored > 0 ? $" ({plan.Stored:0.#} m³ átrakva)" : ""));
        if (plan.Rails.Length > 0) parts.Add($"{plan.Rails.Length} síncsempe");
        if (plan.GameFixtures.Length > 0) parts.Add($"{plan.GameFixtures.Length} magasles vagy etető");
        if (plan.Mills.Length > 0) parts.Add($"{plan.Mills.Length} üzem a készletével");
        if (plan.Depots.Length > 0) parts.Add(plan.Depots.Length == world.Logistics.OwnDepots.Count ? "AZ UTOLSÓ TELEPHELY, minden járművével" : string.Join(", ", new[] { (Count: plan.Depots.Count(d => d.Hall == null), Name: "telephely"), (Count: plan.Depots.Count(d => d.Hall != null), Name: "parkoló") }.Where(p => p.Count > 0).Select(p => $"{p.Count} {p.Name}")));
        foreach (var office in plan.Offices) parts.Add(office.Name);
        return $"{string.Join(" · ", parts)} · {plan.Cost:N0} eFt";
    }

    private static void FieldMarker(Vec2 at, uint ink, bool first)
    {
        var draw = ImGui.GetBackgroundDrawList();
        float radius = first ? 7 : 5;
        draw.AddCircleFilled(at, radius + 1.5f, 0xff202820);
        draw.AddCircle(at, radius, ink, 20, 2);
        if (first) draw.AddCircleFilled(at, 2.5f, ink);
    }

    private Matrix4 fieldTransform;
    private Vec2 FieldPoint(int tile, float u = .5f, float v = .5f)
    {
        var clip = new Vector4(world.SelectionPoint(tile,u,v), 1) * fieldTransform;
        return new((.5f + .5f * clip.X / clip.W) * Width, (.5f - .5f * clip.Y / clip.W) * Height);
    }

    private Vec2 OutlineTop(ForestBoundary.Span[] edges)
    {
        Vec2 top = new(0, float.PositiveInfinity);
        foreach (var edge in edges) {
            var a = FieldPoint(edge.Tile,edge.U0,edge.V0);
            if (a.X >= 0 && a.X <= Width && a.Y >= 0 && a.Y < top.Y) top = a;
        }
        return top;
    }

    private (TerrainMap Map, int Start, int End, ForestCompartment Parcel) fieldScope;
    private ForestBoundary.Span[] fieldEdges = [];
    private int[] fieldTiles = [];
    private double fieldVolume, fieldMeasureTime;

    private string ForestSummary(int start, int end)
    {
        var parcel = start == end ? world.Logistics.CompartmentAt(end) : null;
        var key = parcel == null ? (world.Map, start, end, parcel) : (world.Map, -1, -1, parcel);
        if (fieldScope != key) {
            fieldScope = key;
            if (parcel != null) fieldTiles = parcel.Tiles;
            else {
                Span<int> tiles = stackalloc int[TerrainMap.MaximumAreaTiles];
                int count = world.Map.GetTileRectangle(start, end, tiles);
                fieldTiles = tiles[..count].ToArray();
            }
            fieldEdges = ForestBoundary.TileOutline(fieldTiles, world.Map.Settings.TileRows).ToArray();
            fieldMeasureTime = double.NegativeInfinity;
        }
        string name = parcel != null ? world.Logistics.CompartmentName(parcel.Number) :
            start == end ? "1 csempe" : $"Téglalap · {fieldTiles.Length} csempe";
        double area = fieldTiles.Length * world.TileArea / 10000;
        var tool = interaction.ActiveTool;
        string amount;
        if (tool is TerrainEditTool.PlantForest or TerrainEditTool.TendPlantation) {
            var cost = tool == TerrainEditTool.PlantForest ? Tune.PlantingCostPerHa : Tune.TendingCostPerHa;
            amount = $"~{world.Tuning[cost] * area:N0} eFt";
        } else {
            if (ImGui.GetTime() - fieldMeasureTime > 2) {
                fieldVolume = parcel != null ? StatsOf(parcel).Volume : CompartmentPanel.Measure(world, fieldTiles).Volume;
                fieldMeasureTime = ImGui.GetTime();
            }
            amount = $"készlet ~{HudTheme.Timber(fieldVolume)}";
        }
        return $"{name} · {area:0.##} ha · {amount}";
    }

    // What DrawFieldWork showed last frame: the compartment plates lay it on the ground in the next terrain pass.
    private bool fieldShown;
    private System.Drawing.Color fieldTint;

    // Whether the dragged trail can be built, asked once per tile and network change.
    private (TerrainMap Map, int From, int To, ulong Version) trailStroke;
    private RoadNetworkPlan.RouteProblem? trailProblem;

    private void DrawFieldWork()
    {
        fieldShown = false;
        var tool = interaction.ActiveTool;
        var pending = interaction.Pending;
        int end = pending?.End ?? world.HoveredTileId;
        if (end < 0 || pending == null && imgui.WantCaptureMouse) return;
        if (tool is TerrainEditTool.Road or TerrainEditTool.RoadRemove) {
            int from = pending?.Start ?? interaction.StrokeAnchor;
            if (from < 0) return;
            bool remove = tool == TerrainEditTool.RoadRemove;
            var colour = remove ? SelectionStyle.Clay : SelectionStyle.Sand;
            uint ink = ImGui.GetColorU32(HaulInk(colour));
            FieldMarker(FieldPoint(from), ink, true);
            if (end != from) FieldMarker(FieldPoint(end), ink, false);
            int count = world.RoadPreviewCount;
            string label;
            if (remove) label = count == 0 ? "Nincs bontható út" : $"Útbontás · {count} csempe";
            else {
                var estimate = RoadEstimate(from, end);
                label = $"{SurfaceName(interaction.RoadSurface)} · {StrokeLength(count)}";
                if (estimate.NewTiles + estimate.RebuiltTiles == 0 && estimate.InvalidTile < 0)
                    label += interaction.IsChaining && from == end ? " · Folytasd innen" : " · Már megépült";
                else {
                    label += $" · ~{estimate.Cost:N0} eFt";
                    if (estimate.RebuiltTiles > 0)
                        label += $"\n{estimate.NewTiles} új és {estimate.RebuiltTiles} átépített útcsempe";
                }
                if (estimate.Timber > 0) label += $"\n{HudTheme.Timber(estimate.Timber)} fa kerül sarangra";
                if (estimate.Opens.Tiles > 0) label += "\n" + OpeningText(estimate.Opens);
                if (estimate.InvalidTile >= 0) {
                    FieldMarker(FieldPoint(estimate.InvalidTile), ImGui.GetColorU32(HudTheme.Bad), true);
                    PlaceWorldLabel(estimate.InvalidTile, (world.Logistics.OpenLand(estimate.InvalidTile) ? "Akadály" : "Idegen föld") + " · Tab: másik kanyar", SelectionStyle.Clay, out _);
                } else if (!estimate.HasLanding) label += "\nnincs saranghely";
                else if (!world.CanAfford(estimate.Cost)) { label += "\nnincs fedezet"; colour = SelectionStyle.Clay; }
            }
            PlaceWorldLabel(end, label, colour, out _);
            return;
        }
        if (tool == TerrainEditTool.SkidTrail) {
            int from = interaction.RoadDragStartTileId;
            if (from < 0) return;
            FieldMarker(FieldPoint(from), ImGui.GetColorU32(HaulInk(SelectionStyle.Sand)), true);
            var key = (world.Map, from, end, world.Map.NavigationVersion);
            if (trailStroke != key) { trailStroke = key; trailProblem = RoadNetworkPlan.Problem(world, from, end, null); }
            if (trailProblem?.Tile is >= 0 and var blocked) FieldMarker(FieldPoint(blocked), ImGui.GetColorU32(HudTheme.Bad), true);
            PlaceWorldLabel(end, trailProblem?.Message ?? $"Közelítő nyom · {StrokeLength(world.RoadPreviewCount)}",
                trailProblem == null ? SelectionStyle.Sand : SelectionStyle.Clay, out _);
            return;
        }
        if (!WorldInteractionController.IsForestryTool(tool) || management.Selection.EditingStems) return;
        int start = pending?.Start ?? (interaction.IsForestryDragging ? interaction.ForestryDragStartTileId : end);
        string work = tool switch {
            TerrainEditTool.PlantForest => "Ültetés", TerrainEditTool.TendPlantation => "Ápolás",
            TerrainEditTool.ThinForest => "Gyérítés", _ => "Kitermelés" };
        string summary = ForestSummary(start, end);
        var tint = tool == TerrainEditTool.HarvestForest ? SelectionStyle.Clay : SelectionStyle.Sand;
        fieldShown = true; fieldTint = tint;
        int beyond = fieldTiles.Count(t => !world.Logistics.OwnLand(t));
        PlaceWorldLabel(end, $"{work} · {summary}" + (beyond == 0 ? "" : beyond == fieldTiles.Length ? "\nnem a te földed" : $"\n{beyond} csempe nem a te földed, kimarad"),
            beyond == fieldTiles.Length ? SelectionStyle.Clay : tint, out _);
    }
}
