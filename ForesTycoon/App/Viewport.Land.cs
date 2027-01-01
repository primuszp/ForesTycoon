using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;

namespace ForesTycoon;

/// <summary>The land: the estate's border on the ground in ordinary play, and the view in which every parcel shows its owner and can be bought.</summary>
sealed partial class Viewport
{
    private bool showLand, landAsked;
    private int landPick = -1;
    private LandRegister landShown;
    private int[] landOwners;
    private int[][] parcelTiles;
    private ForestBoundary.Span[][] parcelEdges;
    private Terrain.CompartmentPlate landBorder;
    private readonly Dictionary<int, (double Time, CompartmentPanel.Stats Stats, double Price, string Problem)> landStats = new();

    private static readonly Color OwnLandColour = Color.FromArgb(255, 214, 92), ForSaleColour = Color.FromArgb(98, 178, 232),
        StateLandColour = Color.FromArgb(176, 180, 172), RivalLandColour = Color.FromArgb(226, 84, 66);

    // Border and parcels change only when land changes hands or another world is opened.
    private bool LandReady()
    {
        if (world.Logistics?.Land is not { } land) { showLand = false; return false; }
        if (landShown != land) {
            landShown = land; landOwners = null; landPick = -1; landStats.Clear();
            parcelTiles = [.. Enumerable.Range(0, land.Owners.Length).Select(land.Tiles)];
            parcelEdges = Array.ConvertAll(parcelTiles, tiles => CompartmentSelection.Edges(tiles, world));
        }
        if (landOwners == null || !landOwners.AsSpan().SequenceEqual(land.Owners)) {
            landOwners = (int[])land.Owners.Clone();
            int[] own = [.. Enumerable.Range(0, landOwners.Length).Where(p => landOwners[p] == 0).SelectMany(p => parcelTiles[p])];
            landBorder = new(own, CompartmentSelection.Edges(own, world), OwnLandColour, Faint: true);
            landStats.Clear();
        }
        return true;
    }

    private int HoveredParcel => UiCapturesPointer || world.HoveredTileId < 0 ? -1 : landShown.ParcelOf(world.HoveredTileId);

    /// <summary>True when the land view has the ground to itself.</summary>
    private bool AddLandPlates(List<Terrain.CompartmentPlate> plates)
    {
        if (!LandReady()) return false;
        if (!showLand) { plates.Add(landBorder); return false; }
        int hovered = HoveredParcel;
        for (int p = 0; p < parcelTiles.Length; p++) {
            int owner = landOwners[p];
            bool reachable = owner != LandRegister.State || landShown.Touches(p, 0);
            plates.Add(new(parcelTiles[p], parcelEdges[p], owner == 0 ? OwnLandColour : owner != LandRegister.State ? RivalLandColour : reachable ? ForSaleColour : StateLandColour,
                Proposed: !reachable, Lit: p == hovered || p == landPick, Filled: true));
        }
        return true;
    }

    private (CompartmentPanel.Stats Stats, double Price, string Problem) LandOf(int parcel)
    {
        if (!landStats.TryGetValue(parcel, out var known) || ImGui.GetTime() - known.Time > 1)
            landStats[parcel] = known = (ImGui.GetTime(), CompartmentPanel.Measure(world, parcelTiles[parcel]), world.LandPrice(parcel), world.LandProblem(parcel));
        return (known.Stats, known.Price, known.Problem);
    }

    private string OwnerName(int parcel) => landOwners[parcel] switch {
        0 => "A te földed", LandRegister.State => "Állami föld", var other => world.Logistics.Estates[other].Name };

    private void DrawLandWindow()
    {
        if (landAsked && !world.HasQueuedOrRunningCommands) {
            landAsked = false;
            bool bought = landPick >= 0 && world.Logistics.Land?.Owners[landPick] == 0;
            ShowToast(world.Logistics.Status, bought ? HudTheme.Good : HudTheme.Bad);
        }
        if (!showLand || !LandReady()) return;
        if (HoveredParcel is var over and >= 0 && over != landPick && interaction.ActiveTool == TerrainEditTool.Inspect) {
            var (stand, cost, _) = LandOf(over);
            PlaceWorldLabel(world.HoveredTileId, $"{OwnerName(over)} · {HudTheme.Timber(stand.Volume)}" + (landOwners[over] == LandRegister.State ? $" · {cost:N0} eFt" : ""), SelectionStyle.Sand, out _);
        }
        if (!BeginGameWindow("Birtokok", ref showLand, new Vec2(20, toolbarBottom + 10), 330)) return;
        int mine = landOwners.Count(o => o == 0);
        HudTheme.IconText(GameIcon.Land, $"Saját föld: {mine} részlet · {landBorder.Tiles.Length * world.TileArea / 10000:0.#} ha");
        Key(OwnLandColour, "saját"); ImGui.SameLine(0, 14); Key(ForSaleColour, "megvehető"); ImGui.SameLine(0, 14); Key(StateLandColour, "állami, nem határos");
        if (landOwners.Any(o => o > 0)) Key(RivalLandColour, "másik erdészeté");
        ImGui.Separator();
        if (landPick < 0) PlainText.Wrapped("Kattints egy földrészletre a terepen.");
        else {
            var (stand, price, problem) = LandOf(landPick);
            PlainText.Colored(HudTheme.AmberAccent, OwnerName(landPick));
            HudTheme.IconText(GameIcon.Timber, $"Álló fa: {HudTheme.Timber(stand.Volume)}" + (stand.Main == ForestSpecies.None ? "" : $" · {ForestSpeciesName(stand.Main)}, {stand.Age:F0} év"));
            HudTheme.IconText(GameIcon.Calendar, $"Terület: {stand.Hectares:0.##} ha");
            if (landOwners[landPick] == LandRegister.State) {
                ImGui.TextUnformatted($"Ár: {price:N0} eFt");
                if (ImGui.IsItemHovered()) PlainText.Tooltip("A rajta álló fa értéke nyers rönkként, legalább 500 eFt. A fa a tiéd lesz.");
                ImGui.BeginDisabled(problem != null || landAsked);
                if (HudTheme.PrimaryButton("Megveszem")) { world.QueueBuyLand(landPick); landAsked = true; }
                ImGui.EndDisabled();
                if (problem != null) PlainText.Wrapped(problem);
            } else if (landOwners[landPick] == 0) PlainText.Wrapped("Itt fakitermelés, ültetés és építés is lehet.");
            else PlainText.Wrapped(problem);
        }
        ImGui.Separator();
        PlainText.Wrapped("Állami földre út, közelítőnyom és rakodó építhető.");
        ImGui.End();

        static void Key(Color colour, string text)
        {
            var at = ImGui.GetCursorScreenPos(); float line = ImGui.GetTextLineHeight();
            ImGui.GetWindowDrawList().AddRectFilled(at + new Vec2(0, 3), at + new Vec2(12, line - 1), 0xff000000u | (uint)colour.B << 16 | (uint)colour.G << 8 | colour.R, 2);
            ImGui.Dummy(new Vec2(14, line)); ImGui.SameLine(0, 3);
            ImGui.TextUnformatted(text);
        }
    }
}
