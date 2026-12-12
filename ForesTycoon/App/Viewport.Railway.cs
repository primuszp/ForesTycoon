using System;
using System.Linq;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;

namespace ForesTycoon;

sealed partial class Viewport
{
    private bool showRailway, layingTrack;
    private int railOrigin = -1, railDestination = -1;
    private bool railPending;
    private string railError;
    private ForestryLogistics railOwner;
    private readonly SlicedPreviewCache<(int, int), RailPlan> railPreviews = new(capacity: 3, refreshFrames: 90);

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
        HudTheme.KeyValue("Rakodókon", HudTheme.Timber(l.Stacks.Sum(s => s.Volume)));
        HudTheme.KeyValue("Vasúton leszállítva", HudTheme.Timber(l.Railways.Sum(r => r.Delivered)));
        if (ImGui.Button("Útépítés")) { showForestry = false; SelectTool(TerrainEditTool.Road); }
        ImGui.SameLine();
        if (ImGui.Button("Fenntartás")) { showForestry = false; SelectTool(TerrainEditTool.RoadMaintenance); }
        ImGui.SameLine();
        if (ImGui.Button("Kisvasút")) OpenRailway(l.Railways.Count == 0);
    }

    private void OpenRailway(bool build)
    {
        showRailway = true;
        layingTrack = build;
        showForestry = showVehicles = false;
        SelectTool(TerrainEditTool.Inspect);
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

    private void RailwayButton(string id, float size, bool build)
    {
        var p = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton(id, new Vec2(size))) OpenRailway(build);
        if (ImGui.IsItemHovered()) {
            ImGui.GetWindowDrawList().AddRectFilled(p, p + new Vec2(size), GameIcons.Color(HudTheme.Moss with { W = .32f }), 6);
            ImGui.SetTooltip(build ? "Kisvasút építése a rakodótól az üzemig" : "Kisvasúti járatok és rakomány");
        }
        RailIcon(p + new Vec2(4), size - 8);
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
            $"{lines.Count(r => r.Running)} aktív  ·  {HudTheme.Timber(lines.Sum(r => r.Cargo))}";
        draw.AddText(p + new Vec2(36, 7), GameIcons.Color(HudTheme.Parchment), "Erdei kisvasút");
        draw.AddText(p + new Vec2(size.X - 10 - ImGui.CalcTextSize(state).X, 7), GameIcons.Color(HudTheme.Info), state);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Menetirány, rakomány, vonalépítés és járatindítás");
    }

    private void DrawRailwayWindow()
    {
        if (!BeginGameWindow("Erdei kisvasút", ref showRailway, new Vec2(Width - 396, 154), 372)) return;
        var l = world.Logistics;
        if (railOwner != l) {
            railOrigin = railDestination = -1;
            railPending = false;
            railError = null;
            railOwner = l;
            railPreviews.Clear();
        }
        if (railPending) {
            if (world.HasQueuedOrRunningCommands) {
                ImGui.TextDisabled("A nyomvonal és a fedezet ellenőrzése…");
                ImGui.End();
                return;
            }
            if (l.Railways.Exists(r => r.From == railOrigin)) {
                railOrigin = railDestination = -1;
                layingTrack = false;
            } else {
                railError = l.Status;
                railPreviews.Clear();
            }
            railPending = false;
        }
        if (ImGui.RadioButton($"Járatok  {l.Railways.Count}", !layingTrack)) layingTrack = false;
        ImGui.SameLine();
        if (ImGui.RadioButton("Új vonal", layingTrack)) layingTrack = true;
        if (layingTrack) DrawRailPlan(l);
        else {
            if (l.Railways.Count == 0) ImGui.TextWrapped("Az Új vonal lapon kösd össze a rakodót egy üzemmel.");
            foreach (var line in l.Railways) DrawRailService(l, line);
            if (l.Railways.Count > 0) {
                ImGui.Separator();
                ImGui.TextWrapped("Kitermeléshez a fuvartervben válaszd a kisvasutat. A járat a rakodóra érkező rönköket viszi el.");
                if (ImGui.Button("Faanyagfuvar tervezése")) { showRailway = false; BeginTimberHaul(); }
            }
        }
        ImGui.End();
    }

    private void DrawRailService(ForestryLogistics logistics, RailLine line)
    {
        ImGui.PushID(line.From);
        var stack = logistics.StackAt(line.From);
        ImGui.SeparatorText($"Rakodó #{stack.Id} → Üzem #{line.To}");
        string status = !line.Running ? "Szünetel" : line.Returning ? "Vissza a rakodóra" :
            line.Cargo == 0 ? "Rakományra vár" : line.Position == 0 ? "Rakodás" :
            line.Position == line.Tiles.Length - 1 ? "Átvételre vár" : "Szállítás";
        ImGui.TextColored(line.Running ? HudTheme.Good : HudTheme.AmberAccent, status);
        ImGui.SameLine();
        ImGui.TextDisabled($"·  {line.Tiles.Length} csempe");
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
        HudTheme.Meter("Vagon", line.Cargo / RailLine.Capacity, $"{line.Cargo:N1} / {RailLine.Capacity:0} m³", HudTheme.Info);
        HudTheme.KeyValue("Rakodón", HudTheme.Timber(stack.Volume));
        HudTheme.KeyValue("Átvett fa", HudTheme.Timber(line.Delivered));
        ImGui.BeginDisabled(world.HasQueuedOrRunningCommands);
        if (ImGui.Button(line.Running ? "Szünet" : "Járat indítása")) world.QueueRailService(line.From, !line.Running);
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Mutasd")) FocusTrain(line);
        ImGui.PopID();
    }

    private void FocusTrain(RailLine line)
    {
        int tile = line.Tiles[(int)Math.Round(line.Position)];
        if (world.TryGetTileCenter(tile, out var point)) FocusOn(point, 40);
    }

    private void DrawRailPlan(ForestryLogistics l)
    {
        ImGui.SeparatorText("Végpontok");
        var stack = l.StackAt(railOrigin);
        var mill = l.MillAt(railDestination);
        if (l.Stacks.Count == 0 || !l.Mills.Exists(m => m.AcceptsWood)) {
            ImGui.TextWrapped("A vonalhoz út menti rakodó és fát fogadó üzem kell.");
            if (ImGui.Button("Rakodó kijelölése")) { showRailway = false; SelectTool(TerrainEditTool.PlaceStack); }
            ImGui.SameLine();
            if (ImGui.Button("Üzem építése")) { showRailway = false; SelectTool(TerrainEditTool.PlaceSawmill); }
            return;
        }
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##rail-start", stack == null ? "Rakodó kiválasztása" : $"Rakodó #{stack.Id} · {stack.Tile}. csempe")) {
            foreach (var s in l.Stacks) {
                bool used = l.Railways.Exists(r => r.From == s.Tile);
                ImGui.BeginDisabled(used);
                if (ImGui.Selectable($"#{s.Id} · {s.Tile}. csempe · " + (used ? "már bekötve" : HudTheme.Timber(s.Volume)), s == stack)) {
                    railOrigin = s.Tile;
                    railError = null;
                }
                ImGui.EndDisabled();
            }
            ImGui.EndCombo();
        }
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##rail-end", mill == null ? "Fogadóüzem kiválasztása" : $"{mill.Kind.Label()} #{mill.TileId}")) {
            foreach (var m in l.Mills)
                if (m.AcceptsWood && ImGui.Selectable($"{m.Kind.Label()} #{m.TileId}", m == mill)) { railDestination = m.TileId; railError = null; }
            ImGui.EndCombo();
        }
        if (l.StackAt(railOrigin) == null || l.MillAt(railDestination) == null) {
            ImGui.TextWrapped("Válassz két végpontot az ár és a nyomvonal megtekintéséhez. Egy rakodót egy járat szolgál ki.");
            if (ImGui.Button("Új rakodó")) { showRailway = false; SelectTool(TerrainEditTool.PlaceStack); }
            return;
        }
        railPreviews.BeginFrame((l, world.Map.NavigationVersion, world.Forest.EditRevision, world.Tuning, l.Railways.Count, l.Stacks.Count));
        int from = railOrigin, to = railDestination;
        bool ready = railPreviews.Request((from, to), r => l.PlanRailwayWork(from, to, r), out var plan);
        railPreviews.Advance(512);
        if (!ready) { ImGui.TextDisabled("Nyomvonal keresése…"); return; }
        if (plan.Problem != null) { ImGui.TextWrapped(plan.Problem); return; }
        world.Orders.Routes.Add((plan.Tiles, ProcessorColour, true));
        HudTheme.KeyValue("Pályahossz", $"{plan.Tiles.Length} csempe");
        HudTheme.KeyValue("Pálya és szerelvény", $"{plan.Cost:N1} eFt");
        ImGui.TextWrapped("Az építés után külön indíthatod a járatot. Az erdőrészletekhez továbbra is út kell.");
        if (railError != null) ImGui.TextWrapped(railError);
        ImGui.BeginDisabled(world.HasQueuedOrRunningCommands);
        if (ImGui.Button("Vonal megépítése")) {
            world.QueueRailBuild(plan);
            railPending = true;
            railError = null;
        }
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Mégse")) railOrigin = railDestination = -1;
    }
}
