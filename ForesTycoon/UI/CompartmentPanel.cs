using System;
using System.Collections.Generic;
using System.Drawing;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
using Vec4 = System.Numerics.Vector4;

namespace ForesTycoon;

internal sealed class CompartmentPanel
{
    private readonly List<int> corners = new();
    private bool drawing;
    private int intensity = 30;
    private bool continuous, conversion;
    private ForestCompartment editing;
    private StandTreatment loadedPlan;
    private int previewTile = -1;
    private (Vec2 Position, float Diameter, bool Marked)[] preview = Array.Empty<(Vec2, float, bool)>();
    private string previewSummary;
    private ForestSpecies species = ForestSpecies.Oak;
    private TerrainMap map;
    private ForestCompartment sampled;
    private ulong revision;
    private long sampleTime;
    private readonly int[] phases = new int[6];
    private int browsedTrees;
    private double browsedMetres;
    private ForestCompartment measured;
    private ulong surfaceVersion;
    private double perimeter;
    private string error;
    private static readonly Color[] colours = {
        Color.FromArgb(219, 120, 91), Color.FromArgb(243, 196, 76), Color.FromArgb(147, 198, 104),
        Color.FromArgb(101, 181, 189), Color.FromArgb(197, 153, 210)
    };
    internal static Color Colour(int number) => colours[(number - 1) % colours.Length];

    internal void MapOverlay(GameWorld world, Vec2 origin, float cell, int rows, int hovered)
    {
        if (map != world.Map) { map = world.Map; corners.Clear(); drawing = false; error = null; }
        var draw = ImGui.GetWindowDrawList();
        Vec2 At(int id) => origin + new Vec2(id / rows + .5f, id % rows + .5f) * cell;
        foreach (var parcel in world.Logistics.Compartments) {
            var c = Colour(parcel.Number);
            uint tint = ImGui.ColorConvertFloat4ToU32(new Vec4(c.R / 255f, c.G / 255f, c.B / 255f, 1));
            foreach (var line in parcel.Outline) {
                Vec2 tile = origin + new Vec2(line.Tile / rows, line.Tile % rows) * cell;
                draw.AddLine(tile + new Vec2(line.U0, line.V0) * cell, tile + new Vec2(line.U1, line.V1) * cell, tint, 2);
            }
        }
        if (!drawing) return;
        if (hovered >= 0 && ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !corners.Contains(hovered)) {
            corners.Add(hovered); error = null;
        }
        for (int i = 0; i < corners.Count; i++) {
            draw.AddCircleFilled(At(corners[i]), 3, 0xff80e4ff);
            if (i > 0) draw.AddLine(At(corners[i - 1]), At(corners[i]), 0xff80e4ff, 2);
        }
        if (hovered >= 0 && corners.Count != 0) draw.AddLine(At(corners[^1]), At(hovered), 0xff80e4ff);
    }

    internal void Draw(GameWorld world, int selected, Action<int[]> define)
    {
        ImGui.SeparatorText("Erdőrészlet");
        if (!drawing) {
            if (ImGui.SmallButton("Új részlethatár")) { corners.Clear(); drawing = true; error = null; }
        } else {
            ImGui.TextWrapped($"Határpontok · {corners.Count}. Kattints sorban a térképre.");
            if (ImGui.SmallButton("Határ bezárása")) {
                var points = corners.ToArray();
                if (!ForestBoundary.TryFill(points, world.Map.Settings.TileColumns, world.Map.Settings.TileRows, out var tiles))
                    error = "Legalább három pontból álló, önmetszés nélküli határt adj meg.";
                else if (Array.Exists(tiles, tile => world.Logistics.CompartmentAt(tile) != null))
                    error = "A határ átfed egy meglévő részlettel.";
                else { define(points); drawing = false; corners.Clear(); error = null; }
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("Vissza") && corners.Count > 0) corners.RemoveAt(corners.Count - 1);
            ImGui.SameLine();
            if (ImGui.SmallButton("Mégse")) { drawing = false; corners.Clear(); error = null; }
            if (error != null) ImGui.TextWrapped(error);
        }
        var parcel = world.Logistics.CompartmentAt(selected);
        if (parcel == null || drawing) return;
        double hectares = parcel.Tiles.Length * world.TileArea / 10000;
        if (sampled != parcel || revision != world.ForestRevision && Environment.TickCount64 - sampleTime >= 500 ||
            Environment.TickCount64 - sampleTime >= 2000) {
            sampled = parcel; revision = world.ForestRevision; sampleTime = Environment.TickCount64;
            Array.Clear(phases);
            browsedTrees = 0; browsedMetres = 0;
            foreach (int tile in parcel.Tiles) {
                if (!world.Forest.TryGetPresentedPatch(tile, out var patch)) continue;
                for (int i = 0; i < patch.Count; i++) {
                    var tree = patch.Trees[i];
                    if (tree.BrowsedHeight > 0) { browsedTrees++; browsedMetres += tree.BrowsedHeight; }
                    phases[(int)TreeLifePhases.Of(tree.Species, tree.Age(world.Forest.ForestYear))]++;
                }
            }
        }
        int total = 0;
        foreach (int n in phases) total += n;
        ImGui.TextWrapped($"#{parcel.Number} · {hectares:F2} ha · {total} élő egyed · {total / hectares:F0} db/ha");
        ImGui.TextWrapped($"Csemete {phases[0]} · suháng {phases[1]} · fiatal {phases[2]} · érett {phases[3]} · idős {phases[4]} · hanyatló {phases[5]}");
        ImGui.TextWrapped($"Vadkár · {browsedTrees} érintett élő fa · összesen {browsedMetres:F2} m lerágott vezérhajtás");
        foreach (var site in world.Logistics.Sites)
            if (site.CompartmentNumber == parcel.Number)
                ImGui.TextUnformatted($"Kitermelési becslés {site.InitialVolume:F2} m³ · ténylegesen felvett {site.ExtractedVolume:F2} m³");
        if (measured != parcel || surfaceVersion != world.Map.SurfaceVersion) {
            measured = parcel;
            surfaceVersion = world.Map.SurfaceVersion;
            perimeter = world.Logistics.FenceLength(parcel);
        }
        if (world.Logistics.FencedCompartments.Contains(parcel.Number)) {
            double damage = world.Logistics.FenceDamage(parcel.Number);
            ImGui.TextUnformatted($"Vadkerítés állapota · {1 - damage:P1}");
            bool scheduled = world.Logistics.MaintainedFences.Contains(parcel.Number);
            if (ImGui.Checkbox("Negyedéves kerítéskarbantartás", ref scheduled))
                world.QueueCompartmentOrder(selected, CompartmentWork.SetFenceMaintenance, scheduled ? 1 : 0);
            ImGui.BeginDisabled(damage <= 0);
            if (ImGui.Button($"Vadkerítés javítása · {world.Logistics.FenceRepairPrice(parcel.Number, perimeter):F1} eFt###fence-repair"))
                world.QueueCompartmentOrder(selected, CompartmentWork.RepairFence);
            ImGui.EndDisabled();
        } else {
            double metres = perimeter;
            double price = metres * world.Logistics.Gameplay.Evaluate("forest.fenceUnitCost");
            if (ImGui.Button($"Vadkerítés építése · {metres:F1} m · {price:F1} eFt"))
                world.QueueCompartmentOrder(selected, CompartmentWork.BuildFence);
        }
        if (ImGui.BeginCombo("Telepítendő faj", ForestSpeciesTraits.For(species).Name)) {
            foreach (var s in ForestSpeciesTraits.Playable)
                if (ImGui.Selectable(ForestSpeciesTraits.For(s).Name, s == species)) species = s;
            ImGui.EndCombo();
        }
        ImGui.TextWrapped($"Telepítés {world.Tuning[Tune.PlantingCostPerHa]:N0} eFt/ha · ápolás {world.Tuning[Tune.TendingCostPerHa]:N0} eFt/ha");
        if (ImGui.SmallButton("Telepítés")) world.QueueCompartmentOrder(selected, CompartmentWork.Plant, (int)species);
        ImGui.SameLine();
        if (ImGui.SmallButton("Ápolás")) world.QueueCompartmentOrder(selected, CompartmentWork.Tend);
        var plan = world.Logistics.TreatmentAt(selected);
        if (editing != parcel || loadedPlan != plan) {
            editing = parcel;
            loadedPlan = plan;
            intensity = plan.Percent;
            continuous = plan.ContinuousCover;
            conversion = plan.Conversion;
            previewTile = -1;
        }
        ImGui.SeparatorText("Részlet kezelési terve");
        if (ImGui.RadioButton("Vágásos", !continuous)) { continuous = false; conversion = false; }
        ImGui.SameLine();
        if (ImGui.RadioButton("Átmeneti", conversion)) { continuous = true; conversion = true; }
        ImGui.SameLine();
        if (ImGui.RadioButton("Örökerdő", continuous && !conversion)) { continuous = true; conversion = false; }
        ImGui.SliderInt("Tervezett körlapkivétel", ref intensity, 1, 99, "%d%%");
        if (conversion) ImGui.TextWrapped("Átalakítás · a kisebb vágható törzsek kivétele a vastagabb fák koronájának ad helyet.");
        else if (continuous)
            ImGui.TextWrapped($"Szálankénti kivétel · projektkorlát {world.Logistics.Gameplay.Evaluate("forest.selectionLimit"):0.#}%. A jelölés a vastagabb vágható fákkal kezdődik.");
        bool modified = conversion != plan.Conversion || continuous != plan.ContinuousCover || intensity != plan.Percent;
        if (modified) {
            previewTile = -1;
            if (ImGui.SmallButton("Kezelési terv mentése"))
                world.QueueCompartmentOrder(selected, conversion ? CompartmentWork.PlanConversion : continuous ? CompartmentWork.PlanContinuousCover : CompartmentWork.PlanRotation, intensity);
        }
        ImGui.BeginDisabled(modified);
        ImGui.BeginDisabled(world.BoundaryPending);
        if (ImGui.SmallButton("Törzstérkép a kiválasztott csempéről")) {
            var trial = world.Logistics.PreviewThinning(selected, plan.Percent);
            previewTile = selected;
            previewSummary = trial.Occupied ? "Már kijelölt munkaterület." :
                $"#{selected} · {world.Forest.ForestYear:F2}. év · {trial.Marks.Count} kiválasztott fa";
            if (world.Forest.IndividualTrees.TryGet(selected, out var patch)) {
                preview = new (Vec2, float, bool)[patch.Count];
                for (int i = 0; i < patch.Count; i++) {
                    var tree = patch.Trees[i];
                    preview[i] = (new Vec2(tree.U, tree.V), tree.At(world.Forest.ForestYear).Diameter, trial.Marks.Contains(tree.Id));
                }
            } else preview = Array.Empty<(Vec2, float, bool)>();
        }
        ImGui.EndDisabled();
        if (previewTile == selected) DrawStemMap();
        double nextYear = world.Logistics.NextSelection(parcel);
        bool resting = plan.ContinuousCover && world.Forest.ForestYear < nextYear;
        if (resting) ImGui.TextUnformatted($"A következő visszatérés a {nextYear:F1}. erdőévben esedékes.");
        ImGui.BeginDisabled(resting);
        if (ImGui.SmallButton(plan.Conversion ? "Átalakító beavatkozás kijelölése" : plan.ContinuousCover ? "Szálalás kijelölése" : "Gyérítés kijelölése")) {
            world.QueueCompartmentOrder(selected, CompartmentWork.ApplyTreatment);
            previewTile = -1;
        }
        ImGui.EndDisabled();
        if (!plan.ContinuousCover && ImGui.SmallButton("Véghasználat kijelölése"))
            world.QueueCompartmentOrder(selected, CompartmentWork.Harvest);
        ImGui.EndDisabled();
        ImGui.TextWrapped(world.Logistics.Status);
    }

    private void DrawStemMap()
    {
        ImGui.TextWrapped(previewSummary);
        float size = Math.Clamp(ImGui.GetContentRegionAvail().X, 1, 190);
        var origin = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vec2(size));
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(origin, origin + new Vec2(size), 0xff283629);
        draw.PushClipRect(origin, origin + new Vec2(size), true);
        foreach (var stem in preview) {
            var at = origin + stem.Position * size;
            float radius = Math.Clamp(2 + stem.Diameter * 8, 2, 8);
            draw.AddCircleFilled(at, radius, 0xff97bb8b);
            if (stem.Marked) {
                draw.AddCircle(at, radius + 2, 0xff53cbff, 16, 2);
                draw.AddLine(at - new Vec2(radius), at + new Vec2(radius), 0xff53cbff, 2);
            }
        }
        draw.PopClipRect();
        ImGui.TextWrapped("Zöld pont · meghagyott fa. Áthúzott arany kör · kivétel. A pontméret a törzsátmérőt jelzi.");
    }
}
