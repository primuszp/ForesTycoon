using System;
using System.Collections.Generic;
using System.Linq;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;

namespace ForesTycoon;

sealed partial class Viewport
{
    private bool showRailway;
    private RailPlan railPending;
    private ForestryLogistics railOwner;
    private int stationChoice = -1;
    private (ForestryLogistics Owner, int Start, int End, ulong Surface, ulong Navigation, ulong Sites, ulong Forest, double Price, RoadBend Bend) trackKey;
    private RailPlan trackPreview;
    private double trackPreviewTime;

    private void DrawFinanceSummary()
    {
        var draw = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        string income = $"Bevétel  {world.Income:N0} eFt";
        string costs = $"Kiadás  {world.Spending:N0} eFt";
        float width = Math.Max(258, ImGui.CalcTextSize(income).X + ImGui.CalcTextSize(costs).X + 42);
        if (ImGui.InvisibleButton("##estate-cash", new Vec2(width, 28))) showForestry = !showForestry;
        var end = p + new Vec2(width, 28);
        draw.AddRectFilled(p, end, GameIcons.Color(HudTheme.Moss with { W = ImGui.IsItemHovered() ? .30f : .14f }), 7);
        draw.AddText(p + new Vec2(10, 5), GameIcons.Color(HudTheme.Good), income);
        draw.AddText(new Vec2(end.X - ImGui.CalcTextSize(costs).X - 10, p.Y + 5), GameIcons.Color(HudTheme.AmberAccent), costs);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Az erdészet bevételei, építési és működési költségei");
    }

    private void DrawEstateEconomy()
    {
        var l = world.Logistics;
        ImGui.SeparatorText("Birtokgazdaság");
        HudTheme.KeyValue("Árbevétel", $"{world.Income:N1} eFt");
        HudTheme.KeyValue("Beruházás és munkadíj", $"{world.Expenses:N1} eFt");
        HudTheme.KeyValue("Üzemeltetés", $"{l.RunningCosts:N1} eFt");
        HudTheme.KeyValue("Egyenleg", $"{world.Balance:N1} eFt");
        HudTheme.KeyValue("Rakodókon", HudTheme.Timber(l.OwnStacks.Sum(s => s.Volume)));
        HudTheme.KeyValue("Vasúton leszállítva", HudTheme.Timber(l.Railways.Sum(r => r.Delivered)));
        if (ImGui.Button("Útépítés")) { showForestry = false; SelectTool(TerrainEditTool.Road); }
        ImGui.SameLine();
        if (ImGui.Button("Fenntartás")) { showForestry = false; SelectTool(TerrainEditTool.RoadMaintenance); }
        ImGui.SameLine();
        if (ImGui.Button("Kisvasút")) OpenRailway(l.Railways.Count == 0);
    }

    private void OpenRailway(bool build)
    {
        showRailway = !build;
        showForestry = showVehicles = showManagement = false;
        SelectTool(build ? TerrainEditTool.RailTrack : TerrainEditTool.Inspect);
    }

    private static void RailIcon(Vec2 p, float size)
    {
        var draw = ImGui.GetWindowDrawList();
        Vec2 At(float x, float y) => p + size * new Vec2(x, y);
        uint brass = GameIcons.Color(HudTheme.AmberAccent), cream = GameIcons.Color(HudTheme.Parchment);
        draw.AddLine(At(.32f,.66f), At(.13f,.96f), cream, 1.7f);
        draw.AddLine(At(.68f,.66f), At(.87f,.96f), cream, 1.7f);
        draw.AddLine(At(.18f,.86f), At(.82f,.86f), cream, 1.6f);
        draw.AddRectFilled(At(.14f,.08f), At(.86f,.73f), brass, size * .14f);
        draw.AddRectFilled(At(.23f,.18f), At(.77f,.43f), GameIcons.Color(HudTheme.PanelLight), 2);
        draw.AddCircleFilled(At(.32f,.58f), .069f * size, cream);
        draw.AddCircleFilled(At(.68f,.58f), .069f * size, cream);
    }

    private void DrawRailSummary()
    {
        var lines = world.Logistics.Railways;
        var p = ImGui.GetCursorScreenPos();
        var size = new Vec2(ImGui.GetContentRegionAvail().X, 32);
        if (ImGui.InvisibleButton("##rail-overview", size)) OpenRailway(lines.Count == 0);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(p, p + size, GameIcons.Color(HudTheme.Info with { W = ImGui.IsItemHovered() ? .19f : .07f }), 7);
        RailIcon(p + new Vec2(6, 4), 23);
        string state = lines.Count == 0 ? "Építés" : lines.All(r => !r.Running) ? "Indításra vár" :
            $"{lines.Count(r => r.Running)} aktív  ·  {HudTheme.Timber(lines.Sum(r => r.Timber))}";
        draw.AddText(p + new Vec2(36, 7), GameIcons.Color(HudTheme.Parchment), "Erdei kisvasút");
        draw.AddText(p + new Vec2(size.X - 10 - ImGui.CalcTextSize(state).X, 7), GameIcons.Color(HudTheme.Info), state);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Menetirány, rakomány, vonalépítés és járatindítás");
    }

    private void DrawRailwayWindow()
    {
        var l = world.Logistics;
        if (railOwner != l) {
            railOwner = l;
            railPending = null;
            stationChoice = -1;
        }
        if (railPending is { } pending && !world.HasQueuedOrRunningCommands) {
            railPending = null;
            bool built = l.AllTracks.Any(p => p.From == pending.From && p.To == pending.To && p.Tiles.SequenceEqual(pending.Tiles));
            ShowToast(l.Status, built ? HudTheme.Good : HudTheme.Bad, pending.Edit.Start);
            if (built && pending.From >= 0 && pending.To >= 0 &&
                interaction.ActiveTool is TerrainEditTool.RailTrack or TerrainEditTool.RailStation) OpenRailway(false);
        }
        if (!BeginGameWindow("Erdei kisvasút", ref showRailway, new Vec2(Width - 396, 154), 372)) return;
        if (ImGui.Button("Pálya építése")) OpenRailway(true);
        if (l.UnfinishedTracks.Count > 0) {
            ImGui.SameLine();
            if (ImGui.Button($"Állomások · {l.UnfinishedTracks.Count} pálya")) {
                showRailway = false;
                SelectTool(TerrainEditTool.RailStation);
            }
        }
        if (l.Railways.Count == 0) ImGui.TextWrapped("Húzd meg a sínpályát. Az egyik végére sarang, erdőrészlet vagy telephely mellé, a másikra üzem mellé kell állomás. A rakodóról fa megy az üzembe, a telephelyről alapanyag, és onnan a késztermék jön vissza eladásra.");
        foreach (var line in l.Railways) DrawRailService(l, line);
        ImGui.End();
    }

    private void DrawRailService(ForestryLogistics logistics, RailLine line)
    {
        ImGui.PushID(line.From);
        var stack = logistics.StackAt(line.From);
        var mill = logistics.MillAt(line.To);
        var source = logistics.MillAt(line.From);
        ImGui.SeparatorText($"{(source != null ? $"{source.Kind.Label()} #{line.From}" : stack == null ? $"Telephely #{line.From}" : $"Rakodó #{stack.Id}")} → {(stack == null ? mill.Kind.Label() : "Üzem")} #{line.To}");
        string status = !line.Running ? "Szünetel" : line.Waiting ? "Vár a szabad pályára" : line.Returning ? (source != null ? "Vissza az üzemhez" : stack == null ? "Vissza a telephelyre" : "Vissza a rakodóra") :
            line.Cargo == 0 && line.Position > 0 ? "Üresen a késztermékért" : line.Cargo == 0 ? "Rakományra vár" : line.Position == 0 ? "Rakodás" :
            line.Position == line.Tiles.Length - 1 ? "Átvételre vár" : "Szállítás";
        PlainText.Colored(line.Running ? HudTheme.Good : HudTheme.AmberAccent, status);
        ImGui.SameLine();
        PlainText.Disabled($"·  {line.Tiles.Length} csempe");
        var p = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        float w = ImGui.GetContentRegionAvail().X - 24;
        var a = p + new Vec2(12, 14);
        var b = a + new Vec2(w, 0);
        draw.AddLine(a, b, GameIcons.Color(HudTheme.Muted), 3);
        draw.AddCircleFilled(a, 5, GameIcons.Color(HudTheme.Good));
        draw.AddCircleFilled(b, 5, GameIcons.Color(HudTheme.Info));
        var train = Vec2.Lerp(a, b, (float)(line.Position / (line.Tiles.Length - 1)));
        draw.AddCircleFilled(train, 14, GameIcons.Color(HudTheme.PanelLight));
        RailIcon(train - new Vec2(11), 22);
        ImGui.Dummy(new Vec2(w + 24, 28));
        if (stack != null) {
            HudTheme.Meter("Vagon", line.Cargo / logistics.TrainCapacity(line), $"{line.Cargo:N1} / {logistics.TrainCapacity(line):0} m³", HudTheme.Info);
            HudTheme.KeyValue("Rakodón", HudTheme.Timber(stack.Volume));
            HudTheme.KeyValue("Átvett fa", HudTheme.Timber(line.Delivered));
        } else {
            string cargo = line.Supply switch { null => "üres", IndustrySupply.Export => IndustryPanel.ProductName(mill.Kind), var supply => IndustryPanel.CargoName(supply.Value) };
            HudTheme.Meter("Vagon", line.Cargo / RailLine.SupplyCapacity, $"{cargo} · {line.Cargo:0} / {RailLine.SupplyCapacity:0} egység", HudTheme.Info);
            if (line.Value > 0) HudTheme.KeyValue("Eladáskor", $"{line.Value:N1} eFt");
            // A line to a buyer earns for the plant it starts at.
            var books = (mill.Buys != null ? source : mill).Accounts;
            HudTheme.KeyValue("Az üzem beszerzése", $"{books.Purchases:N1} eFt");
            HudTheme.KeyValue("Az üzem árbevétele", $"{books.Sales:N1} eFt");
        }
        ImGui.BeginDisabled(world.HasQueuedOrRunningCommands);
        if (ImGui.Button(line.Running ? "Szünet" : "Járat indítása")) world.QueueRailService(line.From, !line.Running);
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Mutasd")) FocusTrain(line);
        if (stack == null) { ImGui.PopID(); return; }
        if (ImGui.Button("Fuvarterv ezzel a járattal", new Vec2(-1, 0))) {
            showRailway = false;
            BeginTimberHaul(line);
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Válaszd ki a kijelölt erdőrészletet, majd hagyd jóvá a fuvart.");
        ImGui.PopID();
    }

    private void FocusTrain(RailLine line)
    {
        int tile = line.Tiles[(int)Math.Round(line.Position)];
        if (world.TryGetTileCenter(tile, out var point)) FocusOn(point, 40);
    }

    private void DrawRailTools()
    {
        bool stations = interaction.ActiveTool == TerrainEditTool.RailStation;
        var l = world.Logistics;
        if (ImGui.RadioButton("1  Sínpálya", !stations)) SelectTool(TerrainEditTool.RailTrack);
        ImGui.SameLine(0, 20);
        ImGui.BeginDisabled(l.UnfinishedTracks.Count == 0);
        if (ImGui.RadioButton("2  Állomások", stations)) SelectTool(TerrainEditTool.RailStation);
        ImGui.EndDisabled();
        ImGui.SameLine(0, 20);
        if (ImGui.Button($"3  Járatok · {l.Railways.Count}")) OpenRailway(false);
        if (!stations && (interaction.IsRoadDragging || interaction.IsChaining)) { ImGui.SameLine(0, 24); DrawStrokeHints(false); }
        if (stations) {
            ImGui.SameLine();
            if (ImGui.Button("Sarang kijelölése")) SelectTool(TerrainEditTool.PlaceStack);
            ImGui.SameLine();
            if (ImGui.Button("Üzem építése")) SelectTool(TerrainEditTool.PlaceSawmill);
        }
        if (stationChoice >= 0) {
            ImGui.TextUnformatted("Melyik létesítményt szolgálja ki az állomás?");
            Span<int> targets = stackalloc int[4];
            int endpoint = stationChoice;
            foreach (int id in targets[..StationOptions(endpoint,targets)]) {
                if (ImGui.Button(StationName(id))) QueueRailEdit(l.PlanStation(endpoint,id));
                ImGui.SameLine();
            }
            if (ImGui.Button("Mégse")) stationChoice = -1;
        } else PlainText.Wrapped(stations
            ? "Kattints egy szabad pályavégre a sarang, az erdőrészlet, a telephely vagy az üzem mellett."
            : "Húzd a sínt: az útjába eső fát az építés kivágja és sarangra rakja. A következő szakasz az előző végéből indul. Tab: másik kanyar · Esc vagy jobb klikk: lánc vége.");
    }

    private string StationName(int id) => world.Logistics.StackAt(id) is { } stack
        ? $"Rakodóállomás · Sarang #{stack.Id}"
        : world.Logistics.DepotAt(id) != null ? $"Telephely-állomás · #{id}"
        : world.Logistics.SourceAt(id) is { } source ? $"Forrásállomás · {source.Kind.Label()} #{id}"
        : world.Logistics.MillAt(id) is { Buys: not null } buyer ? $"Vevőállomás · {buyer.Kind.Label()} #{id}"
        : world.Logistics.CompartmentAt(id) is { } parcel ? $"Rakodóállomás · Erdőrészlet #{parcel.Number} új sarangja" : $"Fogadóállomás · Üzem #{id}";

    private int StationOptions(int tile, Span<int> targets)
    {
        var line = world.Logistics.OpenTrack(tile);
        return line == null ? 0 : world.Logistics.StationTargets(tile,line.From,line.To,targets);
    }

    private void RailPicked(int start, int end)
    {
        if (railPending != null) { interaction.EndChain(); return; }
        if (interaction.ActiveTool == TerrainEditTool.RailTrack) {
            QueueRailEdit(world.Logistics.PlanTrack(start,end,interaction.Bend));
            return;
        }
        Span<int> targets = stackalloc int[4];
        int count = StationOptions(end,targets);
        stationChoice = count > 1 ? end : -1;
        if (count == 1) QueueRailEdit(world.Logistics.PlanStation(end,targets[0]));
        else if (count == 0) ShowToast("Szabad pályavéget válassz egy sarang, erdőrészlet, telephely vagy a másik állomáshoz illő üzem mellett.", HudTheme.Bad, end);
    }

    private void QueueRailEdit(RailPlan plan)
    {
        if (plan.Problem != null) {
            // A failed section must not leave the chain hanging from a tile with no track.
            interaction.EndChain();
            ShowToast(plan.Problem, HudTheme.Bad, plan.Obstacle);
            return;
        }
        stationChoice = -1;
        railPending = plan;
        world.QueueRailBuild(plan);
    }

    private void DrawRailOverlay()
    {
        var l = world.Logistics;
        int tile = stationChoice >= 0 ? stationChoice : imgui.WantCaptureMouse ? -1 : world.HoveredTileId;
        bool stations = interaction.ActiveTool == TerrainEditTool.RailStation;
        // Lines that share an end get one label there; a station's name goes before a free end.
        var marked = new HashSet<int>();
        foreach (bool freeEnds in new[] { false, true })
        foreach (var line in l.UnfinishedTracks) {
            // An end on a switch is joined to the network, not a free end.
            if (line.From < 0 == freeEnds && l.RailLinks(line.Tiles[0]) == 1) MarkEnd(line.Tiles[0], line.From < 0, l.SourceAt(line.From) != null ? "Forrásállomás" : l.DepotAt(line.From) == null ? "Rakodóállomás" : "Telephely-állomás");
            if (line.To < 0 == freeEnds && l.RailLinks(line.Tiles[^1]) == 1) MarkEnd(line.Tiles[^1], line.To < 0, "Fogadóállomás");
        }
        void MarkEnd(int id, bool free, string station) {
            if (!marked.Add(id)) return;
            if (free) world.Orders.Candidates.Add(id);
            if (stations && id == tile || interaction.IsRoadDragging || interaction.IsChaining) return;
            string label = free ? "Szabad pályavég" : station;
            if (free && stations) {
                Span<int> sites = stackalloc int[4];
                int n = StationOptions(id,sites);
                label = n == 0 ? "Nincs csatlakozás" : n == 1 ? StationName(sites[0]) : "Több állomáshely";
            }
            PlaceWorldLabel(id, label, free ? SelectionStyle.Sand : TruckColour, out _);
        }
        if (tile < 0) return;
        Span<int> targets = stackalloc int[4];
        if (stations) {
            int count = StationOptions(tile,targets);
            bool valid = count > 0;
            world.Orders.Hover = tile;
            world.Orders.HoverState = valid ? OrderTargetState.Valid : OrderTargetState.Invalid;
            string hint = !valid ? "Szabad pályavég és szomszédos sarang, erdőrészlet, telephely vagy üzem kell" :
                $"{(count == 1 ? StationName(targets[0]) : "Állomás kiválasztása")} · {l.StationCost:N0} eFt";
            PlaceWorldLabel(tile, hint, valid ? SelectionStyle.Sand : SelectionStyle.Clay, out _);
            return;
        }
        if (!interaction.IsRoadDragging && !interaction.IsChaining) return;
        int start = interaction.StrokeAnchor;
        if (tile == start && !interaction.IsRoadDragging) return;   // the last stroke just ended here: nothing is wrong yet
        var key = (l, start, tile, world.Map.SurfaceVersion, world.Map.NavigationVersion, l.OrderSiteVersion,
            world.Forest.EditRevision, l.StationCost, interaction.Bend);
        // Refresh mobile obstacles even when the pointer stays on one tile.
        if (key != trackKey || ImGui.GetTime() - trackPreviewTime > .25) {
            trackPreview = l.PlanTrack(start,tile,interaction.Bend);
            trackKey = key;
            trackPreviewTime = ImGui.GetTime();
        }
        var plan = trackPreview;
        var tint = plan.Problem == null ? SelectionStyle.Sand : SelectionStyle.Clay;
        if (plan.Tiles.Length > 1) {
            world.Orders.Routes.Add((plan.Tiles,tint,true));
            world.Orders.RailPreview = plan;
        }
        uint ink = ImGui.GetColorU32(HaulInk(tint));
        FieldMarker(FieldPoint(start),ink,true);
        FieldMarker(FieldPoint(tile),ink,false);
        if (plan.Obstacle >= 0) FieldMarker(FieldPoint(plan.Obstacle),ImGui.GetColorU32(HudTheme.Bad),true);
        PlaceWorldLabel(plan.Obstacle >= 0 ? plan.Obstacle : tile,
            plan.Problem is { } problem ? (plan.Obstacle >= 0 ? problem + "\nTab: másik kanyar" : problem)
                : $"Sínpálya · {StrokeLength(plan.Tiles.Length)} · {plan.Cost:N0} eFt", tint, out _);
        if (plan.Problem != null) return;
        foreach (var (junction, diamond) in plan.Junctions)
            if (junction != tile) PlaceWorldLabel(junction, diamond ? "Vágánykeresztezés" : "Kitérő", TruckColour, out _);
        if (plan.From < 0) ShowConnection(plan.Tiles[0]);
        if (plan.To < 0) ShowConnection(plan.Tiles[^1]);

        void ShowConnection(int id) {
            Span<int> options = stackalloc int[4];
            int count = l.StationTargets(id,plan.From,plan.To,options);
            if (count > 0) PlaceWorldLabel(id, count == 1 ? StationName(options[0]) : "Több állomáshely", TruckColour, out _);
        }
    }
}
