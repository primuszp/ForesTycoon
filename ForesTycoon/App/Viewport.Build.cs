using System;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;
using NVec2 = System.Numerics.Vector2;
using NVec4 = System.Numerics.Vector4;

namespace ForesTycoon;

// The building tools on four tabs. Buildings stand on picture cards with their price, or with what opens them.
sealed partial class Viewport
{
    private enum BuildTab { Roads, Yard, Plants, Terrain }
    private BuildTab buildTab;
    private TerrainEditTool buildTabTool;

    private static BuildTab TabOf(TerrainEditTool tool) => tool switch {
        TerrainEditTool.PlaceDepot or TerrainEditTool.PlaceParking or TerrainEditTool.PlaceForestryOffice or TerrainEditTool.PlaceGameFixture => BuildTab.Yard,
        TerrainEditTool.PlaceSawmill => BuildTab.Plants,
        TerrainEditTool.Raise or TerrainEditTool.Lower or TerrainEditTool.Canal or TerrainEditTool.Bulldoze => BuildTab.Terrain,
        _ => BuildTab.Roads };

    private void DrawBuildTabs(TerrainEditTool tool, float panelWidth)
    {
        if (tool != buildTabTool) { buildTabTool = tool; buildTab = TabOf(tool); }
        if (panelWidth > 860) ImGui.SameLine(0, 24);
        void Tab(BuildTab tab, string label, TerrainEditTool first)
        {
            if (tab != BuildTab.Roads) ImGui.SameLine();
            if (TabButton(label, buildTab == tab)) SelectTool(first);
        }
        Tab(BuildTab.Roads, "Utak és vasút", TerrainEditTool.Road);
        Tab(BuildTab.Yard, "Telephely és erdészet", world.Logistics?.Depots.Count > 0 ? TerrainEditTool.PlaceParking : TerrainEditTool.PlaceDepot);
        Tab(BuildTab.Plants, "Üzemek", TerrainEditTool.PlaceSawmill);
        Tab(BuildTab.Terrain, "Terep és bontás", TerrainEditTool.Canal);   // it does nothing until dragged from water
    }

    private void DrawBuildCards(TerrainEditTool tool)
    {
        if (buildTab == BuildTab.Yard) {
            bool first = world.Logistics.OwnDepots.Count == 0;
            Cards([
                new((Portrait.Depot, GameIcon.Depot), first ? "Telephely" : "További telephely", first ? "az első ingyenes" : $"{world.DepotPrice:N0} eFt", first ? null : DevelopmentTree.SecondDepot, tool == TerrainEditTool.PlaceDepot,
                    "Csarnok négy férőhellyel, 3×3 csempén, út mellett. Innen indulnak a járművek, és ide térnek haza.", () => SelectTool(TerrainEditTool.PlaceDepot)),
                new((null, GameIcon.Vehicles), "Parkoló", $"{world.Tuning[Tune.ParkingPrice]:N0} eFt", DevelopmentTree.Yard, tool == TerrainEditTool.PlaceParking,
                    "Négy újabb férőhely 2×2 csempén, a csarnok és egy út mellett. Egy csarnokhoz legfeljebb két parkoló építhető.", () => SelectTool(TerrainEditTool.PlaceParking)),
                new((Portrait.ForestryLodge, GameIcon.Office), "Erdészház", $"{world.Tuning[Tune.ForestryOfficePrice]:N0} eFt", DevelopmentTree.Lodge, tool == TerrainEditTool.PlaceForestryOffice,
                    "Erdészház 2×2 csempén, út mellett. Az erdészek terepjáróval, úton jutnak ki a részletekhez; munka csak bekötött részletre adható.", () => SelectTool(TerrainEditTool.PlaceForestryOffice)),
                new((Portrait.HighSeat, GameIcon.Deer), "Vadgazdálkodás", $"{Enum.GetValues<GameFixture>().Min(k => k.Price()):N0} eFt-tól", DevelopmentTree.Game, tool == TerrainEditTool.PlaceGameFixture,
                    "Magasles, vadetető és sózó fátlan csempére. Az etető és a sózó magához szoktatja a szarvast: ültetéstől távol tedd, vagy kerítsd be a fiatalost.", () => SelectTool(TerrainEditTool.PlaceGameFixture))]);
            return;
        }
        // The mill that buys from everybody stands on the map in a career; free play may still place one.
        Cards([.. Enum.GetValues<ForestIndustry>().Where(k => world.Career == null || k != ForestIndustry.EstateSawmill).Select(kind => {
            bool free = kind == ForestIndustry.EstateSawmill;
            return new BuildCard(Portraits.Of(kind), kind == ForestIndustry.PowerPlant ? "Hőerőmű" : kind.Label(), free ? "ingyenes" : $"{world.Logistics.PlantPrice(kind):N0} eFt", DevelopmentTree.For(kind),
                tool == TerrainEditTool.PlaceSawmill && interaction.Industry == kind,
                $"{kind.PlotSide()}×{kind.PlotSide()} sík, száraz csempe, út mellett. Tab: forgatás 90°-kal.",
                () => { interaction.Industry = kind; interaction.BuildOwnedPlant = !free; SelectTool(TerrainEditTool.PlaceSawmill); });
        })]);
    }

    // "Hőerőmű, szénbánya" has no room on a card.
    private static string ShortName(DevelopmentNode node) => node.Name.Split(',')[0];

    private sealed record BuildCard((Portrait?, GameIcon) Picture, string Name, string Price, string Node, bool Active, string Tip, Action Pick);

    private void Cards(BuildCard[] cards)
    {
        const float Gap = 8, High = 122;
        var draw = ImGui.GetWindowDrawList();
        float space = ImGui.GetContentRegionAvail().X;
        int columns = Math.Clamp((int)((space + Gap) / (112 + Gap)), 1, cards.Length);
        var size = new NVec2(Math.Min(230, MathF.Floor((space + Gap) / columns - Gap)), High);
        var start = ImGui.GetCursorScreenPos();
        for (int i = 0; i < cards.Length; i++) {
            var c = cards[i];
            bool open = world.Opened(c.Node);
            var min = start + new NVec2(i % columns * (size.X + Gap), i / columns * (High + Gap));
            ImGui.SetCursorScreenPos(min);
            bool clicked = ImGui.InvisibleButton("build-" + c.Name, size), hover = ImGui.IsItemHovered();
            HudTheme.ButtonSkin(draw, "build-" + c.Name, min, min + size, 7, hover, c.Active, ImGui.IsItemActive());
            Portraits.Draw(draw, c.Picture, min + new NVec2(6, 4), new NVec2(size.X - 12, High - 48), open ? 1 : .38f);
            FittedText(draw, min + new NVec2(8, High - 42), size.X - 16, c.Active ? HudTheme.AmberAccent : open ? HudTheme.Parchment : HudTheme.Muted, c.Name);
            var node = DevelopmentTree.Find(c.Node);
            string below = open ? c.Price : world.StateOf(node) == DevelopmentState.Ready ? $"Megnyitható · {node.Fee:N0} eFt" : !world.Opened(node.Parent) ? $"Előbb: {ShortName(DevelopmentTree.Find(node.Parent))}" : DeedText(node, world.DeedValue(node));
            FittedText(draw, min + new NVec2(8, High - 22), size.X - 16, open ? HudTheme.Muted : world.StateOf(node) == DevelopmentState.Ready ? HudTheme.AmberAccent : HudTheme.Muted, below, ImGui.GetFontSize() * .88f);
            if (c.Active) activeToolName = c.Name;
            if (hover) HudTheme.Tooltip(c.Name, null, (open ? "" : world.Locked(c.Node) + "\n") + c.Price + "\n" + c.Tip);
            if (!clicked) continue;
            if (open) c.Pick(); else OpenDevelopment(c.Node);
        }
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new NVec2(space, (cards.Length + columns - 1) / columns * (High + Gap) - Gap));
    }
}
