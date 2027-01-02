using System;
using System.Linq;
using ImGuiNET;
using NVec2 = System.Numerics.Vector2;
using NVec4 = System.Numerics.Vector4;

namespace ForesTycoon;

// The machines of the estate on three tabs: what can be bought, what there is, and the landings they serve.
sealed partial class Viewport
{
    private enum MachineTab { Purchase, Fleet, Landings }
    private MachineTab machineTab;
    private int purchaseDepot = -1;

    private static readonly (FleetVehicleType Type, string Name, string What)[] Dealer = [
        (FleetVehicleType.Skidder, "Csörlős vonszoló", "brigáddal · dönt és vonszol"), (FleetVehicleType.OldTruck, "Régi teherautó", "6 m³ · rakodógép kell hozzá"),
        (FleetVehicleType.CraneRear, "Hátsódarus kocsi", "12 m³ · magának rakodik"), (FleetVehicleType.Processor, "Processzor", "dönt, gallyaz, darabol"),
        (FleetVehicleType.Forwarder, "Kihordó", "14 m³ · rakástól az útig"), (FleetVehicleType.Truck, "Darus pótkocsis", "25 m³ · magának rakodik"),
        (FleetVehicleType.Semi, "Nyerges szerelvény", "25 m³ · rakodógép kell hozzá"), (FleetVehicleType.FireTruck, "Tűzoltóautó", "a csarnokban áll készen")];

    private void OpenMachines(MachineTab tab) { machineTab = tab; showVehicles = true; }

    private void DrawVehiclesWindow()
    {
        float wide = Math.Min(906, Width - 2 * Edge - 364);
        ImGui.SetNextWindowBgAlpha(1);   // the journal card below would show through the pictures
        if (!BeginGameWindow("Gépek", ref showVehicles, new NVec2(Math.Max(Edge, (Width - 364 - wide) / 2), toolbarBottom + 10), wide)) return;
        var logistics = world.Logistics;
        if (logistics == null || logistics.OwnDepots.Count == 0) {
            // The first step as pictures: build a depot, and the machines wait there.
            HudTheme.IconText(GameIcon.Depot, "Építs telephelyet: Épít · Telephely és erdészet", HudTheme.AmberAccent);
            PlainText.Disabled("A gépek ott állnak, és oda érkeznek a megvásároltak.");
            OtherVehicleRows();
            ImGui.End();
            return;
        }
        void Tab(MachineTab tab, string label)
        {
            if (tab != MachineTab.Purchase) ImGui.SameLine();
            if (TabButton(label, machineTab == tab)) machineTab = tab;
        }
        Tab(MachineTab.Purchase, "Vásárlás");
        Tab(MachineTab.Fleet, $"Saját gépek · {logistics.OwnMachines.Count + logistics.OwnTrucks.Count}");
        Tab(MachineTab.Landings, $"Rakodók · {logistics.OwnStacks.Count}");
        float high = Math.Clamp(Math.Min(toolsTop, Height - StatusBarHeight) - ImGui.GetCursorScreenPos().Y - 30, 200, 452);
        ImGui.BeginChild("##machines-" + machineTab, new NVec2(wide - 28, high));
        switch (machineTab) {
            case MachineTab.Purchase: DrawDealer(logistics, wide - 28); break;
            case MachineTab.Fleet:
                DepotPanel.Draw(world, select: ShowTraffic);
                ImGui.SeparatorText("Járműpark");
                foreach (var machine in logistics.OwnMachines) FleetMachineRowBody(machine);
                foreach (var truck in logistics.OwnTrucks) FleetTruckRowBody(truck);
                OtherVehicleRows();
                break;
            case MachineTab.Landings:
                if (logistics.OwnStacks.Count == 0) PlainText.Disabled("Még nincs rakodó. Termel · Sarang, vagy a Brigád indítása kijelöli az elsőt.");
                DepotPanel.DrawLandings(world);
                break;
        }
        ImGui.EndChild();
        ImGui.End();
    }

    private static bool TabButton(string label, bool active)
    {
        var size = new NVec2(ImGui.CalcTextSize(label).X + 24, 30);
        var min = ImGui.GetCursorScreenPos();
        bool clicked = ImGui.InvisibleButton("tab-" + label.Split('·')[0], size);
        var draw = ImGui.GetWindowDrawList();
        HudTheme.ButtonSkin(draw, "tab-" + label.Split('·')[0], min, min + size, 6, ImGui.IsItemHovered(), active, ImGui.IsItemActive());
        draw.AddText(min + new NVec2(12, (size.Y - ImGui.GetFontSize()) / 2), GameIcons.Color(active ? HudTheme.AmberAccent : HudTheme.Parchment), label);
        return clicked;
    }

    private void DrawDealer(ForestryLogistics logistics, float width)
    {
        var halls = logistics.OwnDepots.Where(d => d.Hall == null).ToArray();
        var hall = Array.Find(halls, d => d.TileId == purchaseDepot) ?? Array.Find(halls, d => logistics.FreeYard(d) != null) ?? halls[0];
        int used = logistics.Occupied(hall), places = logistics.Places(hall);
        var draw = ImGui.GetWindowDrawList();
        ImGui.AlignTextToFramePadding();
        if (halls.Length > 1) {
            ImGui.SetNextItemWidth(190);
            if (ImGui.BeginCombo("##dealer-depot", $"Telephely #{hall.TileId}")) {
                foreach (var d in halls) if (ImGui.Selectable($"Telephely #{d.TileId} · {logistics.Occupied(d)} / {logistics.Places(d)} hely", d == hall)) purchaseDepot = d.TileId;
                ImGui.EndCombo();
            }
        } else PlainText.Disabled("Telephely");
        ImGui.SameLine(0, 12);
        for (int i = 0; i < places; i++) {
            var p = ImGui.GetCursorScreenPos() + new NVec2(0, 7);
            if (i < used) draw.AddRectFilled(p, p + new NVec2(13, 13), GameIcons.Color(HudTheme.AmberAccent), 3); else draw.AddRect(p, p + new NVec2(13, 13), GameIcons.Color(HudTheme.Muted), 3);
            ImGui.Dummy(new NVec2(13, 20)); ImGui.SameLine(0, 5);
        }
        ImGui.SameLine(0, 10);
        bool full = logistics.FreeYard(hall) == null;
        ImGui.AlignTextToFramePadding();
        PlainText.Colored(full ? HudTheme.Bad : HudTheme.Parchment, $"{used} / {places} férőhely foglalt");
        if (full) {
            string need = logistics.Lots(hall) < Depot.MaxLots ? "Parkoló építése" : "Új telephely építése";
            ImGui.SameLine(0, 14);
            if (ImGui.Button(need)) {
                string node = logistics.Lots(hall) < Depot.MaxLots ? DevelopmentTree.Yard : DevelopmentTree.SecondDepot;
                if (world.Opened(node)) SelectTool(node == DevelopmentTree.Yard ? TerrainEditTool.PlaceParking : TerrainEditTool.PlaceDepot); else OpenDevelopment(node);
            }
        }
        const int Columns = 4; const float Gap = 10;
        float card = MathF.Floor((width - 8 - (Columns - 1) * Gap) / Columns), high = MathF.Min(198, MathF.Max(168, (ImGui.GetContentRegionAvail().Y - Gap - 4) / 2));
        var start = ImGui.GetCursorScreenPos();
        for (int i = 0; i < Dealer.Length; i++) {
            var (type, name, what) = Dealer[i];
            NVec2 min = start + new NVec2(i % Columns * (card + Gap), i / Columns * (high + Gap)), size = new(card, high);
            string node = DevelopmentTree.For(type);
            bool open = world.Opened(node);
            double price = logistics.PurchasePrice(type);
            draw.AddRectFilled(min, min + size, GameIcons.Color(new NVec4(.106f, .19f, .185f, 1)), 8);
            draw.AddRect(min, min + size, GameIcons.Color(ClosedEdge with { W = .7f }), 8);
            const float Text = 82;
            Portraits.Draw(draw, Portraits.Of(type), min + new NVec2(8, 6), new NVec2(card - 16, high - Text - 10), open ? 1 : .38f);
            var at = min + new NVec2(10, high - Text);
            FittedText(draw, at, card - 20, open ? HudTheme.Parchment : HudTheme.Muted, name);
            FittedText(draw, at + new NVec2(0, 19), card - 20, HudTheme.Muted, open ? what : world.Opened(DevelopmentTree.Find(node).Parent) ? DeedText(DevelopmentTree.Find(node)) + " után" : $"{ShortName(DevelopmentTree.Find(DevelopmentTree.Find(node).Parent))} után", ImGui.GetFontSize() * .88f);
            draw.AddText(at + new NVec2(0, 49), GameIcons.Color(HudTheme.Parchment), $"{price:N0} eFt");
            bool funded = world.CanAfford(price);
            string label = !open ? "A fában" : full ? "Nincs hely" : funded ? "Megveszem" : "Kevés a pénz";
            float button = ImGui.CalcTextSize(label).X + 20;
            ImGui.SetCursorScreenPos(min + new NVec2(card - button - 8, high - 38));
            ImGui.PushID((int)type);
            if (open && !full && funded) {
                ImGui.PushStyleColor(ImGuiCol.Button, HudTheme.AmberAccent); ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new NVec4(1, .85f, .56f, 1));
                ImGui.PushStyleColor(ImGuiCol.ButtonActive, new NVec4(.88f, .64f, .25f, 1)); ImGui.PushStyleColor(ImGuiCol.Text, HudTheme.Panel);
                if (ImGui.Button(label, new NVec2(button, 30))) world.QueuePurchase(hall.TileId, type);
                ImGui.PopStyleColor(4);
            } else {
                ImGui.BeginDisabled(open);
                if (ImGui.Button(label, new NVec2(button, 30))) OpenDevelopment(node);
                ImGui.EndDisabled();
                if (open && !full && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PlainText.Tooltip($"Ára {price:N0} eFt. Pénz {world.Balance:N0} eFt, a hitelkeret {world.Tuning[Tune.CreditLimit]:N0} eFt.");
            }
            ImGui.PopID();
        }
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new NVec2(width - 8, 2 * high + Gap));
    }
}
