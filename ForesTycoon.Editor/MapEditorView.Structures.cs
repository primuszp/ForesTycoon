using System;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
using Vec4 = System.Numerics.Vector4;

namespace ForesTycoon.Editor;

/// <summary>
/// The scene's starting estate on the map: roads drawn with clicks, sawmills and depots placed with one. The test world
/// is rebuilt after each change, so the map always shows what the game will build.
/// </summary>
internal sealed partial class MapEditorView
{
    private ForestIndustry industry = ForestIndustry.Sawmill;
    private GameFixture gameFixture;
    private int front; // the side the next building looks to, 1 to 4; 0 looks to its road
    private ref StructureTool structureTool => ref context.Ui.Map.StructureTool;
    private ref int roadStart => ref context.Ui.Map.RoadStart;
    private ref string highlighted => ref context.Ui.Map.HighlightedStructure;
    private (Vec2 At, float Cell, int Rows) mapGeometry;
    private ref bool showStructureBuffers => ref context.Ui.Map.ShowStructureBuffers;
    private readonly SlicedPreviewCache<int, RoadTimberSurvey> structureSurveys = new(1, 300);
    private readonly SlicedPreviewCache<int, ForestYearSurvey> estateSurveys = new(1, 90);
    private RoadTimberSurvey structureSurvey;
    private static readonly Vec4 Macadam = new(.92f, .87f, .73f, 1), Asphalt = new(.61f, .68f, .75f, 1),
        Dirt = new(.77f, .52f, .31f, 1), Trail = new(.96f, .63f, .29f, 1);
    private static Vec4 StructureColour(GameWorld world, int tile)
    {
        if (world.Map.IsBuildingTile(tile)) return new(.23f, .23f, .18f, 1);
        if (world.IsWaterTile(tile)) return new(.16f, .34f, .50f, 1);
        return EditorStyle.Dim(world.Forest.HasPhysicalObjects(tile) ? new Vec4(.13f, .24f, .16f, 1)
            : new Vec4(.27f, .30f, .22f, 1), .8f + .4f * world.TileElevation(tile));
    }

    private Vec2 TileCentre(int tile) => mapGeometry.At + new Vec2(tile / mapGeometry.Rows + .5f, tile % mapGeometry.Rows + .5f) * mapGeometry.Cell;

    private void FootprintOutline(ImDrawListPtr draw, int tile, uint colour, float thickness = 2, int side = 2)
    {
        Vec2 min = mapGeometry.At + new Vec2(tile / mapGeometry.Rows, tile % mapGeometry.Rows) * mapGeometry.Cell;
        draw.AddRect(min, min + new Vec2(side, side) * mapGeometry.Cell, colour, 2, ImDrawFlags.None, thickness);
    }

    /// <summary>A thick edge on the side a building looks to, 1 to 4 as in the game.</summary>
    private void FrontEdge(ImDrawListPtr draw, int tile, int side, int front, uint colour)
    {
        if (front == 0) return;
        Vec2 min = mapGeometry.At + new Vec2(tile / mapGeometry.Rows, tile % mapGeometry.Rows) * mapGeometry.Cell, size = new(side * mapGeometry.Cell);
        Vec2 a = front switch { 2 => new(size.X, 0), 3 => new(0, size.Y), _ => default }, b = front switch { 1 => new(size.X, 0), 4 => new(0, size.Y), _ => size };
        draw.AddLine(min + a, min + b, colour, 6);
    }

    private void DrawNetworkTile(GameWorld world, ImDrawListPtr draw, int tile)
    {
        float cell = mapGeometry.Cell;
        bool trail = world.Map.IsSkidTrail(tile);
        bool broken = !trail && world.Map.GetRoadCondition(tile) < world.Tuning[Tune.MinimumServiceCondition];
        uint colour = EditorStyle.U(broken ? HudTheme.Bad : trail ? Trail : world.Map.GetRoadPaving(tile).Surface() switch {
            RoadPaving.Asphalt => Asphalt, RoadPaving.Macadam => Macadam, _ => Dirt
        });
        Vec2 p = TileCentre(tile);
        if (cell < 9) {
            draw.AddRectFilled(p - new Vec2(cell / 2), p + new Vec2(cell / 2), colour);
            return;
        }
        float width = cell * (trail ? .40f : world.Map.HasPassingWidth(tile) ? .95f : .65f);
        Span<int> neighbours = stackalloc int[4];
        int n = world.Map.GetNetworkNeighbours(tile, neighbours);
        draw.AddCircleFilled(p, width / 2, colour);
        for (int i = 0; i < n; i++) {
            Vec2 delta = TileCentre(neighbours[i]) - p;
            draw.AddLine(p, p + delta * .51f, colour, width);
            if (trail) {
                Vec2 rut = new Vec2(delta.Y, -delta.X) * .10f;
                draw.AddLine(p - rut, p + delta * .5f - rut, EditorStyle.U(.47f, .28f, .15f), 1.5f);
                draw.AddLine(p + rut, p + delta * .5f + rut, EditorStyle.U(.47f, .28f, .15f), 1.5f);
            }
        }
        if (!trail && n == 2 && neighbours[0] + neighbours[1] == tile * 2) {
            var dash = (TileCentre(neighbours[0]) - p) * .25f;
            draw.AddLine(p - dash, p + dash, EditorStyle.U(.2f, .2f, .17f, .55f), 2);
        }
    }

    private void DrawEstate(GameWorld world, ImDrawListPtr draw)
    {
        float cell = mapGeometry.Cell;
        if (cell >= 16) {
            var at = mapGeometry.At;
            float side = cell * mapGeometry.Rows;
            for (int i = 1; i < mapGeometry.Rows; i++) {
                var p = at + new Vec2(cell * i, 0);
                draw.AddLine(p, p + new Vec2(0, side), EditorStyle.U(EditorStyle.Hairline));
                p = at + new Vec2(0, cell * i);
                draw.AddLine(p, p + new Vec2(side, 0), EditorStyle.U(EditorStyle.Hairline));
            }
            for (int tile = 0; tile < world.Map.Tiles.Count; tile++) {
                var species = world.TileSpecies(tile);
                if (species == ForestSpecies.None) continue;
                GameIcons.Draw(draw, GameIcons.ForSpecies(species), TileCentre(tile) - new Vec2(cell * .42f), cell * .84f, EditorStyle.U(1, 1, 1, .85f));
            }
        }
        foreach (int tile in world.Map.RoadTiles) DrawNetworkTile(world, draw, tile);
        foreach (int tile in world.Map.SkidTrailTiles) DrawNetworkTile(world, draw, tile);
        void Building(int tile, GameIcon icon, uint colour, int side, int front, bool target = false) {
            FootprintOutline(draw, tile, colour, target ? 4 : 2, side);
            FrontEdge(draw, tile, side, front, colour);
            if (cell >= 10)
                GameIcons.Draw(draw, icon, TileCentre(tile) + new Vec2(cell * ((side - 1) * .5f - .82f)), cell * 1.64f, EditorStyle.U(1, 1, 1));
        }
        foreach (var mill in world.Logistics.Mills)
            Building(mill.TileId, GameIcon.Sawmill, EditorStyle.Selection, (int)Math.Round(Math.Sqrt(mill.Footprint.Length)), mill.Front, mill.AcceptsWood && railwayStart >= 0);
        foreach (var depot in world.Logistics.Depots) Building(depot.TileId, GameIcon.Depot, EditorStyle.U(HudTheme.Info), depot.Hall == null ? Depot.Side : Depot.LotSide, depot.Front);
        foreach (var stack in world.Logistics.Stacks)
            if (stack.Siding != null) FootprintOutline(draw, stack.Tile, EditorStyle.U(Trail), 2, 1);
        foreach (var (tile, site) in world.Logistics.GameFixtures) Building(tile, GameIcon.Deer, EditorStyle.U(Trail), 1, site.Front);
    }

    private void EstatePanel(GameWorld world)
    {
        var calendar = new ForestWorkCalendar(world.Forest.ForestYear);
        var months = CultureInfo.GetCultureInfo("hu-HU").DateTimeFormat;
        EditorStyle.Section($"Birtok · {months.GetMonthName(calendar.Month)}");
        estateSurveys.BeginFrame((world.Logistics, world.Map.NavigationVersion, world.Tuning, world.Forest.EditRevision,
            calendar.Month, world.MaintainedRoadCount, world.Logistics.Compartments.Count));
        bool Request(out ForestYearSurvey survey) => estateSurveys.Request(0, r => ForestYearSurvey.ReadWork(world, r), out survey);
        if (!Request(out var survey)) { estateSurveys.Advance(512); Request(out survey); }
        if (ImGui.BeginTable("estate", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchSame)) {
            void Season(string label, WorkSeason status) => EditorStyle.Fact(label, WorkSeasons.State(status), status.Open ? HudTheme.Good : HudTheme.Muted);
            if (survey != null) {
                Season("Telepítés", survey.Plant);
                Season("Ápolás", survey.Care);
                Season("Gyérítés", survey.Thin);
                Season("Véghasználat", survey.Fell);
            }
            EditorStyle.Fact("Bevétel", $"{world.Income:N1} eFt");
            EditorStyle.Fact("Kiadás", $"{world.Spending:N1} eFt");
            EditorStyle.Fact("Egyenleg", $"{world.Balance:N1} eFt", world.Balance < 0 ? HudTheme.Bad : HudTheme.Parchment);
            ImGui.EndTable();
        }
        if (survey == null) { ImGui.TextDisabled("A birtok felmérése…"); return; }
        if (survey.Disconnected > 0 && ImGui.SmallButton($"{survey.Disconnected} elzárt részlet")) {
            CancelMapGesture();
            mapLayer = MapLayer.Tracks;
            structureTool = StructureTool.Macadam;
            context.Ui.Map.TracksTab = 0;
            selectedTile = survey.IsolatedTile;
        }
        if (mapLayer != MapLayer.Tracks) return;
        EditorStyle.Section("Úthálózat");
        ImGui.TextWrapped($"Fenntartott út {survey.Maintained}/{survey.Roads} csempe");
        if (survey.WorstRoad >= 0 && ImGui.SmallButton($"Leggyengébb út · {Math.Floor(100 * survey.Condition)}%"))
            selectedTile = survey.WorstRoad;
        ImGui.Checkbox("Elérhető faanyag", ref showStructureBuffers);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Az út és a közelítőnyom körüli élő faanyag. Az átfedések egyszer számítanak. A távolságok a Számok oldalon állíthatók.");
        if (showStructureBuffers && structureSurvey != null)
            EditorStyle.Text(HudTheme.Good, HudTheme.Timber(structureSurvey.TotalTimber));
    }

    private void StructureCanvas(GameWorld world, int hovered)
    {
        var draw = ImGui.GetWindowDrawList();
        structureSurveys.BeginFrame((world.Map, world.Map.NavigationVersion, world.Forest.EditRevision, world.Tuning));
        if (showStructureBuffers) {
            if (structureSurveys.Request(0, world.RoadTimberSurveyWork, out var survey)) structureSurvey = survey;
            else structureSurvey = null;
            structureSurveys.Advance(1024);
            if (structureSurvey != null) for (int tile = 0; tile < structureSurvey.Overlay.Length; tile++) {
                if (structureSurvey.Overlay[tile] == 0 || world.Map.IsBuildingTile(tile)) continue;
                Vec2 at = mapGeometry.At + new Vec2(tile / mapGeometry.Rows, tile % mapGeometry.Rows) * mapGeometry.Cell;
                draw.AddRectFilled(at, at + new Vec2(mapGeometry.Cell), structureSurvey.Overlay[tile]);
            }
        }
        DrawEstate(world, draw);
        uint hot = EditorStyle.U(1, 1, 1, 1);
        uint end = EditorStyle.U(0.3f, 0.3f, 0.28f, 1);
        for (int i = 0; i < scene.World.Roads.Count; i++) {
            var r = scene.World.Roads[i]; bool lit = highlighted == "road:" + i;
            float radius = Math.Max(2, mapGeometry.Cell * (lit ? .45f : .22f));
            draw.AddCircleFilled(TileCentre(r.From), radius, lit ? hot : end);
            draw.AddCircleFilled(TileCentre(r.To), radius, lit ? hot : end);
            if (lit) DrawStructureRoute(world, r.From, r.To);
        }
        for (int i = 0; i < scene.World.PassingPlaces.Count; i++) {
            var p = scene.World.PassingPlaces[i];
            draw.AddLine(TileCentre(p.From), TileCentre(p.To), highlighted == "passing:" + i ? hot : EditorStyle.Selection, 2);
        }
        if (highlighted != null) {
            for (int i = 0; i < scene.World.Sawmills.Count; i++)
                if (highlighted == "mill:" + i) FootprintOutline(draw, scene.World.Sawmills[i], hot, 3, scene.World.IndustryKinds.GetValueOrDefault(scene.World.Sawmills[i]).PlotSide());
            for (int i = 0; i < (scene.World.Sidings?.Count ?? 0); i++)
                if (highlighted == "siding:" + i) FootprintOutline(draw, scene.World.Sidings[i], hot, 3, 1);
            foreach (int tile in scene.World.GameFixtures?.Keys.ToArray() ?? [])
                if (highlighted == "fixture:" + tile) FootprintOutline(draw, tile, hot, 3, 1);
            for (int i = 0; i < scene.World.Depots.Count; i++)
                if (highlighted == "depot:" + i) FootprintOutline(draw, scene.World.Depots[i], hot, 3, Depot.Side);
        }
        DrawRailways(world, draw);
        if (ImGui.IsKeyPressed(ImGuiKey.Escape) || ImGui.IsMouseClicked(ImGuiMouseButton.Right)) CancelMapGesture();
        if (structureTool == StructureTool.Railway) { RailwayCanvas(world, hovered, draw); return; }
        bool road = structureTool is StructureTool.Macadam or StructureTool.Asphalt or StructureTool.Dirt or StructureTool.SkidTrail or StructureTool.PassingPlace;
        bool building = structureTool is StructureTool.Sawmill or StructureTool.Depot;
        string problem = null, estimate = null;
        if (road && world.Map.IsValidTileId(roadStart)) {
            draw.AddCircleFilled(TileCentre(roadStart), Math.Max(3, mapGeometry.Cell * .4f), EditorStyle.Selection);
            if (hovered >= 0 && hovered != roadStart) {
                if (structureTool == StructureTool.PassingPlace) {
                    var plan = RoadNetworkPlan.PassingPlace(world, roadStart, hovered, startingEstate: true);
                    DrawStructureRoute(world, plan.From, plan.To, plan.Problem);
                    problem = plan.Problem?.Message;
                    estimate = plan.Summary;
                } else {
                    var found = RouteProblem(world, roadStart, hovered);
                    DrawStructureRoute(world, roadStart, hovered, found);
                    problem = found?.Message;
                }
            }
        }
        if (hovered < 0) return;
        if (building) {
            bool depot = structureTool == StructureTool.Depot;
            int side = depot ? Depot.Side : industry.PlotSide();
            // As in the game: a plant put down at the roadside stands one tile further back, behind its receiving lane.
            if (!depot) hovered = world.PlantSite(hovered, side);
            problem = depot ? world.Logistics.DepotProblem(hovered) : world.Logistics.MillProblem(hovered, industry);
            bool fits = problem == null;
            if (fits && ImGui.IsKeyPressed(ImGuiKey.Tab, false)) front = depot ? world.NextFront(hovered, side, front) : world.NextPlantFront(hovered, side, front);
            int looks = !fits ? 0 : depot ? front : world.PlantLane(hovered, side, front) is > 0 and var lane ? lane : front;
            uint colour = EditorStyle.U(fits ? HudTheme.Good : HudTheme.Bad);
            FootprintOutline(draw, hovered, colour, 3, side);
            FrontEdge(draw, hovered, side, looks, colour);
            ImGui.SetTooltip(fits ? $"{(depot ? "Telephely" : industry.Label())} ide: kattints. Tab: forgatás 90°-kal, a vastag oldal a homlokzat." : problem);
        }
        else if (structureTool == StructureTool.Siding) {
            if (world.Logistics.FindSiding(hovered) is { } plan) {
                foreach (int tile in plan.Tiles) FootprintOutline(draw, tile, EditorStyle.U(HudTheme.Good), 3, 1);
                FootprintOutline(draw, plan.Landing, EditorStyle.U(Trail), 3, 1);
                ImGui.SetTooltip("Kitérős rakodó ide: kattints. A zöld csempéken a kitérő megy, mögötte áll a rakodó.");
            } else ImGui.SetTooltip(problem = SimulationWorld.NoSiding);
        }
        else if (structureTool == StructureTool.GameFixture) {
            // As with the other buildings of a scene, trees in the way are cleared.
            problem = world.Map.IsNetworkTile(hovered) || !world.Map.CanCarrySkidTrail(hovered) ? world.Logistics.GameFixtureProblem(hovered) : null;
            if (ImGui.IsKeyPressed(ImGuiKey.Tab, false)) front = Math.Max(front, 1) % 4 + 1;
            uint colour = EditorStyle.U(problem == null ? HudTheme.Good : HudTheme.Bad);
            FootprintOutline(draw, hovered, colour, 3, 1);
            FrontEdge(draw, hovered, 1, Math.Max(front, 1), colour);
            ImGui.SetTooltip(problem ?? $"{gameFixture.Label()} ide: kattints. Tab: forgatás 90°-kal.");
        }
        else if (estimate != null) ImGui.SetTooltip(estimate + "\n" + (problem ?? "Kattints a kitérő végpontjára."));
        else if (road) ImGui.SetTooltip(roadStart < 0 ? "Kattints az út kezdőcsempéjére."
            : problem ?? "Kattints a végcsempére · jobb gomb / Esc: befejezés");
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left)) StructureClick(world, hovered, problem);
    }

    /// <summary>A click on the map with the current tool: select a tile, extend a road, or place a building where it fits.</summary>
    internal void StructureClick(GameWorld world, int hovered, string problem)
    {
        if (structureTool == StructureTool.Select) { selectedTile = hovered; return; }
        bool road = structureTool is StructureTool.Macadam or StructureTool.Asphalt or StructureTool.Dirt or StructureTool.SkidTrail or StructureTool.PassingPlace;
        if (road) {
            if (roadStart < 0) { roadStart = hovered; return; }
            if (hovered == roadStart) return;
            if (problem != null) { message = problem; return; }
            if (structureTool == StructureTool.PassingPlace) {
                var plan = RoadNetworkPlan.PassingPlace(world, roadStart, hovered, startingEstate: true);
                if (plan.Problem is { } blocked) { message = blocked.Message; return; }
                scene.EditWorld(scene => {
                    scene.PassingPlaces.RemoveAll(p => Math.Min(p.From, p.To) >= plan.From && Math.Max(p.From, p.To) <= plan.To
                        && (p.From - plan.From) % plan.Step == 0 && (p.To - plan.From) % plan.Step == 0);
                    scene.PassingPlaces.Add(new() { From = plan.From, To = plan.To });
                });
                roadStart = -1;
                ApplyScenario(world, $"Kitérő #{plan.From} → #{plan.To} · {plan.Summary}");
                return;
            }
            scene.EditWorld(scene => scene.Roads.Add(new RoadSegment { From = roadStart, To = hovered, Surface = structureTool.ToString() }));
            int from = roadStart; roadStart = hovered; // the next click continues the road from here
            ApplyScenario(world, $"Út: #{from} → #{hovered}. Kattints tovább a folytatáshoz; jobb gomb vagy Esc: befejezés.");
        }
        else if (problem == null) {
            scene.EditWorld(scene => {
                if (structureTool == StructureTool.Siding) { (scene.Sidings ??= new()).Add(hovered); return; }
                if (structureTool == StructureTool.GameFixture) { (scene.GameFixtures ??= new())[hovered] = new(gameFixture, Math.Max(front, 1)); return; }
                if (structureTool == StructureTool.Depot) scene.Depots.Add(hovered);
                else { scene.Sawmills.Add(hovered); scene.IndustryKinds[hovered] = industry; }
                if (front > 0) (scene.BuildingFronts ??= new())[hovered] = front;
            });
            ApplyScenario(world, structureTool == StructureTool.Siding ? "Kitérős rakodó elhelyezve." : structureTool == StructureTool.GameFixture ? $"{gameFixture.Label()} elhelyezve." : structureTool == StructureTool.Sawmill ? $"{industry.Label()} elhelyezve."
                : scene.World.Depots.Count == 1 ? "Telephely a kezdő járműparkkal (processzor, forwarder, rönkszállító)." : "Újabb telephely.");
        }
    }

    private void DrawStructureRoute(GameWorld world, int start, int end, RoadNetworkPlan.RouteProblem? problem = null)
    {
        var draw = ImGui.GetWindowDrawList();
        uint tint = problem == null ? EditorStyle.Selection : EditorStyle.U(HudTheme.Bad);
        int previous = -1;
        foreach (var step in world.Map.BuildRoadPlan(world.Map.Tiles[start], world.Map.Tiles[end])) {
            if (previous >= 0) draw.AddLine(TileCentre(previous), TileCentre(step.TileId), tint, 2);
            previous = step.TileId;
        }
        if (problem is { Tile: >= 0 } at) draw.AddCircleFilled(TileCentre(at.Tile), Math.Max(2, mapGeometry.Cell * .25f), tint);
    }

    private (object Key, RoadNetworkPlan.RouteProblem? Problem) route;
    /// <summary>The simulation's own answer; asked again when the stroke, the world or (machines move) the tick changes.</summary>
    private RoadNetworkPlan.RouteProblem? RouteProblem(GameWorld world, int from, int to)
    {
        var key = (world.Map, from, to, structureTool, world.Map.NavigationVersion, world.Forest.EditRevision, world.Logistics.OrderSiteVersion, world.SimulationTick);
        if (!key.Equals(route.Key)) route = (key, RoadNetworkPlan.Problem(world, from, to,
            structureTool == StructureTool.SkidTrail ? null : Enum.Parse<RoadPaving>(structureTool.ToString())));
        return route.Problem;
    }

    /// <summary>Two tabs: what is saved with the map, and what only happens in the test world.</summary>
    private void StructurePanel(GameWorld world, bool current)
    {
        highlighted = null;
        EditorStyle.Tabs("tracks-tabs", TracksTabs, ref context.Ui.Map.TracksTab);
        if (context.Ui.Map.TracksTab == 0) { StartingEstate(world, current); return; }
        // The test-world actions work on the selected tile, so this tab always selects.
        if (structureTool != StructureTool.Select) { CancelMapGesture(); structureTool = StructureTool.Select; }
        TestWorldEstate(world);
    }
    private static readonly string[] TracksTabs = { "Kezdőpálya", "Tesztvilág" };

    private void StartingEstate(GameWorld world, bool current)
    {
        EditorStyle.Section("Építés a kezdőpályán");
        if (ImGui.BeginTable("structure-tools", 2, ImGuiTableFlags.SizingStretchSame)) {
            void Tool(StructureTool tool, string label, string help) {
                ImGui.TableNextColumn();
                if (ImGui.Selectable(label, structureTool == tool)) { CancelMapGesture(); structureTool = tool; }
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(help);
            }
            Tool(StructureTool.Select, "Kijelölés", "Kattintással kijelölöd a csempét; nem épít.");
            Tool(StructureTool.Macadam, "Makadámút", "Olcsóbb, gyorsabban kopik.");
            Tool(StructureTool.Asphalt, "Aszfaltút", "Drágább, tartósabb.");
            Tool(StructureTool.Dirt, "Földút", "Olcsó épített út. Esőben a talaj korlátozza.");
            Tool(StructureTool.PassingPlace, "Kitérő", "Egyenes földút vagy makadám szélesítése. Kattints a két végpontjára.");
            Tool(StructureTool.Siding, "Kitérős rakodó", "Rakodó saját kitérővel egyenes út mellett: négy csempe hosszan, két csempe mélyen kell hozzá szabad hely.");
            Tool(StructureTool.SkidTrail, "Közelítőnyom", "Az úthálózatból az erdőbe vezető nyom.");
            Tool(StructureTool.Sawmill, "Ipari üzem", "Sík, száraz helyre építhető: a nagy üzemek 3×3, az erőmű 4×4 csempét foglal.");
            Tool(StructureTool.Depot, "Gépudvar", "Az első telephely adja a kezdő járműparkot. 3×3 hely út mellett.");
            Tool(StructureTool.GameFixture, "Vadgazdálkodás", "Magasles, vadetető, sózó egy-egy csempén. Az ott álló fákat a játék eltávolítja.");
            ImGui.EndTable();
        }
        if (ColourSwatch("Erdei kisvasút", RailColour, structureTool == StructureTool.Railway, "rail-tool"))
            BeginRailwayEdit(-1);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("A rakodótól az üzemig külön pálya épül. Az erdőrészletek eléréséhez továbbra is út kell.");
        if (structureTool == StructureTool.Sawmill) IndustryCombo();
        if (structureTool == StructureTool.GameFixture && ImGui.BeginCombo("Létesítmény", gameFixture.Label())) {
            foreach (var kind in Enum.GetValues<GameFixture>()) if (ImGui.Selectable(kind.Label(), kind == gameFixture)) gameFixture = kind;
            ImGui.EndCombo();
        }
        ImGui.PushTextWrapPos(0);
        if (!current) EditorStyle.Text(HudTheme.AmberAccent, world.GenerationPending ? "A tesztvilág épül…" : "Az építéshez frissítsd a tesztvilágot.");
        else if (structureTool == StructureTool.Select)
            EditorStyle.Text(HudTheme.Muted, "Kattints egy csempére: lent látod a rétegeit. Építéshez válassz eszközt.");
        else if (structureTool == StructureTool.PassingPlace)
            EditorStyle.Text(HudTheme.Muted, "Válaszd ki a kitérő két végpontját a meglévő egyenes földúton vagy makadámon.");
        else if (structureTool == StructureTool.Siding)
            EditorStyle.Text(HudTheme.Muted, "Mutass az út melletti csempére: a zöld csempéken megy majd a kitérő.");
        else if (structureTool != StructureTool.Railway)
            EditorStyle.Text(HudTheme.Muted, structureTool is StructureTool.Sawmill or StructureTool.Depot or StructureTool.GameFixture
                ? "A zöld keret szabad helyet jelez. Tab: forgatás, kattintás: építés."
                : "Kattints az út két végpontjára. Folytasd újabb kattintással, vagy zárd le jobb gombbal vagy az Esc billentyűvel.");
        EditorStyle.Text(HudTheme.Muted, "A kezdő építmények ingyenesek.");
        ImGui.PopTextWrapPos();

        RailwayPanel(world, current);
        int additions = scene.World.Roads.Count + scene.World.PassingPlaces.Count + scene.World.Sawmills.Count + scene.World.Depots.Count + (scene.World.Sidings?.Count ?? 0) + (scene.World.GameFixtures?.Count ?? 0);
        EditorStyle.Section($"Kezdőpályába mentve · utak és épületek ({additions})");
        int remove = -1; string removeKind = null;
        void Row(string kind, int i, string text)
        {
            ImGui.AlignTextToFramePadding(); ImGui.TextUnformatted(text);
            if (ImGui.IsItemHovered()) highlighted = kind + ":" + i;
            ImGui.SameLine(Math.Max(ImGui.GetCursorPosX() + 8, ImGui.GetWindowWidth() - 64));
            if (EditorStyle.QuietButton("törlés##" + kind + i, "Eltávolítás a pályáról")) { remove = i; removeKind = kind; }
            if (ImGui.IsItemHovered()) highlighted = kind + ":" + i;
        }
        for (int i = 0; i < scene.World.Depots.Count; i++) Row("depot", i, $"Telephely #{scene.World.Depots[i]}" + (i == 0 ? " · járműpark" : ""));
        for (int i = 0; i < scene.World.Sawmills.Count; i++) Row("mill", i, $"{scene.World.IndustryKinds.GetValueOrDefault(scene.World.Sawmills[i]).Label()} #{scene.World.Sawmills[i]}");
        for (int i = 0; i < (scene.World.Sidings?.Count ?? 0); i++) Row("siding", i, $"Kitérős rakodó #{scene.World.Sidings[i]}");
        foreach (var (tile, site) in scene.World.GameFixtures ?? new()) Row("fixture", tile, $"{site.Kind.Label()} #{tile}");
        for (int i = 0; i < scene.World.Roads.Count; i++)
            Row("road", i, $"{PavingName(scene.World.Roads[i].Surface)} #{scene.World.Roads[i].From} → #{scene.World.Roads[i].To}");
        for (int i = 0; i < scene.World.PassingPlaces.Count; i++)
            Row("passing", i, $"Kitérő #{scene.World.PassingPlaces[i].From} → #{scene.World.PassingPlaces[i].To}");
        if (additions == 0) {
            ImGui.PushTextWrapPos(0);
            EditorStyle.Text(HudTheme.Muted, scene.World.InitialState != null ? "A rögzített utak és épületek megmaradnak. Itt vehetsz fel újakat." : "Még nincs út vagy épület.");
            ImGui.PopTextWrapPos();
        }
        if (removeKind != null) {
            CancelMapGesture();
            if (removeKind == "mill" && scene.World.Railways.Any(line => line.To == scene.World.Sawmills[remove]
                || world.Logistics.MillAt(line.To)?.TileId == scene.World.Sawmills[remove])) {
                message = "Előbb helyezd át vagy töröld az üzemhez tartozó kisvasutat.";
                return;
            }
            if (removeKind == "depot" && scene.World.Railways.Any(line => line.From == scene.World.Depots[remove])) {
                message = "Előbb helyezd át vagy töröld a telephelyről induló kisvasutat.";
                return;
            }
            scene.EditWorld(scene => {
                if (removeKind == "road") scene.Roads.RemoveAt(remove);
                else if (removeKind == "passing") scene.PassingPlaces.RemoveAt(remove);
                else if (removeKind == "siding") scene.Sidings.RemoveAt(remove);
                else if (removeKind == "fixture") scene.GameFixtures.Remove(remove);
                else if (removeKind == "mill") { scene.IndustryKinds.Remove(scene.Sawmills[remove]); scene.BuildingFronts?.Remove(scene.Sawmills[remove]); scene.Sawmills.RemoveAt(remove); }
                else { scene.BuildingFronts?.Remove(scene.Depots[remove]); scene.Depots.RemoveAt(remove); }
            });
            highlighted = null;
            ApplyScenario(world, "Építmény eltávolítva.");
        }
    }

    private void IndustryCombo()
    {
        if (!ImGui.BeginCombo("Üzemtípus", industry.Label())) return;
        foreach (var kind in Enum.GetValues<ForestIndustry>())
            if (ImGui.Selectable(kind.Label(), kind == industry)) industry = kind;
        ImGui.EndCombo();
    }

    private void TestWorldEstate(GameWorld world)
    {
        ImGui.PushTextWrapPos(0);
        EditorStyle.Text(HudTheme.AmberAccent, "Ami itt történik, nem mentődik: csak a tesztvilágban próbálod ki.");
        ImGui.PopTextWrapPos();
        if (selectedTile < 0) EditorStyle.Text(HudTheme.Muted, "Jelölj ki egy csempét a térképen.");
        IndustryCombo();
        if (industry != ForestIndustry.EstateSawmill && selectedTile >= 0 && ImGui.SmallButton("Saját üzem építése a kijelölt csempén"))
            world.QueuePlantInvestment(selectedTile, industry);
        if (selectedTile >= 0 && world.Logistics.StackAt(selectedTile) == null &&
            ImGui.SmallButton($"Sarang kijelölése · #{selectedTile}"))
            world.QueueStackSite(selectedTile, false);
        DepotPanel.Draw(world, editOrders: true);
        foreach (var mill in world.Logistics.Mills)
            if (mill.Kind == ForestIndustry.PaperMill || mill.Works != null) IndustryPanel.Draw(world, mill);
        if (world.SceneProblems.Count > 0) {
            EditorStyle.Section("Nem épült meg");
            ImGui.PushTextWrapPos(0);
            foreach (string problem in world.SceneProblems) EditorStyle.Text(HudTheme.Bad, problem);
            ImGui.PopTextWrapPos();
        }
    }
}
