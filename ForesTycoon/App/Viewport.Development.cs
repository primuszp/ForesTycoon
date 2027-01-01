using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;
using NVec2 = System.Numerics.Vector2;
using NVec4 = System.Numerics.Vector4;

namespace ForesTycoon;

// The career's own screens: the development tree and the card that names the next step.
sealed partial class Viewport
{
    private bool showDevelopment;
    private string developmentPick;

    private static readonly (string Name, NVec4 Colour)[] Branches = [
        ("Kitermelés", new(.79f, .54f, .29f, 1)), ("Szállítás", new(.58f, .75f, .88f, 1)), ("Telephely", new(.72f, .64f, .84f, 1)),
        ("Erdő", new(.58f, .81f, .49f, 1)), ("Feldolgozás", new(.89f, .71f, .42f, 1))];

    private static string DeedText(DevelopmentNode node, double? value = null)
    {
        string now = value is { } v ? $"{Math.Min(v, 9999):0.#} / " : "";
        return node.Deed switch {
            DevelopmentDeed.Delivered => $"{now}{node.Target:0} m³ átadott fa", DevelopmentDeed.Planted => $"{now}{node.Target:0.#} ha ültetés",
            DevelopmentDeed.Sawn => $"{now}{node.Target:0} egység fűrészáru", DevelopmentDeed.Paper => $"{now}{node.Target:0} egység papír", _ => "" };
    }

    /// <summary>What the element costs to use once it is open; null for one that has no single price.</summary>
    private string PriceOf(DevelopmentNode node)
    {
        var l = world.Logistics;
        string Each(double price) => $"{price:N0} eFt";
        return node.Id switch {
            DevelopmentTree.Skidder => Each(l.PurchasePrice(FleetVehicleType.Skidder)), DevelopmentTree.Processor => Each(l.PurchasePrice(FleetVehicleType.Processor)),
            DevelopmentTree.Forwarder => Each(l.PurchasePrice(FleetVehicleType.Forwarder)), DevelopmentTree.OldTruck => Each(l.PurchasePrice(FleetVehicleType.OldTruck)),
            DevelopmentTree.CraneRear => Each(l.PurchasePrice(FleetVehicleType.CraneRear)), DevelopmentTree.CraneTruck => Each(l.PurchasePrice(FleetVehicleType.Truck)),
            DevelopmentTree.Semi => Each(l.PurchasePrice(FleetVehicleType.Semi)), DevelopmentTree.SecondDepot => Each(world.Tuning[Tune.DepotPrice]),
            DevelopmentTree.Yard => Each(world.Tuning[Tune.ParkingPrice]), DevelopmentTree.Lodge => Each(world.Tuning[Tune.ForestryOfficePrice]),
            DevelopmentTree.Sawmill => Each(l.PlantPrice(ForestIndustry.Sawmill)), DevelopmentTree.TimberYard => Each(l.PlantPrice(ForestIndustry.TimberMerchant)),
            DevelopmentTree.Power => Each(l.PlantPrice(ForestIndustry.PowerPlant)), DevelopmentTree.Paper => Each(l.PlantPrice(ForestIndustry.PaperMill)),
            DevelopmentTree.PaperChain => $"{l.PlantPrice(ForestIndustry.KaolinPit):N0} eFt-tól", DevelopmentTree.Game => $"{Enum.GetValues<GameFixture>().Min(k => k.Price()):N0} eFt-tól",
            _ => null };
    }

    private static FleetVehicleType? VehicleOf(DevelopmentNode node) => node.Id switch {
        DevelopmentTree.Skidder => FleetVehicleType.Skidder, DevelopmentTree.Processor => FleetVehicleType.Processor, DevelopmentTree.Forwarder => FleetVehicleType.Forwarder,
        DevelopmentTree.OldTruck => FleetVehicleType.OldTruck, DevelopmentTree.CraneRear => FleetVehicleType.CraneRear, DevelopmentTree.CraneTruck => FleetVehicleType.Truck,
        DevelopmentTree.Semi => FleetVehicleType.Semi, _ => null };

    private void OpenDevelopment(string id = null)
    {
        showDevelopment = true;
        developmentPick = id ?? developmentPick ?? DevelopmentTree.Nodes.FirstOrDefault(n => world.StateOf(n) == DevelopmentState.Ready)?.Id ?? world.NextDevelopment()?.Id ?? DevelopmentTree.Skidder;
    }

    /// <summary>Text that fits its box: drawn smaller down to four fifths, then cut.</summary>
    private static void FittedText(ImDrawListPtr draw, NVec2 at, float width, NVec4 colour, string text, float size = 0)
    {
        float full = size > 0 ? size : ImGui.GetFontSize(), wide = ImGui.CalcTextSize(text).X * full / ImGui.GetFontSize();
        float used = Math.Max(full * .8f, Math.Min(full, full * width / Math.Max(1, wide)));
        while (text.Length > 4 && ImGui.CalcTextSize(text).X * used / ImGui.GetFontSize() > width + .5f) text = text[..^2].TrimEnd('…', ' ') + "…";
        draw.AddText(ImGui.GetFont(), used, at, GameIcons.Color(colour), text);
    }

    private void DrawDevelopmentWindow()
    {
        if (!showDevelopment) return;
        if (world.Career == null) { showDevelopment = false; return; }
        // The tree needs the whole middle of the screen: the other windows stay where they are, under it.
        float top = toolbarBottom + 8, width = Math.Min(1560, Width - 2 * Edge), height = Math.Min(860, Height - top - Edge);
        ImGui.SetNextWindowPos(new NVec2((Width - width) / 2, top), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new NVec2(width, height), ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(1);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, NVec2.Zero);
        bool visible = ImGui.Begin("Fejlődés", ref showDevelopment, ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoScrollbar);
        ImGui.PopStyleVar();
        if (!visible) { ImGui.End(); return; }
        var origin = ImGui.GetCursorScreenPos(); var area = ImGui.GetContentRegionAvail();
        var draw = ImGui.GetWindowDrawList();
        var layout = new DevelopmentLayout(area.X, area.Y);
        NVec2 At(PointF p) => origin + new NVec2(p.X, p.Y);

        // Header: what counts, and what the colours mean.
        float x = origin.X + DevelopmentLayout.Edge, y = origin.Y + 11;
        void Say(string text, NVec4 colour, float gap = 22) { draw.AddText(new NVec2(x, y), GameIcons.Color(colour), text); x += ImGui.CalcTextSize(text).X + gap; }
        void Mark(NVec4 colour, string text) { draw.AddRectFilled(new NVec2(x, y + 3), new NVec2(x + 12, y + 15), GameIcons.Color(colour), 3); x += 18; Say(text, HudTheme.Muted, 16); }
        Say("Átadott fa eddig", HudTheme.Muted, 6); Say($"{world.DeliveredTimber:0.#} m³", HudTheme.Parchment);
        Say("Pénz", HudTheme.Muted, 6); Say($"{world.Balance:N0} eFt", HudTheme.Parchment, 34);
        Mark(HudTheme.Moss, "megvan"); Mark(HudTheme.AmberAccent, "most megnyitható"); Mark(ClosedEdge, "még zárva");

        foreach (var branch in Branches.Select((b, i) => (b.Name, b.Colour, Row: layout.Cards[DevelopmentTree.Nodes.First(n => (int)n.Branch == i).Id]))) {
            var at = origin + new NVec2(DevelopmentLayout.Edge, branch.Row.Y);
            draw.AddRectFilled(at, at + new NVec2(4, branch.Row.Height), GameIcons.Color(branch.Colour), 2);
            draw.AddText(at + new NVec2(13, (branch.Row.Height - ImGui.GetFontSize()) / 2), GameIcons.Color(HudTheme.Parchment), branch.Name);
        }
        foreach (var (to, line) in layout.Arrows) {
            var state = world.StateOf(DevelopmentTree.Find(to));
            uint colour = GameIcons.Color(state == DevelopmentState.Open ? HudTheme.Moss : state == DevelopmentState.Ready ? HudTheme.AmberAccent : ClosedEdge);
            for (int i = 1; i < line.Length; i++) {
                var end = At(line[i]);
                if (i == line.Length - 1) end.X -= DevelopmentLayout.Head;   // the shaft stops where the head begins
                draw.AddLine(At(line[i - 1]), end, colour, 3);
            }
            var tip = At(line[^1]);
            draw.AddTriangleFilled(tip, tip + new NVec2(-DevelopmentLayout.Head, -6), tip + new NVec2(-DevelopmentLayout.Head, 6), colour);
        }
        foreach (var node in DevelopmentTree.Nodes) DrawDevelopmentCard(draw, node, layout.Cards[node.Id], origin);
        DrawDevelopmentDetails(draw, DevelopmentTree.Find(developmentPick) ?? DevelopmentTree.Nodes[0], origin + new NVec2(0, layout.DetailArea.Y), new NVec2(area.X, DevelopmentLayout.Details));
        ImGui.End();
    }

    private static readonly NVec4 ClosedEdge = new(.33f, .43f, .41f, 1);

    private void DrawDevelopmentCard(ImDrawListPtr draw, DevelopmentNode node, RectangleF card, NVec2 origin)
    {
        var state = world.StateOf(node);
        NVec2 min = origin + new NVec2(card.X, card.Y), size = new(card.Width, card.Height), max = min + size;
        ImGui.SetCursorScreenPos(min);
        if (ImGui.InvisibleButton("node-" + node.Id, size)) developmentPick = node.Id;
        bool hover = ImGui.IsItemHovered(), picked = developmentPick == node.Id, closed = state == DevelopmentState.Waiting;
        draw.AddRectFilled(min, max, GameIcons.Color(state switch {
            DevelopmentState.Open => new(.106f, .2f, .19f, 1), DevelopmentState.Ready => new(.23f, .19f, .105f, 1), _ => new NVec4(.085f, .16f, .16f, 1) }), 7);
        // The picture has the upper part to itself; the two lines of text stand below it.
        float text = 2 * 17 + 5, picture = size.Y - text - 4;
        Portraits.Draw(draw, Portraits.Of(node), min + new NVec2(6, 4), new NVec2(size.X - 12, picture), closed ? .38f : 1);
        draw.AddRect(min, max, GameIcons.Color(picked ? HudTheme.Parchment : hover ? HudTheme.MossBright : state == DevelopmentState.Open ? HudTheme.Moss : state == DevelopmentState.Ready ? HudTheme.AmberAccent : ClosedEdge), 7, ImDrawFlags.None, picked ? 2.5f : 1.5f);
        var at = min + new NVec2(9, size.Y - text);
        FittedText(draw, at, size.X - 18, closed ? HudTheme.Muted : HudTheme.Parchment, node.Name);
        string status = state switch { DevelopmentState.Open => "Megvan", DevelopmentState.Ready => $"Megnyitható · {node.Fee:N0} eFt",
            _ when !world.Opened(node.Parent) => $"Előbb: {ShortName(DevelopmentTree.Find(node.Parent))}", _ => DeedText(node, world.DeedValue(node)) };
        FittedText(draw, at + new NVec2(0, 18), size.X - 18, state switch { DevelopmentState.Open => HudTheme.Good, DevelopmentState.Ready => HudTheme.AmberAccent, _ => HudTheme.Muted }, status, ImGui.GetFontSize() * .88f);
    }

    private void DrawDevelopmentDetails(ImDrawListPtr draw, DevelopmentNode node, NVec2 min, NVec2 size)
    {
        var state = world.StateOf(node);
        draw.AddRectFilled(min, min + size, GameIcons.Color(new NVec4(.047f, .11f, .105f, 1)), 8, ImDrawFlags.RoundCornersBottom);
        draw.AddLine(min, min + new NVec2(size.X, 0), GameIcons.Color(ClosedEdge), 1);
        float picture = 214, action = 268, conditions = 300, text = size.X - picture - action - conditions - 60;
        Portraits.Draw(draw, Portraits.Of(node), min + new NVec2(8, 6), new NVec2(picture - 12, size.Y - 12));
        ImGui.SetCursorScreenPos(min + new NVec2(picture + 8, 10));
        ImGui.BeginGroup();
        TitleText(node.Name);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + text);
        PlainText.Colored(HudTheme.Muted, node.Text);
        ImGui.PopTextWrapPos();
        ImGui.EndGroup();

        ImGui.SetCursorScreenPos(min + new NVec2(picture + text + 34, 12));
        ImGui.BeginGroup();
        if (state == DevelopmentState.Open) PlainText.Colored(HudTheme.Good, "Megvan");
        else {
            Condition(world.Opened(node.Parent), $"{DevelopmentTree.Find(node.Parent).Name} megvan");
            Condition(world.DeedValue(node) >= node.Target, DeedText(node, world.DeedValue(node)));
            Condition(world.CanAfford(node.Fee), $"Megnyitás díja: {node.Fee:N0} eFt");
        }
        if (PriceOf(node) is { } price) PlainText.Colored(HudTheme.Muted, (state == DevelopmentState.Open ? "Ára: " : "Megnyitás után az ára: ") + price);
        ImGui.EndGroup();

        ImGui.SetCursorScreenPos(min + new NVec2(size.X - action, size.Y - 54));
        if (state == DevelopmentState.Open) {
            if (OpenedAction(node) is { } go && ImGui.Button(go.Label, new NVec2(0, 34))) { showDevelopment = false; go.Act(); }
        } else {
            bool ready = state == DevelopmentState.Ready && world.CanAfford(node.Fee);
            ImGui.BeginDisabled(!ready);
            if (HudTheme.PrimaryButton($"Megnyitás · {node.Fee:N0} eFt")) world.QueueOpenDevelopment(node.Id);
            ImGui.EndDisabled();
        }

        void Condition(bool met, string label)
        {
            var p = ImGui.GetCursorScreenPos() + new NVec2(6, ImGui.GetTextLineHeight() / 2);
            if (met) draw.AddCircleFilled(p, 5, GameIcons.Color(HudTheme.Good)); else draw.AddCircle(p, 4.5f, GameIcons.Color(HudTheme.AmberAccent), 0, 1.6f);
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 20);
            PlainText.Colored(met ? HudTheme.Parchment : HudTheme.AmberAccent, label);
        }
    }

    /// <summary>Where the player uses an open element: the dealer, or the tool that builds it.</summary>
    private (string Label, Action Act)? OpenedAction(DevelopmentNode node)
    {
        if (VehicleOf(node) != null) return ("A gépkereskedéshez", () => OpenMachines(MachineTab.Purchase));
        (string, Action) Tool(TerrainEditTool tool) => ("Megépítem", () => SelectTool(tool));
        (string, Action) Plant(ForestIndustry kind) => ("Megépítem", () => { interaction.Industry = kind; interaction.BuildOwnedPlant = true; SelectTool(TerrainEditTool.PlaceSawmill); });
        return node.Id switch {
            DevelopmentTree.Railway => ("Megépítem", () => OpenRailway(true)), DevelopmentTree.Depot => Tool(TerrainEditTool.Road),
            DevelopmentTree.Yard => Tool(TerrainEditTool.PlaceParking), DevelopmentTree.Asphalt => Tool(TerrainEditTool.Road), DevelopmentTree.SecondDepot => Tool(TerrainEditTool.PlaceDepot),
            DevelopmentTree.Planting => ("Ültetek", () => SelectTool(TerrainEditTool.PlantForest)), DevelopmentTree.Lodge => Tool(TerrainEditTool.PlaceForestryOffice), DevelopmentTree.Game => Tool(TerrainEditTool.PlaceGameFixture),
            DevelopmentTree.Sawmill => Plant(ForestIndustry.Sawmill), DevelopmentTree.TimberYard => Plant(ForestIndustry.TimberMerchant), DevelopmentTree.Power => Plant(ForestIndustry.PowerPlant),
            DevelopmentTree.Paper => Plant(ForestIndustry.PaperMill), DevelopmentTree.PaperChain => Plant(ForestIndustry.KaolinPit), _ => null };
    }

    /// <summary>The career's part of the journal card: what can be opened now, and how far the next element is.</summary>
    private void DrawNextDevelopment()
    {
        if (world.Career == null) return;
        var draw = ImGui.GetWindowDrawList();
        ImGui.Separator();
        if (world.NextDevelopment() is { } next) {
            double value = world.DeedValue(next);
            var at = ImGui.GetCursorScreenPos(); float width = ImGui.GetContentRegionAvail().X;
            const float Picture = 112, High = 66;
            if (ImGui.InvisibleButton("##next-development", new NVec2(width, High))) OpenDevelopment(next.Id);
            if (ImGui.IsItemHovered()) { ImGui.SetMouseCursor(ImGuiMouseCursor.Hand); HudTheme.Tooltip(next.Name, "J", next.Text); }
            Portraits.Draw(draw, Portraits.Of(next), at + new NVec2(width - Picture, 0), new NVec2(Picture, High));
            FittedText(draw, at + new NVec2(0, 6), width - Picture - 10, HudTheme.Parchment, next.Name, ImGui.GetFontSize() * 1.15f);
            FittedText(draw, at + new NVec2(0, 32), width - Picture - 10, HudTheme.Muted, DeedText(next, value));
            ImGui.ProgressBar((float)Math.Clamp(value / next.Target, 0, 1), new NVec2(-1, 7), "");
        }
        foreach (var ready in DevelopmentTree.Nodes.Where(n => world.StateOf(n) == DevelopmentState.Ready).Take(3)) {
            ImGui.PushID(ready.Id);
            ImGui.PushStyleColor(ImGuiCol.Text, HudTheme.AmberAccent);
            if (ImGui.Button($"Megnyitható: {ready.Name} · {ready.Fee:N0} eFt", new NVec2(-1, 0))) OpenDevelopment(ready.Id);
            ImGui.PopStyleColor();
            ImGui.PopID();
        }
        if (CurrentLoadStep() is { } step) {
            PlainText.Colored(HudTheme.AmberAccent, "Következő lépés");
            ImGui.TextWrapped(step);
        }
        ImGui.Spacing();
    }

    // ── News of the tree ──
    private readonly Dictionary<string, DevelopmentState> developmentSeen = new(StringComparer.Ordinal);
    private object developmentOwner;

    private void TrackDevelopment()
    {
        if (world.Career == null) { developmentSeen.Clear(); return; }
        if (developmentOwner != world.Logistics) { developmentOwner = world.Logistics; developmentSeen.Clear(); }
        if (world.Locked(DevelopmentTree.For(interaction.RoadSurface)) != null) interaction.RoadSurface = ForesTycoon.Map.RoadPaving.Dirt;
        foreach (var node in DevelopmentTree.Nodes) {
            var now = world.StateOf(node);
            if (developmentSeen.TryGetValue(node.Id, out var before) && before != now) {
                if (now == DevelopmentState.Ready) AddJournal($"Új fejlesztés nyitható meg: {node.Name} · {node.Fee:N0} eFt (J).", HudTheme.AmberAccent, sound: GameSounds.Notice);
                if (now == DevelopmentState.Open) AddJournal($"Megnyitva: {node.Name}.", HudTheme.Good, sound: GameSounds.MissionReached);
            }
            developmentSeen[node.Id] = now;
        }
    }
}
