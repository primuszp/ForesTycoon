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
        ImGui.SliderInt("Gyérítési erély", ref intensity, 1, 99, "%d%%");
        if (ImGui.SmallButton("Gyérítés kijelölése")) world.QueueCompartmentOrder(selected, CompartmentWork.Thin, intensity);
        if (ImGui.SmallButton("Véghasználat kijelölése")) world.QueueCompartmentOrder(selected, CompartmentWork.Harvest);
        ImGui.TextWrapped(world.Logistics.Status);
    }
}
