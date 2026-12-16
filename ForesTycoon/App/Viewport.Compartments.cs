using System;
using System.Collections.Generic;
using System.Drawing;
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
    private bool showCompartmentRegister;
    private readonly Dictionary<ForestCompartment, CompartmentPanel.Stats> compartmentStats = new();
    private double compartmentStatsTime = double.NegativeInfinity;
    private ForestCompartment renameParcel;
    private string renameDraft = "";
    private Vec2 orderPlateSize = new(536, 154);

    private CompartmentPanel.Stats StatsOf(ForestCompartment parcel)
    {
        // Stand totals change with growth and felling only; every two seconds is fresh enough for a register.
        if (ImGui.GetTime() - compartmentStatsTime > 2) { compartmentStats.Clear(); compartmentStatsTime = ImGui.GetTime(); }
        if (!compartmentStats.TryGetValue(parcel, out var stats)) compartmentStats[parcel] = stats = CompartmentPanel.Measure(world, parcel.Tiles);
        return stats;
    }

    private static int LabelTile(ForestCompartment parcel) => parcel.Tiles[parcel.Tiles.Length / 2];

    private void SelectCompartment(ForestCompartment parcel)
    {
        SelectTool(TerrainEditTool.Compartment);
        management.SelectTile(LabelTile(parcel));
        management.Selection.Select(world, LabelTile(parcel));
        FocusCompartment();
    }

    /// <summary>Orders for the whole selected compartment, on a plate under its name on the terrain.</summary>
    private void DrawCompartmentOrders(ForestCompartment parcel, RectangleF label)
    {
        var log = world.Logistics;
        int tile = LabelTile(parcel);
        var stats = StatsOf(parcel);
        ImGui.SetNextWindowPos(new Vec2(label.Left, label.Top));
        ImGui.SetNextWindowBgAlpha(.92f);
        if (!ImGui.Begin("##compartment-orders", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize |
            ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav)) { ImGui.End(); return; }
        if (renameParcel != parcel) { renameParcel = parcel; renameDraft = log.CompartmentName(parcel.Number); }
        const float buttonWidth = 121;
        bool ActionButton(string name, GameIcon icon, string hint, bool enabled = true, bool active = false) =>
            HudTheme.LabeledIconButton(name, icon, active, 30, hint, enabled, buttonWidth);
        ImGui.SetNextItemWidth(buttonWidth * 4 + ImGui.GetStyle().ItemSpacing.X * 3);
        ImGui.InputTextWithHint("##compartment-name", "Részlet neve", ref renameDraft, ForestryLogistics.NameLength);
        if (ImGui.IsItemDeactivatedAfterEdit()) world.QueueCompartmentRename(parcel, renameDraft);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Átnevezés: írd át, majd Enter.");

        void Order(CompartmentWork work, int option = 0) { world.QueueCompartmentOrder(tile, work, option); Confirm(tile); }
        var species = interaction.PlantingSpecies;
        var plan = log.TreatmentAt(tile);
        bool guided = world.Tuning[Tune.ForestWorkReach] > 0;
        var seasons = guided ? ForestYearSurvey.Seasons(world) : default;
        string Closed(WorkSeason season) => !guided || season.Open ? null :
            season.NextMonth > 0 ? $"Idényen kívül · következő nyitás {MonthNames[season.NextMonth - 1]}" : "A munka ebben a naptárban zárva.";
        string plant = Closed(seasons.Plant), tend = Closed(seasons.Care), thin = Closed(seasons.Thin), fell = Closed(seasons.Fell);
        if (ActionButton("Ültetés", SpeciesIcon(species), plant ?? $"{Capitalize(ForestSpeciesName(species))} az egész részletre · ~{world.Tuning[Tune.PlantingCostPerHa] * stats.Hectares:N0} eFt\nJobb klikk: fafaj", enabled: plant == null))
            Order(CompartmentWork.Plant, (int)species);
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) ImGui.OpenPopup("cp-species");
        if (ImGui.BeginPopup("cp-species")) {
            foreach (var s in ForestSpeciesTraits.Playable)
                if (ImGui.Selectable(Capitalize(ForestSpeciesName(s)), s == species)) interaction.PlantingSpecies = s;
            ImGui.EndPopup();
        }
        ImGui.SameLine();
        if (ActionButton("Ápolás", GameIcon.Tend, tend ?? $"Csemeték szabadítása · ~{world.Tuning[Tune.TendingCostPerHa] * stats.Hectares:N0} eFt", enabled: tend == null)) Order(CompartmentWork.Tend);
        ImGui.SameLine();
        bool resting = plan.ContinuousCover && world.Forest.ForestYear < log.NextSelection(parcel);
        if (ActionButton(plan.Conversion ? "Átalakítás" : plan.ContinuousCover ? "Szálalás" : "Gyérítés", GameIcon.Thin,
            resting ? $"Visszatérés a {log.NextSelection(parcel):F1}. erdőévben" : thin ?? $"{plan.Percent}% körlap · előbb törzsenként megmutatja", enabled: !resting && thin == null))
            PreviewPickedCompartment(tile, plan.Percent);
        ImGui.SameLine();
        if (ActionButton("Kitermelés", GameIcon.Harvest,
            plan.ContinuousCover ? "Örökerdőben nincs tarvágás" : fell ?? $"Teljes kitermelés előnézete · ~{HudTheme.Timber(stats.Volume)}",
            enabled: !plan.ContinuousCover && fell == null)) ReviewCompartmentHarvest(tile);
        bool fenced = log.FencedCompartments.Contains(parcel.Number);
        double damage = fenced ? log.FenceDamage(parcel.Number) : 0, metres = log.FenceLength(parcel);
        if (ActionButton(fenced ? "Javítás" : "Vadkerítés", GameIcon.Deer,
            fenced ? damage > 0 ? $"Állapot {1 - damage:P0} · javítás ~{log.FenceRepairPrice(parcel.Number, metres):N1} eFt" : "Ép kerítés"
                   : $"{metres:N0} m · ~{metres * log.Gameplay.Evaluate("forest.fenceUnitCost"):N0} eFt", enabled: !fenced || damage > 0, active: fenced))
            Order(fenced ? CompartmentWork.RepairFence : CompartmentWork.BuildFence);
        ImGui.SameLine();
        if (ActionButton("Kezelési terv", GameIcon.Calendar, "Évekre ütemezett beavatkozások", active: showTreatmentPlan))
            showTreatmentPlan = !showTreatmentPlan;
        ImGui.SameLine();
        if (ActionButton("Határ", GameIcon.Inspect, "Húzd a sarokpontokat a terepen"))
            management.Selection.EditBoundary(world);
        ImGui.SameLine();
        if (ActionButton("Részletlista", GameIcon.Forestry, "Minden részlet adatai egy táblában", active: showCompartmentRegister))
            showCompartmentRegister = !showCompartmentRegister;
        CompartmentReadout(stats, fenced);
        orderPlateSize = ImGui.GetWindowSize();
        ImGui.End();
    }

    private void CompartmentReadout(CompartmentPanel.Stats stats, bool fenced)
    {
        HudTheme.IconText(GameIcon.Calendar, $"{stats.Hectares:0.##} ha");
        ImGui.SameLine();
        HudTheme.IconText(GameIcon.Timber, HudTheme.Timber(stats.Volume));
        if (stats.Main != ForestSpecies.None) {
            ImGui.SameLine();
            HudTheme.IconText(SpeciesIcon(stats.Main), $"{stats.Age:F0} év");
        }
        if (fenced) { ImGui.SameLine(); HudTheme.IconText(GameIcon.Deer, "kerítve", HudTheme.Good); }
    }

    private void DrawCompartmentRegister()
    {
        if (!showCompartmentRegister) return;
        if (!BeginGameWindow("Erdőrészletek", ref showCompartmentRegister, new Vec2(18, 140), Math.Min(600, Width - 36))) return;
        var log = world.Logistics;
        if (log.Compartments.Count == 0) {
            HudTheme.IconText(GameIcon.Inspect, "Gondoz · Erdőrészlet · Új határ", HudTheme.AmberAccent);
            ImGui.End(); return;
        }
        double most = 1;
        foreach (var parcel in log.Compartments) most = Math.Max(most, StatsOf(parcel).Volume);
        var sum = new CompartmentPanel.Stats();
        if (ImGui.BeginTable("compartment-register", 6, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.BordersInnerH)) {
            ImGui.TableSetupColumn("Részlet", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("ha"); ImGui.TableSetupColumn("Állomány"); ImGui.TableSetupColumn("Fakészlet");
            ImGui.TableSetupColumn("Mód"); ImGui.TableSetupColumn("Következő");
            ImGui.TableHeadersRow();
            foreach (var parcel in log.Compartments) {
                var stats = StatsOf(parcel);
                sum = new(sum.Hectares + stats.Hectares, sum.Trees + stats.Trees, sum.Volume + stats.Volume, 0, ForestSpecies.None);
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                var c = CompartmentPanel.Colour(parcel.Number);
                var at = ImGui.GetCursorScreenPos();
                ImGui.GetWindowDrawList().AddRectFilled(at + new Vec2(0, 3), at + new Vec2(4, ImGui.GetTextLineHeight() + 1), 0xff000000u | (uint)c.B << 16 | (uint)c.G << 8 | c.R, 2);
                ImGui.SetCursorScreenPos(at + new Vec2(9, 0));
                if (ImGui.Selectable(log.CompartmentName(parcel.Number) + "##reg" + parcel.Number, management.Selection.Parcel == parcel, ImGuiSelectableFlags.SpanAllColumns))
                    SelectCompartment(parcel);
                ImGui.TableNextColumn(); ImGui.TextUnformatted($"{stats.Hectares:0.##}");
                ImGui.TableNextColumn();
                if (stats.Main == ForestSpecies.None) ImGui.TextDisabled("üres");
                else HudTheme.IconText(SpeciesIcon(stats.Main), $"{stats.Age:F0} év");
                ImGui.TableNextColumn();
                ImGui.ProgressBar((float)(stats.Volume / most), new Vec2(96, ImGui.GetTextLineHeight()), HudTheme.Timber(stats.Volume));
                ImGui.TableNextColumn();
                var treatment = log.Treatments.GetValueOrDefault(parcel.Number, StandTreatment.Default);
                ImGui.TextUnformatted(treatment.Conversion ? "átmeneti" : treatment.ContinuousCover ? "örökerdő" : "vágásos");
                if (log.FencedCompartments.Contains(parcel.Number)) { ImGui.SameLine(); GameIconInline(GameIcon.Deer); }
                ImGui.TableNextColumn();
                if (log.Plans.TryGetValue(parcel.Number, out var plan) && plan.Issued < plan.Steps.Length) {
                    var step = plan.Steps[plan.Issued];
                    double due = plan.StartYear + step.Year;
                    var colour = world.Forest.ForestYear >= due ? HudTheme.Good : HudTheme.Muted;
                    ImGui.TextColored(colour, $"{WorkName(step.Work)} · {due:F0}.");
                } else ImGui.TextDisabled("—");
            }
            ImGui.EndTable();
        }
        ImGui.Separator();
        HudTheme.IconText(GameIcon.Forestry, $"{log.Compartments.Count} részlet · {sum.Hectares:0.##} ha · {HudTheme.Timber(sum.Volume)}");
        ImGui.End();
    }

    private static void GameIconInline(GameIcon icon)
    {
        float size = ImGui.GetTextLineHeight();
        GameIcons.Draw(ImGui.GetWindowDrawList(), icon, ImGui.GetCursorScreenPos(), size, GameIcons.Color(HudTheme.Parchment));
        ImGui.Dummy(new Vec2(size, size));
    }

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
        FocusBounds(min, max, Width * .5f, Height * .48f, 70);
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
        if (HudTheme.LabeledIconButton("Új határ", GameIcon.Inspect, false, 26f, "Kattints sorban a sarokpontokra a terepen, vagy húzz szabadkézi vonalat."))
            selection.BeginBoundary();
        ImGui.SameLine();
        if (HudTheme.LabeledIconButton("Nyilvántartás", GameIcon.Forestry, showCompartmentRegister, 26f, "Minden részlet adatai egy táblában."))
            showCompartmentRegister = !showCompartmentRegister;
        if (selection.Parcel == null) { ImGui.SameLine(); ImGui.TextDisabled("Kattints egy részletre a terepen."); DrawSuggestionTools(); return; }
        if (selection.Preview != null || selection.Computing) DrawParcelPreviewTools();
        DrawSuggestionTools();
    }

    private void DrawParcelPreviewTools()
    {
        var selection = management.Selection;
        if (selection.Computing) { ImGui.TextUnformatted("A részlet fáinak felmérése…"); return; }
        if (selection.Preview is not {} preview) {
            if (selection.Parcel is {} parcel) HudTheme.IconText(GameIcon.Inspect, world.Logistics.CompartmentName(parcel.Number));
            return;
        }
        ImGui.TextUnformatted($"{world.Logistics.CompartmentName(preview.Parcel.Number)} · {preview.Marks.Count} jelölt fa · {preview.Survey.MarkedPercent:F1}% körlapkivétel");
        if (ImGui.SmallButton("Törzstérkép")) showParcelStems = !showParcelStems;
        ImGui.SameLine();
        if (!selection.PlanningPreview) {
            ImGui.BeginDisabled(!preview.CanIssue);
            if (ImGui.SmallButton("Kijelölés kiadása")) { world.QueuePreviewedThinning(preview); selection.ClearPreview(); }
            ImGui.EndDisabled(); ImGui.SameLine();
        }
        if (ImGui.SmallButton("Bezárás##preview")) selection.ClearPreview();
        if (selection.Preview != null) {
            ImGui.TextDisabled("Törzsre kattintás: átjelölés");
            CompartmentPanel.DrawEditStatus(selection);
        }
    }

    // Projected sizes (zoom × 0.15 px) at which stem marks part from each other and gain their order number.
    private const float StemMarksSeparate = 3f, StemNumbersShown = 7f;
    private const int StemRingPoints = 14;
    private const float StemRingTiles = .09f;

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ForestCompartment, ForestBoundary.Span[]> plateEdges = new();

    // Compartments show on the ground whenever the forest is the subject: with the forestry tools and while looking.
    private bool ShowCompartmentPlates => ShowCompartmentSelection || interaction.ActiveTool == TerrainEditTool.Inspect && !showManagement;

    private void UpdateCompartmentPlates(ForestCompartment selected)
    {
        var plates = world.CompartmentPlates;
        if (plates == null) return;
        plates.Clear();
        if (!ShowCompartmentPlates || world.Logistics == null) return;
        int rows = world.Map.Settings.TileRows;
        foreach (var parcel in world.Logistics.Compartments) {
            if (parcel == selected) continue;
            var edges = plateEdges.GetValue(parcel, p => System.Linq.Enumerable.ToArray(ForestBoundary.SelectionOutline(p.Tiles, rows)));
            plates.Add(new(parcel.Tiles, edges, CompartmentPanel.Colour(parcel.Number)));
        }
    }

    private bool ShowCompartmentSelection => management.Selection.Drawing || management.Selection.Preview != null ||
        interaction.ActiveTool is TerrainEditTool.Compartment or TerrainEditTool.ThinForest or TerrainEditTool.PlantForest
            or TerrainEditTool.TendPlantation or TerrainEditTool.HarvestForest ||
        showManagement && management.Current == ManagementView.Lens.Stand;

    private void DrawCompartmentTerrain()
    {
        var selection = management.Selection;
        selection.Select(world, management.SelectedTile);
        projectedStems.Clear();
        projectedPreview = selection.Preview;
        if (!ShowCompartmentSelection) return;
        if (!selection.Drawing) DrawSuggestionOutlines();
        var parcel = selection.Parcel;
        var edges = selection.Drawing ? selection.DraftOutline : selection.Outline;
        if (!selection.Drawing && !selection.EditingStems && !showManagement && WorldInteractionController.IsForestryTool(interaction.ActiveTool)) {
            DrawCompartmentNames(fieldScope.Parcel);
            return;
        }
        if (!selection.Drawing && parcel == null) { DrawCompartmentNames(null); return; }
        var draw = ImGui.GetBackgroundDrawList();
        uint ink = ImGui.GetColorU32(selection.Error == null ? HudTheme.AmberAccent : HudTheme.Bad);
        if (selection.Drawing) {
            var corners = selection.Corners;
            if (corners.Count == 0) return;
            if (!selection.BoundaryClosed || selection.Error != null) {
                for (int i = 1; i < corners.Count; i++)
                    FieldLine(FieldPoint(corners[i-1]),FieldPoint(corners[i]),ink);
                if (selection.Error != null) FieldLine(FieldPoint(corners[^1]),FieldPoint(corners[0]),ink);
            }
            for (int i = 0; i < corners.Count; i++) FieldMarker(FieldPoint(corners[i]),ink,i == 0);
            int count = selection.DraftTiles?.Count ?? 0;
            string area = count == 0 ? $"{corners.Count} pont" : $"{count} csempe · {count * world.TileArea / 10000:0.##} ha";
            string hint = selection.BoundaryClosed ? "Húzd a sarkokat · Enter ment" :
                corners.Count >= 3 ? "Kattints a kezdőpontra" : "Jelöld a következő sarkot";
            PlaceWorldLabel(corners[^1], selection.Error ?? $"{area} · {hint}",
                selection.Error == null ? SelectionStyle.Sand : SelectionStyle.Clay, out _);
            return;
        }
        // The boundary itself lies on the ground (Terrain.DrawParcelGround); here only its top carries the label.
        var top = OutlineTop(edges);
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
                var at = FieldPoint(stem.Tile,stem.U,stem.V);
                if (at.X < -12 || at.X > Width+12 || at.Y < -12 || at.Y > Height+12) continue;
                projectedStems.Add((at, stem.Id));
                if (!marked) { CompartmentPanel.DrawTreeChoice(draw, preview, stem.Id, at, Math.Min(radius, 9)); continue; }
                // A felling mark lies on the ground around the stem foot, so it follows the slope like the boundary does.
                for (int i = 0; i < ring.Length; i++) {
                    float angle = i * MathF.Tau / ring.Length;
                    ring[i] = FieldPoint(stem.Tile, stem.U + StemRingTiles * MathF.Cos(angle), stem.V + StemRingTiles * MathF.Sin(angle));
                }
                draw.AddPolyline(ref ring[0], ring.Length, 0xff293228, ImDrawFlags.Closed, 3.8f);
                draw.AddPolyline(ref ring[0], ring.Length, 0xff80d2ff, ImDrawFlags.Closed, 1.8f);
                var slash = new Vec2(.7071f, -.7071f) * Math.Min(radius, 9);
                draw.AddLine(at - slash, at + slash, 0xff80d2ff, 1.6f);
                if (radius >= StemNumbersShown) draw.AddText(at + new Vec2(radius + 2, -radius - 6), 0xff80d2ff, order.ToString());
            }
            if (!UiCapturesPointer && PickProjectedStem(ImGui.GetMousePos()) is {} hit) CompartmentPanel.StemHint(preview,hit);
        }
        if (!showManagement) {
            string name = world.Logistics.CompartmentName(parcel.Number);
            string label = selection.Preview is {} plan ? $"{name} · {plan.Marks.Count} jelölt fa" : name;
            // With the compartment tool the order plate itself is the label: name field, orders and figures in one box.
            if (selection.Preview == null && !selection.Computing && interaction.ActiveTool == TerrainEditTool.Compartment) {
                if (PlaceScreenBox(top, orderPlateSize, ink, out var bounds) ||
                    PlaceScreenBox(FieldPoint(LabelTile(parcel)), orderPlateSize, ink, out bounds))
                    DrawCompartmentOrders(parcel, bounds);
            } else PlaceScreenLabel(top, label, SelectionStyle.Sand, out _);
        }
        DrawCompartmentNames(parcel);
    }

    // Every other compartment carries its name in its own colour, so the terrain reads like a forest map.
    private void DrawCompartmentNames(ForestCompartment selected)
    {
        if (showManagement || management.Selection.Drawing) return;
        foreach (var parcel in world.Logistics.Compartments)
            if (parcel != selected)
                PlaceWorldLabel(LabelTile(parcel), world.Logistics.CompartmentName(parcel.Number), CompartmentPanel.Colour(parcel.Number), out _);
    }
}
