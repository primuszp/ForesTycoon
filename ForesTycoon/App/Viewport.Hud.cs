using System;
using System.Collections.Generic;
using System.Linq;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.GraphicsLibraryFramework;
using ImGuiNET;
using NVec2 = System.Numerics.Vector2;
using NVec4 = System.Numerics.Vector4;

namespace ForesTycoon
{
    /// <summary>
    /// Game HUD: the calm edge panels of Viewport.Lodge.cs (estate card, ledger, journal, tempo,
    /// verb dock, minimap, season card), the hover inspector, and closable information windows;
    /// every developer function sits in one window behind F12.
    /// </summary>
    sealed partial class Viewport
    {
        private bool showVehicles, showForestry, showGraphics, showDeveloper, showHelp;
        private bool showTerrainStudy;
        private bool terrainPreferenceFailed;
        private TerrainStudyView terrainStudy;
        private bool showEnvironment, showManagement;
        private readonly ManagementView management = new();
        private string ruleModelPath = "";
        private string ruleImportStatus = "";
        private int ecologyRasterLayer, ecologyRasterSelection = -1;
        private int environmentPreset, environmentIntensity = 12, environmentDuration = 90;
        private readonly EnvironmentPanel environmentPanel = new();
        private float toolbarBottom = 60f, toolsTop;
        private NVec2 previousHudSize;
        // Room kept free above the bottom edge for the tempo panel, verb dock and minimap.
        private const float StatusBarHeight = 150f;

        private const double ToastSeconds = 4.5;
        private JournalEntry? recentToast;
        private (ForestryActionResult Action, ForestryAreaSummary Area) lastForestryToast;

        private void ShowToast(string text, NVec4 color, int tile = -1)
        {
            AddJournal(text, color, tile);
            if (color == HudTheme.Bad) presenter.Audio.Raise(GameSounds.Refused);
            recentToast = journal[0];
        }

        // Esc closes an open drop-down list before anything behind it.
        private bool popupOpen, menuPopupOpen, closePopup;

        private void DrawImGui()
        {
            if (imgui == null) return;

            float scale = DpiScale;
            // Last frame's hovered control: ImGui knows it before this frame is laid out.
            bool overControl = ImGui.IsAnyItemHovered();
            imgui.Update(Width, Height, FramebufferWidth, FramebufferHeight, new NVec2(scale, scale), frameClock.DeltaTimeSeconds);
            if (overControl && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) presenter.Audio.Raise(GameSounds.Click);
            (windowsOpenLastFrame, windowsOpenThisFrame) = (windowsOpenThisFrame, windowsOpenLastFrame);
            windowsOpenThisFrame.Clear();
            ImGui.BeginDisabled(worldLoad.Pending);
            haulLabelObstacles.Clear();
            fieldTransform = modelView * projection;

            TrackForestryResult();
            TrackPlacement();
            TrackCrewOrder();
            TrackSeason(); TrackRival();
            TrackMissions(); TrackWater(); TrackIssues(); TrackStalls();
            DrawStatusBar();
            DrawTimeControl();
            DrawMinimap();
            DrawVerbDock();
            DrawJournal();
            if (captureDirectory == null || pinnedTile >= 0) DrawHoverInspector();
            // After the HUD panels, so the compartment label is placed clear of them.
            DrawFieldWork();
            DrawCompartmentTerrain();
            TrackDevelopment(); seasonJump.Update(world);
            DrawVehiclesWindow();
            UpdateOrderOverlay();
            DrawOrderTooltip();
            if (CompartmentPanel.FollowedTree(world) is {} followed) {
                var tree = followed.Tree;
                var point = world.SelectionPoint(tree.TileId, tree.U, tree.V);
                if (WorldToScreen(point, out var screen)) {
                    string state = followed.Outcome ?? $"{tree.Age(followed.Year):0.0} év";
                    PlaceScreenLabel(screen, $"{Capitalize(ForestSpeciesName(tree.Species))} #{tree.Id} · {state}", SelectionStyle.Amber, out _);
                }
            }
            // A held-up truck shows where and why on the ground itself; one label a tile.
            var delays = new System.Collections.Generic.HashSet<int>();
            foreach (var truck in world.Logistics.OwnTrucks)
                if (truck.Vehicle?.Traffic is { RoadDelay: true } held && delays.Add(held.Tile))
                    PlaceWorldLabel(held.Tile, $"Fennakadás · {held.Reason ?? "áll a forgalom"} · {held.Wait:0} s", SelectionStyle.Amber, out _);
            DrawStackLabels();
            DrawRival();
            DrawConfirmations();
            DrawForestryWindow();
            DrawRailwayWindow();
            DrawEnvironmentWindow();
            DrawManagementWindow();
            DrawTreatmentPlan();
            // The map table can start an edit while an unrelated terrain command awaits Enter.
            if (interaction.ActiveTool != TerrainEditTool.Compartment && (management.Selection.Drawing ||
                management.Selection.EditingStems && interaction.ActiveTool != TerrainEditTool.ThinForest))
                SelectTool(TerrainEditTool.Compartment);
            DrawParcelStemWindow();
            DrawCompartmentRegister();
            DrawLandWindow();
            DrawRankingWindow();
            DrawGraphicsWindow();
            if (showTerrainStudy)
            {
                float width = Math.Min(840, Width - 24);
                if (BeginGameWindow("Terepmodell-próba", ref showTerrainStudy, new NVec2((Width - width) / 2, 64), width))
                {
                    (terrainStudy ??= new()).Draw(world);
                    ImGui.End();
                }
            }
            else terrainStudy = null;
            DrawDeveloperWindow();
            DrawDisturbanceTestWindow();
            DrawHelpWindow();
            DrawSeasonCard();
            DrawFirstSteps();
            DrawDevelopmentWindow();
            DrawYearReview();
            DrawMenu();
            popupOpen = menuPage == MenuPage.Closed ? ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup) : menuPopupOpen;
            if (closePopup) { closePopup = false; if (menuPage == MenuPage.Closed) ImGui.SetWindowFocus(null); }
            ImGui.EndDisabled();
            void Notice(string title, string text, string hint = null)
            {
                ImGui.SetNextWindowPos(new NVec2(Width * .5f, Height * .5f), ImGuiCond.Always, new NVec2(.5f));
                ImGui.Begin(title, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse);
                PlainText.Wrapped(text);
                if (hint != null) ImGui.TextUnformatted(hint);
                ImGui.End();
            }
            if (worldLoad.Pending) Notice("Birtok betöltése", world.GenerationPending ? world.GenerationStage : "Az aktuális szimulációs lépés befejezése",
                world.GenerationCanCancel ? "Esc · megszakítás" : null);

            previousHudSize = ImGui.GetIO().DisplaySize;
            imgui.Render();
        }


        internal string NextSceneProject { get; private set; }

        private void DrawGameMenuPopup()
        {
            if (!ImGui.BeginPopup("game-menu")) return;
            ImGui.SeparatorText("Új térkép");
            if (MenuIconItem(GameIcon.Calendar, "Erdőév – a hegyaljai birtok")) {
                NextSceneProject = WorldLoader.ForestYearPath();
                Close();
            }
            if (MenuIconItem(GameIcon.NewMap, "Tölgyes-fuvar – új birtok")) {
                NextSceneProject = WorldLoader.ResolveSceneProjectPath(OakHaulScenario.ScenePath);
                Close();
            }
            if (MenuIconItem(GameIcon.NewMap, "Tölgyes – telepítéstől a malomig")) {
                NextSceneProject = WorldLoader.ResolveSceneProjectPath(OakHaulScenario.PlantingScenePath);
                Close();
            }
            if (MenuIconItem(GameIcon.NewMap, "Új terep (véletlen seed)")) RegenerateTerrain();
            if (ImGui.BeginMenu("Új nagy erdős térkép"))
            {
                if (ImGui.MenuItem("Fenyves és lombos erdő")) RegenerateTerrain(forestPattern: ForestPattern.LargeMixed);
                if (ImGui.MenuItem("Nagy fenyves")) RegenerateTerrain(forestPattern: ForestPattern.LargeSpruce);
                if (ImGui.MenuItem("Nagy lombos erdő")) RegenerateTerrain(forestPattern: ForestPattern.LargeBroadleaf);
                ImGui.EndMenu();
            }
            if (ImGui.BeginMenu("Térképméret"))
            {
                MapSizeMenuItem(64);
                MapSizeMenuItem(128);
                MapSizeMenuItem(256);
                ImGui.EndMenu();
            }
            ImGui.SeparatorText("Mentés");
            if (MenuIconItem(GameIcon.Save, "Gyorsmentés", "Ctrl+S")) QuickSave();
            if (MenuIconItem(GameIcon.Load, "Gyorsbetöltés", "Ctrl+L")) QuickLoad();
            ImGui.Separator();
            if (MenuIconItem(GameIcon.Exit, "Kilépés")) Close();
            ImGui.EndPopup();
        }

        private static bool MenuIconItem(GameIcon icon, string label, string shortcut = null)
        {
            float size = ImGui.GetTextLineHeight() + 2f;
            NVec2 p = ImGui.GetCursorScreenPos();
            bool clicked = ImGui.MenuItem("      " + label, shortcut ?? "");
            GameIcons.Draw(ImGui.GetWindowDrawList(), icon, p, size, GameIcons.Color(HudTheme.Parchment));
            return clicked;
        }

        private void SpeedButton(string id, GameIcon icon, int speed, float size, string title)
        {
            bool active = !simulationClock.IsPaused && Math.Abs(GameSpeed - speed) < 0.001;
            if (HudTheme.IconButton(id, icon, size, active, title, null, "Az erdőnaptár sebessége. A gépek a megszokott tempóban dolgoznak."))
            {
                GameSpeed = speed;
                simulationClock.IsPaused = false;
            }
        }

        private void DrawFastSpeedButton(float size)
        {
            bool active = !simulationClock.IsPaused && GameSpeed >= 16;
            if (HudTheme.IconButton("fast-forward", GameIcon.Faster, size, active,
                $"Erdőnaptár ({GameSpeed:0}×)", null,
                "Első kattintásra 16×, a következőre 48×: az erdő fejlődésének megfigyeléséhez. Nagy terhelésnél az elért gyorsítás kisebb lehet."))
            {
                GameSpeed = active && GameSpeed == 16 ? 48 : 16;
                simulationClock.IsPaused = false;
            }
        }

        private static void WindowToggle(string id, GameIcon icon, ref bool open, float size, string title, string shortcut, string description)
        {
            if (HudTheme.IconButton(id, icon, size, open, title, shortcut, description)) open = !open;
        }

        // ── Contextual tool options (shown in the verb strip) ────────────────
        private void DrawToolOptions(TerrainEditTool tool)
        {
            switch (tool)
            {
                case TerrainEditTool.PlantForest:
                    SpeciesButton(ForestSpecies.Spruce, GameIcon.Spruce, "Lucfenyő", "Gyorsan nő, árnyéktűrő, sűrű állomány. Nedves, hűvös termőhely.");
                    ImGui.SameLine();
                    SpeciesButton(ForestSpecies.Birch, GameIcon.Birch, "Nyír", "Úttörő fafaj: gyors kezdés, rövidebb élet, fényigényes.");
                    ImGui.SameLine();
                    SpeciesButton(ForestSpecies.Oak, GameIcon.Oak, "Tölgy", "Lassú, hosszú életű, értékes faanyag. Szárazságtűrő.");
                    ImGui.SameLine();
                    SpeciesButton(ForestSpecies.Beech, GameIcon.Beech, "Bükk", "Árnyéktűrő, zárt lombkorona, közepes növekedés.");
                    ImGui.SameLine();
                    MoreSpeciesPicker();
                    break;
                case TerrainEditTool.Raise:
                case TerrainEditTool.Lower:
                    ImGui.PushItemWidth(130);
                    int brushSize = interaction.BrushSize;
                    int brushStrength = interaction.BrushStrength;
                    if (ImGui.SliderInt("Méret", ref brushSize, 1, 5)) interaction.BrushSize = brushSize;
                    ImGui.SameLine();
                    if (ImGui.SliderInt("Erő", ref brushStrength, 1, 5)) interaction.BrushStrength = brushStrength;
                    ImGui.PopItemWidth();
                    break;
                case TerrainEditTool.RailTrack:
                case TerrainEditTool.RailStation:
                    DrawRailTools();
                    break;
                case TerrainEditTool.Road:
                    if (interaction.StrokeAnchor >= 0 && world.Map.IsValidTileId(world.HoveredTileId) && accessSite < 0) {
                        DrawRoadEstimate(interaction.StrokeAnchor, world.HoveredTileId);
                        DrawStrokeHints(interaction.IsChaining);
                        break;
                    }
                    if (networkPlan == null && accessSite < 0) {
                        HudTheme.IconText(GameIcon.Road, $"{world.RoadCount} csempe út  ·  Húzással építhetsz, a következő szakasz a végéről folytatódik.");
                        ImGui.SameLine(0, 24);
                        bool chain = interaction.ChainRoads;
                        if (ImGui.Checkbox("Folyamatos építés", ref chain)) interaction.ChainRoads = chain;
                        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Egy szakasz után a következő a végpontjáról indul, mint a városépítőkben. Esc vagy jobb klikk zárja a láncot.");
                        ImGui.SameLine(0, 24);
                    }
                    if (accessSite >= 0) DrawAccess(); else DrawNetworkPlanner();
                    break;
                case TerrainEditTool.PassingPlace:
                    bool removePassing = interaction.RemovePassingPlace;
                    if (ImGui.Checkbox("Kitérő bontása", ref removePassing)) interaction.RemovePassingPlace = removePassing;
                    ImGui.SameLine();
                    if (interaction.IsRoadDragging && world.Map.IsValidTileId(world.HoveredTileId)) {
                        var passing = RoadNetworkPlan.PassingPlace(world, interaction.RoadDragStartTileId, world.HoveredTileId, removePassing);
                        HudTheme.IconText(GameIcon.Macadam, passing.Summary, passing.Problem == null ? HudTheme.Good : HudTheme.Bad);
                        if (passing.Problem is { } problem) PlainText.Wrapped(problem.Message);
                    } else HudTheme.IconText(GameIcon.Macadam, removePassing
                        ? "Húzd végig a bontandó kitérőn. Az út megmarad."
                        : "Húzd végig egyenes földúton vagy makadámon. A két végén egy-egy csempe az átmenet.");
                    break;
                case TerrainEditTool.RoadRemove:
                    HudTheme.IconText(GameIcon.RoadRemove, interaction.IsRoadDragging ? $"{world.RoadPreviewCount} csempe bontás" : $"{world.RoadCount} csempe út");
                    break;
                case TerrainEditTool.RoadMaintenance:
                    bool remove = interaction.RemoveMaintenance;
                    if (ImGui.Checkbox("Megszüntetés", ref remove)) interaction.RemoveMaintenance = remove;
                    ImGui.SameLine();
                    HudTheme.IconText(GameIcon.Calendar, $"{world.MaintainedRoadCount} csempe fenntartva", world.IsMaintainedRoad(world.HoveredTileId) ? HudTheme.Good : null);
                    break;
                case TerrainEditTool.RoadRepair:
                    HudTheme.IconText(GameIcon.RoadRepair, interaction.IsRoadDragging && interaction.RoadDragStartTileId >= 0 && world.HoveredTileId >= 0
                        ? $"~{world.RoadRepairCost(interaction.RoadDragStartTileId, world.HoveredTileId):0} eFt" : "sárga csempe: kopott");
                    break;
                case TerrainEditTool.SkidTrail:
                case TerrainEditTool.SkidTrailRemove:
                    HudTheme.IconText(tool == TerrainEditTool.SkidTrail ? GameIcon.SkidTrail : GameIcon.SkidTrailRemove,
                        interaction.IsRoadDragging ? $"{world.RoadPreviewCount} csempe" : $"{world.SkidTrailCount} csempe nyom");
                    break;
                case TerrainEditTool.Canal:
                    if (!interaction.IsRoadDragging) HudTheme.IconText(GameIcon.Canal, "húzd a víztől a cél felé");
                    else if (world.CanalPreviewValid) HudTheme.IconText(GameIcon.Canal, $"{world.RoadPreviewCount} csempe · ásható", HudTheme.Good);
                    else HudTheme.IconText(GameIcon.Canal, $"{world.RoadPreviewCount} csempe · nincs mit ásni, vagy utat rontana", HudTheme.Bad);
                    break;
                case TerrainEditTool.PlaceStack:
                case TerrainEditTool.RemoveStack:
                    HudTheme.IconText(GameIcon.Timber, $"{world.Logistics.OwnStacks.Count} sarang");
                    if (interaction.ActiveTool != TerrainEditTool.PlaceStack) break;
                    bool siding = interaction.LandingSiding;
                    string noSiding = world.Locked(DevelopmentTree.Yard);
                    if (noSiding != null) world.Graphics.SidingPreview = interaction.LandingSiding = siding = false;
                    ImGui.BeginDisabled(noSiding != null);
                    if (ImGui.Checkbox("Kitérővel", ref siding)) world.Graphics.SidingPreview = interaction.LandingSiding = siding;
                    ImGui.EndDisabled();
                    if (noSiding != null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PlainText.Tooltip(noSiding);
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip("Saját egyirányú út a rakodó előtt: a kocsik nem a közúton állva rakodnak, és nem fordulnak meg. A már meglévő, út menti rakodóra kattintva az kap kitérőt.");
                    if (siding) PlainText.Wrapped(world.SidingPrice(world.HoveredTileId) is { } price ? $"Kitérős rakodó ide: {price:N0} eFt. A rakodó egy csempével hátrébb kerül az úttól." : SimulationWorld.NoSiding);
                    break;
                case TerrainEditTool.ThinForest:
                    int percent = interaction.ThinningPercent;
                    ImGui.SetNextItemWidth(140);
                    if (ImGui.SliderInt("##thinning", ref percent, 10, 50, "%d%% körlap")) {
                        interaction.ThinningPercent = percent;
                        if (management.Selection.Preview != null || management.Selection.Computing)
                            PreviewPickedCompartment(management.SelectedTile, percent);
                    }
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip("Csempénként a megadott körlapösszeg-hányadig jelöli ki a vékonyabb fákat. A vágást a processzor végzi.");
                    DrawParcelPreviewTools();
                    DrawCrewButton();
                    break;
                case TerrainEditTool.HarvestForest:
                    DrawCrewButton();
                    break;
                case TerrainEditTool.Compartment:
                    DrawCompartmentTools();
                    break;
                case TerrainEditTool.PlaceDepot:
                    HudTheme.IconText(GameIcon.Depot, $"3×3 sík, száraz, út mellett · 4 férőhely · {(world.DepotPrice > 0 ? $"{world.DepotPrice:N0} eFt{Left(world.DepotPrice)}" : "az első ingyenes")} · Tab: másik út felé fordítás");
                    break;
                case TerrainEditTool.PlaceParking:
                    HudTheme.IconText(GameIcon.Depot, $"2×2 sík, száraz, a csarnok és út mellett · +4 férőhely · {world.Tuning[Tune.ParkingPrice]:N0} eFt{Left(world.Tuning[Tune.ParkingPrice])} · Tab: másik út felé fordítás");
                    break;
                case TerrainEditTool.Bulldoze:
                    {
                        var filter = interaction.BulldozeFilter;
                        void Flag(string label, BulldozeFilter flag)
                        {
                            bool on = filter.HasFlag(flag);
                            if (ImGui.Checkbox(label, ref on)) filter = on ? filter | flag : filter & ~flag;
                            ImGui.SameLine();
                        }
                        Flag("Fák", BulldozeFilter.Trees); Flag("Utak", BulldozeFilter.Roads); Flag("Nyomok", BulldozeFilter.SkidTrails);
                        Flag("Sarangok", BulldozeFilter.Stacks); Flag("Sín", BulldozeFilter.Rails);
                        Flag("Üzemek", BulldozeFilter.Mills); Flag("Telephelyek", BulldozeFilter.Depots); Flag("Erdészetek", BulldozeFilter.Offices); Flag("Magaslesek, etetők", BulldozeFilter.GameFixtures);
                        ImGui.NewLine();
                        interaction.BulldozeFilter = filter;
                        PlainText.Disabled($"Húzással jelölj ki téglalapot · {world.Tuning[Tune.BulldozeCostPerTile]:N0} eFt/csempe · a fa a terület melletti sarangra kerül · az utolsó telephellyel a járművei is elvesznek · nem vonható vissza");
                        break;
                    }
                case TerrainEditTool.PlaceGameFixture:
                    foreach (var kind in Enum.GetValues<GameFixture>()) {
                        if (ImGui.RadioButton($"{kind.Label()} · {kind.Price():N0} eFt", interaction.GameFixture == kind)) world.Graphics.GameFixture = interaction.GameFixture = kind;
                        if (kind < GameFixture.SaltLick) ImGui.SameLine();
                    }
                    PlainText.Disabled((world.HoveredTileId >= 0 ? world.Logistics.GameFixtureProblem(world.HoveredTileId) : null)
                        ?? "Fátlan csempére állítható · Tab: forgatás 90°-kal · az etető és a sózó mellett a vad mindig talál táplálékot, ezért ott marad");
                    break;
                case TerrainEditTool.PlaceForestryOffice:
                    HudTheme.IconText(GameIcon.Office, $"2×2 sík, száraz, út mellett · {world.Tuning[Tune.ForestryOfficePrice]:N0} eFt{Left(world.Tuning[Tune.ForestryOfficePrice])} · Tab: másik út felé fordítás");
                    ForestryOfficePanel.Draw(world, FollowCar);
                    break;
                case TerrainEditTool.SendVehicle:
                    PlainText.Disabled(SendHint + " Esc: mégse.");
                    break;
                case TerrainEditTool.PlaceSawmill:
                    bool owned = interaction.BuildOwnedPlant || world.Career != null;
                    if (world.Career == null) ImGui.Checkbox("Saját beruházás", ref owned);
                    interaction.BuildOwnedPlant = owned;
                    if (owned && interaction.Industry == ForestIndustry.EstateSawmill) interaction.Industry = ForestIndustry.Sawmill;
                    PlainText.Colored(HudTheme.AmberAccent, interaction.Industry.Label());
                    ImGui.SameLine();
                    if (owned || interaction.Industry >= ForestIndustry.KaolinPit) ImGui.TextUnformatted($"Építés {world.Logistics.PlantPrice(interaction.Industry):N0} eFt{Left(world.Logistics.PlantPrice(interaction.Industry))} · {world.Logistics.Gameplay.Evaluate("industry.buildMaterials")} egység építőanyag · száraz időben {world.Logistics.Gameplay.Evaluate("industry.buildSeconds"):N0} s");
                    world.Graphics.PlantSide = interaction.Industry.PlotSide();
                    PlainText.Disabled($"{interaction.Industry.PlotSide()}×{interaction.Industry.PlotSide()} sík, száraz csempe kell hozzá · Tab: forgatás 90°-kal");
                    int faces = world.PlantLane(world.HoveredTileId, interaction.Industry.PlotSide(), interaction.Front);
                    PlainText.Wrapped(faces > 0 && interaction.Front > 0 && faces != interaction.Front
                        ? "Így csak a közút felé nézhet. A forgatáshoz a telek körül is kell egy sor üres, sík csempe a fogadóútnak."
                        : faces > 0 ? "Saját fogadóúttal épül: a kocsik nem a közúton rakodnak."
                        : $"Itt fogadóút nélkül épülne, a kocsik a közúton állnának. Hagyj az út mellett egy sor üres, sík csempét, {interaction.Industry.PlotSide() + 2} csempe hosszan.");
                    break;
                case TerrainEditTool.TendPlantation:
                    break;
            }
        }

        /// <summary>One click for a marked felling nobody works on: processor, landing, truck and mill are picked for the player.</summary>
        private void DrawCrewButton()
        {
            var waiting = world.Logistics.OwnSites.Find(world.Logistics.AwaitsCrew);
            if (waiting == null && !world.Logistics.LandingAwaitsTruck && !world.Logistics.PileAwaitsForwarder) return;
            string label = waiting != null ? "Brigád indítása" : world.Logistics.PileAwaitsForwarder ? "Kihordó küldése" : "Teherautó küldése";
            if (HudTheme.PrimaryButton(label)) { crewAsked = CrewBusy(); world.QueueDispatchCrew(waiting?.Tiles[0] ?? -1); }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("A kijelölt vágáshoz szabad processzort (vagy ha az nincs, vonszolót a brigádjával), út menti sarangot és teherautót küld. A fa a legközelebbi olyan üzembe megy, amely ezt a választékot fogadja. Ha nincs brigádra váró vágás, a szabad kihordót vagy teherautót küldi a várakozó fáért.");
        }

        /// <summary>What a forestry click or drag would take, read before the click.</summary>
        private string ForestryScope()
        {
            if (interaction.IsForestryDragging && interaction.ForestryDragStartTileId != world.HoveredTileId) return $"Kijelölt terület · {world.ForestryPreviewCount} csempe";
            int tile = world.HoveredTileId;
            if (tile < 0) return "Mutass a terepre.";
            var compartment = world.Logistics.CompartmentAt(tile);
            return compartment != null
                ? $"Kattintás: teljes {compartment.Number}. részlet · {compartment.Tiles.Length} csempe"
                : "Kattintás: 1 csempe · húzással téglalap";
        }

        private void SurfaceButton(RoadPaving surface, GameIcon icon, string label, string description)
        {
            string closed = world.Locked(DevelopmentTree.For(surface));
            if (closed != null) ImGui.PushStyleVar(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * .5f);
            bool clicked = HudTheme.LabeledIconButton(label, icon, interaction.RoadSurface == surface, 30f, closed == null ? description : closed + "\n" + description);
            if (closed != null) ImGui.PopStyleVar();
            if (!clicked) return;
            if (closed != null) OpenDevelopment(DevelopmentTree.For(surface)); else interaction.RoadSurface = surface;
        }

        /// <summary>What a purchase would leave, for the line that names its price.</summary>
        private string Left(double price) => price > 0 ? $" · marad {world.Balance - price:N0} eFt" : "";

        private void SpeciesButton(ForestSpecies species, GameIcon icon, string label, string description)
        {
            if (HudTheme.LabeledIconButton(label, icon, interaction.PlantingSpecies == species, 30f, description))
                interaction.PlantingSpecies = species;
        }

        // Maple, ash, further oaks, pines and shrubs live in a grouped drop-down beside the four classic buttons.
        private void MoreSpeciesPicker()
        {
            var current = interaction.PlantingSpecies;
            bool extra = Array.IndexOf(ForestSpeciesTraits.Playable, current) >= 4;
            ImGui.PushItemWidth(200);
            ImGui.AlignTextToFramePadding();
            if (ImGui.BeginCombo("##species-more", extra ? ForestSpeciesTraits.For(current).Name : "További fajok"))
            {
                int group = -1;
                foreach (var species in ForestSpeciesTraits.Playable)
                {
                    if (Array.IndexOf(ForestSpeciesTraits.Playable, species) < 4) continue;
                    var traits = ForestSpeciesTraits.For(species);
                    int kind = traits.Shrub ? 2 : traits.Conifer ? 1 : 0;
                    if (kind != group)
                    {
                        group = kind;
                        PlainText.Disabled(kind == 0 ? "Lombos fák" : kind == 1 ? "Fenyők" : "Cserjék");
                    }
                    if (ImGui.Selectable($"{traits.Name}##{(int)species}", species == current)) interaction.PlantingSpecies = species;
                    if (ImGui.IsItemHovered()) PlainText.Tooltip($"{traits.Latin}\n{traits.Description}");
                }
                ImGui.EndCombo();
            }
            ImGui.PopItemWidth();
        }

        internal static string WeatherName(WeatherPreset preset) => preset switch
        {
            WeatherPreset.Sunny => "Napos",
            WeatherPreset.Cloudy => "Borult",
            WeatherPreset.Rain => "Eső",
            WeatherPreset.Snow => "Havazás",
            WeatherPreset.Drought => "Aszály",
            _ => "Vihar"
        };

        private static GameIcon WeatherIcon(WeatherPreset preset) => preset switch
        {
            WeatherPreset.Sunny or WeatherPreset.Drought => GameIcon.Sun,
            WeatherPreset.Cloudy => GameIcon.Cloud,
            WeatherPreset.Rain => GameIcon.Rain,
            WeatherPreset.Snow => GameIcon.Cloud,
            _ => GameIcon.Storm
        };

        // ── Toasts ───────────────────────────────────────────────────────────
        private void TrackForestryResult()
        {
            ForestryAreaSummary area = world.LastForestryArea;
            var current = (world.LastForestryAction, area);
            if (current == lastForestryToast) return;
            lastForestryToast = current;
            if (world.LastForestryAction == ForestryActionResult.None) return;

            string text = ForestryActionText(world.LastForestryAction);
            if (area.Thinning is { SurveyedTrees: > 0 } thinning)
                text = thinning.Description;
            if (!area.IsEmpty)
                text += $"  ({area.Applied}/{area.TileCount} csempe" + (area.TimberVolume > 0f ? $", {HudTheme.Timber(area.TimberVolume)})" : ")");
            bool accepted = ForestryActionSucceeded(world.LastForestryAction);
            ShowToast(text, accepted ? HudTheme.Good : HudTheme.Bad, forestryReleaseTile);
            if (accepted) Confirm(forestryReleaseTile);
        }

        // A building or landing click answers at the pointer too: the refusal used to stand only in the fleet panels.
        private (int Tile, int Count)? placed, trailAsked;
        private int PlacedCount() => world.Logistics.OpenMills.Count + world.Logistics.OwnDepots.Count + world.Logistics.Offices.Count + world.Logistics.OwnStacks.Count + world.Logistics.GameFixtures.Count;

        // The crew order answers on screen too: what went out, or what is missing (a trail, a free machine).
        private int? crewAsked;
        private int CrewBusy() => world.Logistics.OwnMachines.Count(m => m.Working) + world.Logistics.OwnTrucks.Count(t => t.OnHaul);

        private void TrackCrewOrder()
        {
            if (crewAsked is not { } before || world.HasQueuedOrRunningCommands) return;
            crewAsked = null;
            ShowToast(world.Logistics.Status, CrewBusy() > before ? HudTheme.Good : HudTheme.Bad);
        }

        private void TrackPlacement()
        {
            if (trailAsked is { } trail && !world.HasQueuedOrRunningCommands) {
                trailAsked = null;
                if (world.SkidTrailCount > trail.Count) ShowToast($"Közelítő nyom kész · {world.SkidTrailCount - trail.Count} új csempe.", HudTheme.Good, trail.Tile);
                else if (world.TrailRefusal is { } refusal) ShowToast(refusal, HudTheme.Bad, trail.Tile);
            }
            if (placed is not { } click || world.HasQueuedOrRunningCommands) return;
            placed = null;
            ShowToast(world.Logistics.Status, PlacedCount() > click.Count ? HudTheme.Good : HudTheme.Bad, click.Tile);
        }

        // ── Hover inspector ──────────────────────────────────────────────────
        private NVec2 inspectionSize = new(310, 184);
        // The tile panel answers only when asked: the Info button (I) turns it on, a click then pins it.
        private bool showInfo;

        private void ToggleInfo() { showInfo = !showInfo; InfoToggled(); }

        private void InfoToggled()
        {
            pinnedTile = -1;
            if (showInfo && interaction.ActiveTool != TerrainEditTool.Inspect) SelectTool(TerrainEditTool.Inspect);
        }

        private void DrawHoverInspector()
        {
            if (!showInfo || interaction.ActiveTool != TerrainEditTool.Inspect) return;
            bool pinned = pinnedTile >= 0;
            if (!pinned && (sceneInput.Button != null || imgui.WantCaptureMouse)) return;
            int tile = pinned ? pinnedTile : world.HoveredTileId;
            if (!world.Map.IsValidTileId(tile) || !WorldToScreen(world.SelectionPoint(tile,.5f,.5f),out var at)) return;
            uint ink = ImGui.GetColorU32(HudTheme.AmberAccent);
            if (!PlaceScreenBox(at, inspectionSize, ink, out var box)) return;
            if (pinned) FieldMarker(at, ink, true);
            ImGui.SetNextWindowPos(new NVec2(box.X,box.Y));
            ImGui.SetNextWindowBgAlpha(.94f);
            ImGui.Begin("##terrain-inspector", PanelFlags | ImGuiWindowFlags.NoInputs);
            var parcel = world.Logistics.CompartmentAt(tile);
            string title = parcel != null ? world.Logistics.CompartmentName(parcel.Number) : world.Map.IsWaterTile(tile) ? "Víz" : "Terep";
            PlainText.Colored(HudTheme.AmberAccent, $"{title}  ·  #{tile}");
            DrawTileDetails(tile);
            ImGui.Separator();
            PlainText.Disabled(pinned ? "Rögzítve  ·  Esc feloldja" : "Kattintással rögzítheted  ·  I: infó ki");
            inspectionSize = ImGui.GetWindowSize();
            ImGui.End();
        }

        private void DrawTileDetails(int tile)
        {
            bool hasStand = world.TryGetForestStand(tile, out ForestStand stand);
            bool planted = world.TryGetPlantationStatus(tile, out var plot);
            bool road = world.IsRoadTile(tile);
            bool trail = world.IsSkidTrail(tile);
            float groundTimber = world.Forest.IndividualTrees.TryGet(tile, out var groundPatch) ? groundPatch.Depot : 0;
            if (trail)
            {
                float wear = world.GetSkidTrailWear(tile);
                HudTheme.IconText(GameIcon.SkidTrail, "Közelítő nyom", HudTheme.AmberAccent);
                HudTheme.KeyValue("Keréknyom", wear < 0.05f ? "még nem járt rajta gép" : wear < 0.4f ? $"sekély ({wear:P0})" : $"mély, sáros ({wear:P0})");
                ImGui.Separator();
            }
            if (road || trail) DrawRoadBufferInfo(tile);
            if (road)
            {
                bool asphalt = world.GetRoadPaving(tile).Surface() == RoadPaving.Asphalt;
                float condition = world.GetRoadCondition(tile);
                HudTheme.IconText(asphalt ? GameIcon.Road : GameIcon.Macadam, RoadCosts.Name(world.GetRoadPaving(tile)) + (world.Map.IsPassingPlace(tile) ? " · kitérő" : ""), HudTheme.AmberAccent);
                HudTheme.KeyValue("Állapot", $"{condition:P0}" + (condition < 0.5f ? " · javítandó" : ""));
            }
            if (groundTimber > 0) HudTheme.KeyValue("Kivágott faanyag", $"{HudTheme.Timber(groundTimber)} · elszállításra vár");
            if (hasStand)
            {
                HudTheme.IconText(SpeciesIcon(stand.Species), Capitalize(ForestSpeciesName(stand.Species)), HudTheme.AmberAccent);
                HudTheme.KeyValue("Kor", $"{stand.AgeYears:F1} év");
                HudTheme.KeyValue("Egészség", $"{stand.Health:P0}");
                HudTheme.KeyValue("Faanyag", $"{ForestSystem.TimberCubicMetres(stand):F1} m³");
            }
            if (planted)
            {
                ImGui.SeparatorText("Erdőtelepítés");
                HudTheme.KeyValue("Terület", $"#{plot.Plantation.AreaId} · {Capitalize(ForestSpeciesName(plot.Plantation.Species))}");
                HudTheme.KeyValue("Telepített tőszám", $"{plot.Plantation.InitialTrees} db/csempe");
                HudTheme.KeyValue("Jelenlegi élő tőszám", $"{plot.Living} db/csempe");
                HudTheme.KeyValue("Látható holtfa", $"{plot.Dead}");
                if (plot.Living > 0)
                {
                    HudTheme.KeyValue("Fény", $"{plot.Resources.Light:P0}");
                    HudTheme.KeyValue("Vízellátás", $"{plot.Resources.Water:P0}");
                    HudTheme.KeyValue("Növőtér", $"{plot.Resources.Space:P0}");
                }
            }
            if (world.Soils != null) HudTheme.KeyValue("Talaj", world.Soils.Profile(tile).Name);
            if (world.Environment is { } environment && tile < environment.CellCount) {
                var cell = environment.Cell(tile);
                HudTheme.KeyValue("Gyökérzóna", $"{cell.Soil:0.#} / {cell.Capacity:0} mm");
                HudTheme.KeyValue("Felszíni víz", $"{cell.Surface:0.##} mm");
                HudTheme.KeyValue("Növekedés (víz)", $"{cell.GrowthFactor:P0}");
            }
        }

        private static GameIcon SpeciesIcon(ForestSpecies species) => GameIcons.ForSpecies(species);

        private static string Capitalize(string text) => string.IsNullOrEmpty(text) ? text : char.ToUpper(text[0]) + text[1..];

        // ── Information windows ──────────────────────────────────────────────
        // One window per screen side (left, centre, right): the one opened last owns the side and the others close,
        // so windows never stack on top of each other or of the journal.
        private readonly Dictionary<int, string> windowSides = new();
        private HashSet<string> windowsOpenLastFrame = new(), windowsOpenThisFrame = new();

        private bool BeginGameWindow(string title, ref bool open, NVec2 defaultPosition, float width)
        {
            if (!open) return false;
            int side = defaultPosition.X < Width * .3f ? 0 : defaultPosition.X > Width * .55f ? 2 : 1;
            if (!windowsOpenLastFrame.Contains(title)) windowSides[side] = title;
            else if (windowSides.TryGetValue(side, out var owner) && owner != title) { open = false; return false; }
            windowsOpenThisFrame.Add(title);
            // Every opening places the window at its side's anchor; a remembered position would break the one-per-side layout.
            ImGui.SetNextWindowPos(defaultPosition, previousHudSize == ImGui.GetIO().DisplaySize ? ImGuiCond.Appearing : ImGuiCond.Always);
            ImGui.SetNextWindowSize(new NVec2(width, 0), ImGuiCond.FirstUseEver);
            // Auto-resize measures wrapped text unwrapped: cap the width, or a long line pushes the window off screen.
            ImGui.SetNextWindowSizeConstraints(new NVec2(width * 0.8f, 0),
                new NVec2(Math.Min(Width - 16f, width * 1.25f), Math.Max(200f, Math.Min(toolsTop, Height - StatusBarHeight) - defaultPosition.Y - 8f)));
            bool visible = ImGui.Begin(title, ref open, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse);
            if (!visible) { ImGui.End(); return false; }
            // A window grown by its content (or a smaller screen) is pulled back inside the screen.
            NVec2 position = ImGui.GetWindowPos(), size = ImGui.GetWindowSize();
            var inside = new NVec2(Math.Clamp(position.X, 8f, Math.Max(8f, Width - size.X - 8f)), Math.Clamp(position.Y, 8f, Math.Max(8f, Height - size.Y - 8f)));
            if (inside != position) ImGui.SetWindowPos(inside);
            return true;
        }

        // ── Fleet: every vehicle with its work, Send / Home / Show ───────────
        private int sendVehicleId = -1, sendSource = -1;
        private bool sendTruck;
        private bool SendingProcessor => SendMachine?.Kind == ForestMachineKind.Harvester;
        private bool SendingSkidder => SendMachine?.Skidder == true;
        internal string SendHint => sendVehicleId < 0 ? "" : SendingSkidder ? "Válaszd ki a jelölt vágást: a brigád kitermeli, és a rakodóra hordja." : sendSource < 0
            ? SendingProcessor ? "1/2 · Válaszd ki a kijelölt vágásterületet." : "1/2 · Válaszd ki a rakodót, ahonnan felveszi a fát."
            : SendingProcessor ? "2/2 · Válaszd ki a fogadó sarangot vagy üzemet." : "2/2 · Válaszd ki a lerakás helyét vagy az üzemet.";

        private void BeginSend(int id, bool truck)
        {
            sendVehicleId = id; sendTruck = truck; sendSource = -1;
            SelectTool(TerrainEditTool.SendVehicle);
            focusedActor = (id, truck);
            ShowToast(SendHint, HudTheme.Info);
        }

        /// <summary>A click of the send tool: the processor's site, or a forwarder/truck's source and then its destination.</summary>
        private void SendTargetPicked(int tile)
        {
            if (sendVehicleId < 0) return;
            var state = CheckPick(tile, out var reason);
            if (state == OrderTargetState.Pending) return;
            if (state == OrderTargetState.Invalid) { ShowToast(string.IsNullOrEmpty(reason) ? "Ide nem küldhető." : reason, HudTheme.Bad, tile); return; }
            hoverCheck = (-1, OrderTargetState.Pending, null);
            if (SendingSkidder) sendSource = tile;   // the game chooses its landing
            else if (sendSource < 0) { sendSource = tile; ShowToast(SendHint, HudTheme.Info); return; }
            world.QueueSendVehicle(sendVehicleId, sendSource, SendingSkidder ? -1 : tile, sendTruck);
            ShowToast("Megbízás kiadva.", HudTheme.Good, tile);
            Confirm(tile);
            SelectTool(TerrainEditTool.Inspect);
            focusedActor = (sendVehicleId, sendTruck);
            sendVehicleId = sendSource = -1;
        }

        private void FleetButtons(string key, int id, bool truck, bool atHome, Vector3? position, bool wait)
        {
            ImGui.PushID(key + id);
            if (ImGui.SmallButton("Utasítás")) BeginSend(id, truck);
            if (ImGui.IsItemHovered()) PlainText.Tooltip(truck || world.Logistics.OwnMachines.Find(m => m.Id == id)?.Kind != ForestMachineKind.Harvester
                ? "1. Rakodó · 2. Lerakóhely vagy üzem" : "1. Vágásterület · 2. Fogadó sarang vagy üzem");
            ImGui.SameLine();
            ImGui.BeginDisabled(atHome);
            if (ImGui.SmallButton("Haza")) world.QueueSendHome(id, truck);
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(position == null);
            if (ImGui.SmallButton("Mutasd") && position != null) {
                SelectTool(TerrainEditTool.Inspect);
                FocusOn(position.Value, Math.Max(zoom, 35));
                focusedActor = (id, truck);
            }
            ImGui.EndDisabled();
            ImGui.SameLine();
            bool selected = focusedActor == (id, truck);
            if (ImGui.SmallButton(selected ? "Elrejtés" : "Útvonal")) {
                SelectTool(TerrainEditTool.Inspect);
                focusedActor = selected ? null : (id, truck);
            }
            int choice = wait ? 1 : 0;
            ImGui.SetNextItemWidth(125);
            if (ImGui.Combo("Ha elfogy a fa", ref choice, "Hazatér\0Várakozik\0"))
                world.QueueRepeatHaul(id, choice == 1, machine: !truck);
            ImGui.PopID();
        }

        // One status line: broken machines say when the mechanic finishes, parked worn ones that they are serviced.
        private static void StatusLine(VehicleUpkeep upkeep, bool parked, string state, NVec4 colour)
        {
            if (upkeep.Broken) PlainText.Colored(HudTheme.Bad, $"elromlott – a szerelő {upkeep.RepairLeft:F0} mp múlva végez");
            else PlainText.Colored(colour, parked && upkeep.Wear > 0.001f ? "szervizben a telephelyen" : state);
            UpkeepLine(upkeep);
        }

        private static void CargoBar(Vehicle vehicle)
        {
            float fill = vehicle.CargoCapacity > 0 ? (float)(vehicle.CargoAmount / vehicle.CargoCapacity) : 0f;
            ImGui.PushStyleColor(ImGuiCol.PlotHistogram, new NVec4(0.67f, 0.47f, 0.26f, 1f));
            ImGui.ProgressBar(fill, new NVec2(-1, ImGui.GetTextLineHeight()), $"{HudTheme.Timber(vehicle.CargoAmount)} / {vehicle.CargoCapacity:F0} m³");
            ImGui.PopStyleColor();
        }

        // On a road route: speed, mass and consumption.
        private static void SpeedLine(Vehicle vehicle)
        {
            if (vehicle?.RoadRoute == null) return;
            string fuel = vehicle.FuelPer100Km > 0 ? $"{vehicle.FuelPer100Km:F0} l/100 km" : "–";
            PlainText.Disabled($"{vehicle.DrivingSpeed * vehicle.MetresPerTile * 3.6:F0} km/h · {vehicle.Mass / 1000:F1} t · {fuel}");
        }

        private static string ParkingStatus(Depot home, int bay) => bay < 0 ? "a gépszínben" : $"{(home.Hall == null ? "udvar" : "parkoló")} · {bay + 1}. állás";

        private void FleetMachineRowBody(ForestMachine machine)
        {
            bool processor = machine.Kind == ForestMachineKind.Harvester;
            bool home = !machine.Working && machine.AtHome;
            string state = machine.Home?.Move.Machine == machine.Id ? machine.Home.Move.Status :
                machine.Passing != null ? "álló járművet kerül" : !machine.Working
                ? (home ? ParkingStatus(machine.Home, world.Logistics.ParkingBay(machine)) : machine.State == ForestMachineState.Driving ? "hazafelé tart" : "vár")
                : machine.State switch
                {
                    _ when machine.Site != null && machine.Skidder => MachineWaitReason(machine) ?? (machine.HomeRequested ? "hazahívva" : ForestryLogistics.SkidderStatus(machine)),
                    ForestMachineState.Driving when machine.PathBlocked => MachineWaitReason(machine),
                    ForestMachineState.Driving => machine.HomeRequested ? "hazahívva" : machine.Cargo > 0.01f ? "visz a célhoz" : processor ? "úton a fához" : "úton a saranghoz",
                    ForestMachineState.Felling => "dönt és darabol",
                    ForestMachineState.Loading => "rakodik",
                    ForestMachineState.Unloading => MachineWaitReason(machine) ?? (processor && machine.Target == null ? "lerak az üzemnél" : "lerak a sarangra"),
                    _ => MachineWaitReason(machine) ?? "vár"
                };
            HudTheme.IconText(processor ? GameIcon.Harvest : GameIcon.Forwarder, $"{machine.Name} #{machine.Id}");
            ImGui.SameLine();
            StatusLine(machine.Upkeep, home, state, home ? HudTheme.Muted : MachineWaitReason(machine) != null ? HudTheme.AmberAccent : HudTheme.Good);
            if (machine.Cargo > 0.01f)
                ImGui.ProgressBar(machine.CargoFill, new NVec2(-1, ImGui.GetTextLineHeight()), $"{HudTheme.Timber(machine.Cargo)} / {machine.Capacity:F0} m³");
            string origin = machine.Site is { } site ? $"Vágás #{site.Tiles[0]}" : "Kijelölt fák";
            string order = machine.Skidder && machine.Site != null ? $"{origin} → {DestinationName(machine.Destination)}" : processor
                ? (machine.Target != null ? $"{origin} → {world.Logistics.StackName(machine.Target)}" : machine.Destination >= 0 ? $"{origin} → {DestinationName(machine.Destination)}" : "")
                : (machine.Source != null ? $"Sarang #{machine.Source.Id} → {DestinationName(machine.Destination)}" : "");
            PlainText.Disabled((order.Length > 0 ? order + " · " : "") + $"{machine.FuelUsed:F0} l gázolaj");
            Vector3? at = machine.AtHome ? machine.Home.Position : world.TryGetTileCenter(machine.Tile, out var c) ? c : null;
            FleetButtons("m", machine.Id, false, !machine.Working, at, machine.WaitWhenEmpty);
        }

        private void FleetTruckRowBody(FleetTruck truck)
        {
            var vehicle = truck.Vehicle;
            (string state, NVec4 color) = truck.Phase switch
            {
                _ when truck.Manoeuvring || vehicle != null && RuntimeHud.TrafficStatus(vehicle) != null => VehicleStatus(vehicle),
                TruckPhase.Parked => (ParkingStatus(truck.Home, world.Logistics.ParkingBay(truck)), HudTheme.Muted),
                TruckPhase.ToWork when vehicle?.AtDepotGate == true => (vehicle.Traffic.Reason ?? "kiállásra vár", HudTheme.AmberAccent),
                TruckPhase.ToWork => ("úton a rakodóhoz", HudTheme.Info),
                TruckPhase.ToHome => ("hazafelé tart", HudTheme.Muted),
                _ => truck.HomeRequested ? ("hazahívva: leadja a rakományt", HudTheme.AmberAccent) : VehicleStatus(vehicle)
            };
            HudTheme.IconText(GameIcon.Truck, $"{truck.Name} #{truck.Id}");
            ImGui.SameLine();
            StatusLine(truck.Upkeep, truck.Phase == TruckPhase.Parked, state, color);
            if (vehicle != null && truck.Phase == TruckPhase.Working) CargoBar(vehicle);
            SpeedLine(vehicle);
            Vector3? at = null;
            if (vehicle != null && !vehicle.AtDepotGate) { vehicle.GetSegment(vehicle.RoutePosition, out int from, out _, out _); if (world.TryGetTileCenter(from, out var c)) at = c; }
            else at = truck.Home.Position;
            if (truck.Source != null) PlainText.Disabled($"Sarang #{truck.Source.Id} → {DestinationName(truck.Destination)}");
            FleetButtons("t", truck.Id, true, truck.Phase is TruckPhase.Parked or TruckPhase.ToHome, at, truck.RepeatHaul);
        }

        // Wear as a bar that turns amber then red; breakdowns so far.
        private static void UpkeepLine(VehicleUpkeep upkeep)
        {
            var colour = upkeep.Wear < 0.4f ? new NVec4(0.45f, 0.7f, 0.35f, 1) : upkeep.Wear < 0.7f ? new NVec4(0.9f, 0.68f, 0.25f, 1) : new NVec4(0.88f, 0.32f, 0.26f, 1);
            ImGui.PushStyleColor(ImGuiCol.PlotHistogram, colour);
            ImGui.ProgressBar(upkeep.Wear, new NVec2(-1, 8), "");
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered())
                PlainText.Tooltip($"Kopás: {upkeep.Wear:P0}. A kopott gép többet fogyaszt, lassabban dolgozik, és gyakrabban romlik el.\n" +
                    $"Meghibásodások eddig: {upkeep.Breakdowns}. A telephelyen szervizelik.");
        }

        private string DestinationName(int tile)
        {
            var logistics = world.Logistics;
            if (logistics.MillAt(tile) != null) return "fűrészmalom";
            var stack = logistics.StackAt(tile);
            return stack != null ? world.Logistics.StackName(stack) : "új sarang";
        }

        // Vehicles without a fleet truck, such as the industry freight carriers.
        private void OtherVehicleRows()
        {
            foreach (var vehicle in world.Vehicles)
            {
                if (world.Logistics?.Trucks.Exists(t => t.Vehicle == vehicle) == true) continue;
                (string status, NVec4 color) = VehicleStatus(vehicle);
                HudTheme.IconText(GameIcon.Truck, $"#{vehicle.Id}");
                ImGui.SameLine();
                PlainText.Colored(color, status);
                CargoBar(vehicle);
                SpeedLine(vehicle);
            }
        }

        private (string, NVec4) VehicleStatus(Vehicle vehicle)
        {
            if (vehicle.RouteBlocked) return ("Útkapcsolatra vár", HudTheme.Bad);
            if (vehicle.Traffic.YardBlocked) return (vehicle.Traffic.Reason, HudTheme.AmberAccent);
            if (vehicle.FleetOwner is { Manoeuvring: true } truck) return (truck.Home.Move.Status, HudTheme.Info);
            if (RuntimeHud.TrafficStatus(vehicle) is { } traffic)
                return (traffic, vehicle.Traffic.Wait > 0 ? HudTheme.AmberAccent : HudTheme.Info);
            return vehicle.TransportState switch
            {
                VehicleTransportState.Waiting => (WaitReason(vehicle), HudTheme.AmberAccent),
                _ when vehicle.FleetOwner is { } unit && world.Logistics.AwaitsLoader(unit) => ("A rakodógépre vár", HudTheme.AmberAccent),
                VehicleTransportState.Loading => ("Rakodik", HudTheme.Info),
                VehicleTransportState.Unloading => ("Lerakodik", HudTheme.Info),
                VehicleTransportState.Returning => ("Üres visszaút", HudTheme.Muted),
                _ => vehicle.CargoAmount > 0 ? ("Rakott menet", HudTheme.Good) : ("Üres menet", HudTheme.Muted)
            };
        }

        /// <summary>The known reason a loading truck stands still, in the player's words.</summary>
        private string WaitReason(Vehicle vehicle)
        {
            var truck = vehicle.FleetOwner;
            if (truck?.Source == null) return "Faanyagra vár";
            if (world.Logistics.TruckHeld(truck)) return "Vár: a szabályprojekt most nem engedi";
            if (world.Logistics.ForwarderAt(vehicle.Route[0])) return "A forwarderre vár a rakodónál";
            if (truck.AwaitsLoad) return $"A #{truck.Source.Id} sarangnál érdemi rakományra vár · {truck.Source.Volume:0} / {vehicle.CargoCapacity * ForestryLogistics.WorthwhileLoad:0} m³";
            if (world.Logistics.AvailableFor(truck) <= 0) return $"A #{truck.Source.Id} sarangnál elszállítható fára vár";
            return "Rakodásra vár";
        }

        /// <summary>Why a working processor or forwarder stands still, when the simulation knows it; null while it works.</summary>
        private string MachineWaitReason(ForestMachine machine)
        {
            if (!machine.Working) return null;
            var logistics = world.Logistics;
            if (machine.Skidder && machine.Site != null) return SkidderWaitReason(machine);
            if (machine.PathBlocked)
                return machine.State == ForestMachineState.Driving ? "vár: megszakadt előtte a nyom vagy az út"
                    : machine.Kind == ForestMachineKind.Harvester ? (machine.Target != null ? $"vár: nem jut vissza a #{machine.Target.Id} sarangjához" : "vár: nem jut el az üzemhez")
                    : machine.Cargo > 0.01f ? $"vár: nincs járható út ide: {DestinationName(machine.Destination)}"
                    : $"vár: nincs járható út a #{machine.Source.Id} sarangig";
            if (machine.Kind == ForestMachineKind.Harvester) {
                if (machine.State != ForestMachineState.Parked) return null;
                if (machine.Target is { FreeSpace: <= 0 } full) return $"vár: megtelt a #{full.Id} sarang";
                return ClosedSeason() is {} month ? $"vár: a vágási idény zárva (nyitás: {month})"
                    : machine.HasWork ? "vár" : "vár: nincs elérhető jelölt fa";
            }
            var destination = logistics.StackAt(machine.Destination);
            if (destination is { FreeSpace: <= 0 } && machine.State is ForestMachineState.Parked or ForestMachineState.Unloading)
                return $"vár: megtelt a #{destination.Id} rakodó";
            if (machine.State != ForestMachineState.Parked) return null;
            if (machine.Source.Available(machine.DestinationGrade) > 0) return "vár";
            return machine.SourceFed ? $"vár, amíg gyűlik a fa a #{machine.Source.Id} sarangon"
                : $"vár: a #{machine.Source.Id} sarangra nem hord fát senki";
        }

        private string SkidderWaitReason(ForestMachine machine)
        {
            if (machine.PathBlocked) return machine.State == ForestMachineState.Driving ? "vár: megszakadt előtte a nyom vagy az út"
                : machine.Cargo > .01f ? $"vár: nincs járható út ide: {DestinationName(machine.Destination)}" : "vár: nincs járható nyom a vágásig";
            return world.Logistics.SkidderWait(machine);
        }

        /// <summary>The month the marked trees may next be cut, while no marked site is in season; null when felling is open.</summary>
        private string ClosedSeason()
        {
            var (_, _, thin, fell) = ForestYearSurvey.Seasons(world);
            if (world.Logistics.OwnSites.Count == 0 || world.Logistics.OwnSites.Exists(s => (s.Thinning ? thin : fell).Open)) return null;
            int month = (world.Logistics.OwnSites[0].Thinning ? thin : fell).NextMonth;
            return month == 0 ? "nincs" : WorkSeasons.MonthNames[month - 1];
        }

        // Survey the estate with the stall check, but read a tracked truck's current
        // state when drawing. Several transfers can finish between two checks.
        private string firstLoadStep;
        private FleetTruck firstLoadTruck;

        private string FirstLoadStep(out FleetTruck tracking)
        {
            tracking = null;
            var l = world.Logistics;
            if (world.Tuning[Tune.ForestWorkReach] > 0 && world.Career == null) return null;
            bool felled = l.OwnStacks.Exists(s => s.Volume > 1);
            string closed = !felled && ClosedSeason() is {} month ? $"A vágási idény zárva (nyitás: {month}). Addig építs utat, vagy telepíts erdőt." : null;
            if (l.OpenMills.Count == 0) return "Építs fűrészmalmot út mellé: Épít · Üzemek.";
            if (l.OwnDepots.Count == 0) return "A gépeknek telephely kell út mellé: Épít · Telephely és erdészet.";
            if (l.OwnSites.Exists(l.AwaitsCrew)) return "Indítsd el a munkát: Termel · Kitermelés · Brigád indítása.";
            if (l.PileAwaitsForwarder) return "Szabad kihordód van, az erdei rakás kihordásra vár: Termel · Kitermelés · Kihordó küldése.";
            if (l.LandingAwaitsTruck) return "Szabad teherautód van, a rakodón fa vár fuvarra: Termel · Kitermelés · Teherautó küldése.";
            bool idle = world.Career != null && l.OwnSites.Count == 0 && l.OwnMachines.Exists(m => m.Skidder && !m.Working && !m.HomeRequested);
            // Later on only the long wait and an idle crew need a word.
            if (idle && (world.DeliveredTimber > 0 || l.OwnTrucks.Exists(t => t.OnHaul))) return closed ?? "Szabad brigádod van. Jelöld ki a következő vágást: Termel · Kitermelés.";
            if (world.DeliveredTimber > 0)
                return closed ?? (felled || l.OwnMachines.Exists(m => m.Working) || l.OwnTrucks.Exists(t => t.OnHaul) ? null
                    : "A brigád végzett. Telepítsd újra a tarvágást (Gondoz · Ültetés), és jelöld ki a következő vágást (Termel · Kitermelés).");
            if (l.OwnSites.Count == 0 && !felled) return "Jelöld ki a kivágandó fákat: Termel · Kitermelés.";
            if (closed != null) return closed;
            var truck = l.OwnTrucks.Find(t => t.OnHaul);
            if (truck == null) return "Indíts teherautót a sarangtól a malomhoz: Szállít · A–B járat.";
            tracking = truck;
            return null;
        }

        private string CurrentLoadStep()
        {
            if (firstLoadTruck is not { OnHaul: true, Vehicle: { } vehicle } || world.DeliveredTimber > 0) return firstLoadStep;
            var (status, _) = VehicleStatus(vehicle);
            return $"Rönkszállító #{firstLoadTruck.Id} · {status}. A Járművek (V) ablakban követheted.";
        }

        // ── Stalls: a truck waiting or cut off for a minute of game time gets one journal row until it moves again ──
        // The tile under the pointer when a forestry gesture ended: where its result is confirmed.
        private int forestryReleaseTile = -1;
        private const double StallSeconds = 60;
        private readonly Dictionary<int, double> stalledSince = new();
        private double nextStallCheck;

        private void TrackStalls()
        {
            double now = frameClock.TotalTimeSeconds;
            if (now < nextStallCheck || world.Environment == null || world.Logistics == null) return;
            nextStallCheck = now + 2;
            firstLoadStep = FirstLoadStep(out firstLoadTruck);
            TrackFire();
            double time = world.Environment.Time;
            // True once the row has stood still for a minute; a moving one loses its journal row.
            bool Stalled(int id, string key, bool stalled)
            {
                if (!stalled) { stalledSince.Remove(id); journal.RemoveAll(e => e.Key == key); return false; }
                if (!stalledSince.TryGetValue(id, out double since)) stalledSince[id] = since = time;
                return time - since >= StallSeconds;
            }
            foreach (var truck in world.Logistics.OwnTrucks)
            {
                var vehicle = truck.Vehicle;
                string key = "stall:" + truck.Id;
                if (!Stalled(truck.Id, key, vehicle != null && truck.Phase == TruckPhase.Working
                    && (vehicle.RouteBlocked || vehicle.TransportState == VehicleTransportState.Waiting))) continue;
                var (reason, colour) = VehicleStatus(vehicle);
                AddJournal($"Rönkszállító #{truck.Id} · {reason}", colour, truck.Source?.Tile ?? -1, key);
            }
            foreach (var machine in world.Logistics.OwnMachines)
            {
                string key = "stall:m" + machine.Id, reason = MachineWaitReason(machine);
                // Machines share the table with trucks under negative ids.
                if (!Stalled(-machine.Id - 1, key, reason != null)) continue;
                string name = machine.Name;
                AddJournal($"{name} #{machine.Id} · {reason}", HudTheme.AmberAccent, machine.Tile, key);
            }
        }

        /// <summary>A burning forest keeps one row at the top of the journal; clicking it sends the parked fire engine.</summary>
        private void TrackFire()
        {
            const string key = "fire";
            var fires = world.Disasters.Fires;
            if (fires.Count == 0 || journal.FindIndex(e => e.Key == key) > 0) journal.RemoveAll(e => e.Key == key);
            if (fires.Count == 0) return;
            var trucks = world.Disasters.Trucks;
            bool working = trucks.Any(t => t.Phase is FireTruckPhase.Driving or FireTruckPhase.Fighting);
            var parked = working ? null : trucks.FirstOrDefault(t => t.Phase == FireTruckPhase.Parked);
            string next = working ? "a tűzoltó dolgozik." : parked != null ? "kattints a tűzoltó riasztásához!"
                : trucks.Count > 0 ? "a tűzoltó visszatér a telephelyre." : "tűzoltóautó kell: Szállít · Járműpark.";
            AddJournal($"Erdőtűz · {fires.Count} égő csempe · {next}", HudTheme.Bad, fires.Keys.First(), key,
                act: parked == null ? null : () => world.QueueDispatchFireTruck(parked.Id));
        }

        // ── Accepted orders: a check and one widening ring on the target, gone after a moment ──
        private const float ConfirmSeconds = 1.4f;
        private readonly List<(int Tile, double Born)> confirmations = new();

        private void Confirm(int tile) { if (tile >= 0) confirmations.Add((tile, ImGui.GetTime())); }

        private void DrawConfirmations()
        {
            double now = ImGui.GetTime();
            confirmations.RemoveAll(c => now - c.Born > ConfirmSeconds);
            var dl = ImGui.GetBackgroundDrawList();
            foreach (var (tile, born) in confirmations)
            {
                if (!WorldToScreen(world.SelectionPoint(tile, .5f, .5f), out var at)) continue;
                float age = (float)((now - born) / ConfirmSeconds);
                uint ink = ImGui.ColorConvertFloat4ToU32(HudTheme.Good with { W = 1 - age * age });
                dl.AddCircleFilled(at, 13, ImGui.ColorConvertFloat4ToU32(new NVec4(0.08f, 0.1f, 0.08f, 0.75f * (1 - age * age))));
                dl.AddCircle(at, 13 + 9 * UiMotion.Progress(born, .45f), ink, 0, 2f);
                dl.AddLine(at + new NVec2(-6, 0), at + new NVec2(-2, 5), ink, 2.5f);
                dl.AddLine(at + new NVec2(-2, 5), at + new NVec2(7, -5), ink, 2.5f);
            }
        }

        private void DrawForestryWindow()
        {
            if (!BeginGameWindow("Erdészet", ref showForestry, new NVec2(Width - 386, toolbarBottom + 28), 364)) return;
            DrawEstateEconomy();

            ForestStatistics forest = world.ForestStatistics;
            ImGui.SeparatorText("Erdőállomány");
            HudTheme.KeyValue("Állományok", $"{forest.StandCount} ({forest.MatureStandCount} érett)");
            HudTheme.KeyValue("Faegyedek", $"{world.ForestTreeCount}");
            HudTheme.KeyValue("Élő törzskészlet (havi)", $"{forest.TotalTimber:F1} m³");
            HudTheme.KeyValue("Előző évi növedék", $"{world.LastAnnualForestGrowth:F2} m³");
            HudTheme.Meter("Átlagos egészség", forest.AverageHealth, $"{forest.AverageHealth:P0}",
                forest.AverageHealth > 0.6f ? null : HudTheme.Bad);

            ImGui.SeparatorText("Úthálózat elérési puffere");
            ImGui.Checkbox("Pufferzónák a térképen", ref showRoadBuffers);
            HudTheme.KeyValue("Elérhető élő faanyag", roadSurvey == null ? "Számítás…" : $"{roadSurvey.TotalTimber:F1} m³");
            ImGui.TextWrapped("Vízszintes távolság alapján becsült készlet; az átfedéseket egyszer számolja. Nem jelöl ki kitermelést.");

            ImGui.SeparatorText("Faanyag");
            float remaining = world.Logistics.PublishedRemaining;
            HudTheme.KeyValue("Elszállításra vár", HudTheme.Timber(remaining));
            HudTheme.KeyValue("Leszállítva", HudTheme.Timber(world.DeliveredTimber));
            {
                HudTheme.KeyValue("Kitermelési ter.", $"{world.Logistics.OwnSites.Count} db · {HudTheme.Timber(remaining)} hátra");
                bool seasonal = world.Tuning.BaseValue(Tune.SeasonalForestry) >= .5;
                if (ImGui.Checkbox("Idényhez kötött telepítés és fakitermelés", ref seasonal)) {
                    var values = world.Tuning.ToOverrides();
                    values[nameof(Tune.SeasonalForestry)] = seasonal ? 1 : 0;
                    world.QueueTuning(values);
                }
                var calendar = new ForestWorkCalendar(world.Forest.ForestYear);
                string State(string hook) => calendar.Allows(world.Forest.Gameplay, hook) ? "nyitva" : "zárva";
                PlainText.Wrapped($"{calendar.Month}. hónap · Ápolás {State("forest.careSeason")}" +
                    (seasonal ? $" · Telepítés {State("forest.plantSeason")} · Döntés {State("forest.fellSeason")}" : ""));
                if (seasonal) foreach (var site in world.Logistics.OwnSites) {
                    int tile = site.Tiles[0];
                    ImGui.TextUnformatted($"Vágásterület #{tile} · {(world.Logistics.CampOpen(site) ? "döntés engedélyezve" : "döntés szünetel")}");
                    if (ImGui.SmallButton($"Élelem +{world.Logistics.ContractSize} (készlet {site.Food})##camp{tile}"))
                        world.QueueIndustrySupply(tile, IndustrySupply.Food);
                }
                if (world.Logistics.OpenMills.Count > 0) ImGui.SeparatorText("Ipari üzemek");
                foreach (var mill in world.Logistics.OpenMills) {
                    IndustryPanel.Draw(world, mill);
                }
                PlainText.Wrapped(world.Logistics.Status);
            }

            if (world.TryGetForestStand(world.HoveredTileId, out ForestStand stand))
            {
                ImGui.SeparatorText("Kijelölt csempe");
                HudTheme.IconText(SpeciesIcon(stand.Species),
                    $"{Capitalize(ForestSpeciesName(stand.Species))}, {stand.AgeYears:F1} év, {stand.Health:P0}, {ForestSystem.TimberCubicMetres(stand):F1} m³");
            }
            ImGui.End();
        }

        private void DrawEnvironmentWindow()
        {
            var environment = world.Environment;
            if (environment == null) return;
            if (!BeginGameWindow("Környezet", ref showEnvironment, new NVec2(Width - 360, toolbarBottom + 10), 340)) return;

            DrawAudioControls();
            HudTheme.IconText(WeatherIcon(environment.Preset),
                $"{WeatherName(environment.Preset)} · még {Math.Max(0, environment.EventEnd - environment.Time):0} s", HudTheme.AmberAccent);
            HudTheme.KeyValue("Háttércsapadék", $"{environment.RainRate:0.0} mm/óra");
            HudTheme.KeyValue("Esemény", $"{environment.EventRain:0.00} / {environment.ExpectedEventRain:0.00} mm");
            HudTheme.KeyValue("Háttér-hőmérséklet", HudTheme.Celsius(environment.Temperature));
            HudTheme.KeyValue("Szél", $"{environment.WindSpeed:0.0} m/s");
            HudTheme.KeyValue("Besugárzás", $"{environment.Radiation * 100:0}%");
            HudTheme.Meter("Gyökérzóna átlagos víztelítettsége", (float)environment.MeanSoil, $"{environment.MeanSoil * 100:0}%",
                new NVec4(0.36f, 0.62f, 0.86f, 1f));
            PlainText.Disabled($"1 erdőév = {environment.ForestYearSeconds / GamePace / 60:0.#} perc 1×-en, {environment.ForestYearSeconds / GamePace / 60 / Math.Max(.1, world.MeasuredCalendarSpeed):0.#} perc most");
            if (world.Soils != null && ImGui.CollapsingHeader("Talaj, víz és klíma térképe"))
                EcologyRasterView.Draw(world.Soils, environment, ref ecologyRasterLayer, ref ecologyRasterSelection);

            int id = world.HoveredTileId;
            if (id >= 0 && id < environment.CellCount)
            {
                var cell = environment.Cell(id);
                ImGui.SeparatorText($"Csempe {id}");
                if (world.Soils != null) HudTheme.KeyValue("Talaj", world.Soils.Profile(id).Name);
                var local = environment.ClimateAt(id);
                HudTheme.KeyValue("Helyi hőmérséklet", HudTheme.Celsius(local.Forcing.Temperature));
                HudTheme.KeyValue("Helyi csapadék", $"{environment.RainRate * local.RainMultiplier:0.0} mm/óra");
                HudTheme.KeyValue("Páratartalom", $"{local.Forcing.Humidity:P0}");
                HudTheme.Meter("Gyökérzóna", (float)(cell.Soil / cell.Capacity), $"{cell.Soil:0.0} / {cell.Capacity:0} mm", new NVec4(0.36f, 0.62f, 0.86f, 1f));
                HudTheme.KeyValue("Felszíni víz", $"{cell.Surface:0.00} mm");
                HudTheme.KeyValue("Koronavíz", $"{cell.Canopy:0.00} mm");
                HudTheme.KeyValue("Aszálystressz", $"{cell.Drought * 100:0}%");
                HudTheme.KeyValue("Túlnedvesség", $"{cell.Waterlogging * 100:0}%");
                HudTheme.KeyValue("Növekedés (víz)", $"{cell.GrowthFactor * 100:0}%");
            }
            ImGui.End();
        }

        private void DrawManagementWindow()
        {
            bool projecting = showManagement && management.Project;
            UpdateRoadSurvey();
            if (interaction.ActiveTool != TerrainEditTool.Road) { networkPlan = null; networkMessage = null; }
            world.Orders.RoadPlan = networkPlan?.Overlay ?? (compartmentRoadShown ? compartmentRoad?.Overlay : null);
            compartmentRoadShown = false;
            world.SetManagementOverlay(networkPlan != null ? null : projecting ? management.OverlayColours(world) : showRoadBuffers ? roadSurvey?.Overlay : null);
            world.HighlightSkidTrails = verb == Verb.Produce;
            world.Graphics.HideTrees = hideTrees || projecting && management.ModelTrees;
            world.Graphics.ProjectCrownContours = projecting && management.Current == ManagementView.Lens.Stand;
            if (projecting && management.Current == ManagementView.Lens.Todo) DrawManagementMarkers();
            if (!BeginGameWindow("Erdőgazdálkodás", ref showManagement, new NVec2(20, toolbarBottom + 10), 640)) return;
            var request = management.Draw(world);
            ImGui.End();
            if (request.Kind == ManagementRequestKind.None) return;
            if (request.Kind is ManagementRequestKind.ShowCompartment or ManagementRequestKind.OpenTreatmentPlan) FocusCompartment();
            else if (world.TryGetTileCenter(request.TileId, out var centre)) FocusOn(centre, Math.Max(zoom, 30));
            switch (request.Kind)
            {
                case ManagementRequestKind.ShowCompartment:
                case ManagementRequestKind.OpenTreatmentPlan:
                    verb = Verb.Tend;
                    SelectTool(TerrainEditTool.Compartment);
                    showManagement = false;
                    if (request.Kind == ManagementRequestKind.OpenTreatmentPlan) showTreatmentPlan = true;
                    break;
                case ManagementRequestKind.Plant:
                    interaction.PlantingSpecies = request.Species;
                    SelectTool(TerrainEditTool.PlantForest);
                    ShowToast($"Erdőtelepítés: {ForestSpeciesName(request.Species)}. Húzással jelöld ki a területet.", HudTheme.Info);
                    break;
                case ManagementRequestKind.Thin:
                    SelectTool(TerrainEditTool.ThinForest);
                    ShowToast("Gyérítés: válassz erélyt, majd jelöld ki a területet.", HudTheme.Info);
                    break;
                case ManagementRequestKind.ReviewHarvest:
                    ReviewCompartmentHarvest(request.TileId);
                    break;
                case ManagementRequestKind.Harvest:
                    SelectTool(TerrainEditTool.HarvestForest);
                    ShowToast("Kitermelés: húzással jelöld ki a vágásterületet.", HudTheme.Info);
                    break;
            }
        }

        // To-do markers above the tiles in the 3D view, thinned so they stay at least ~18 px apart.
        private void DrawManagementMarkers()
        {
            var survey = management.Survey;
            var grid = world.Soils?.Grid;
            if (survey == null || grid == null || survey.Length != grid.Count) return;
            float tilePixels = Math.Max(1f, Math.Min(world.TileWidth, world.TileHeight) * (float)zoom);
            int stride = Math.Max(1, (int)MathF.Ceiling(18f / tilePixels));
            float size = Math.Clamp(tilePixels * stride * 0.6f, 12f, 26f);
            var draw = ImGui.GetBackgroundDrawList();
            for (int column = 0; column < grid.Columns; column += stride)
                for (int row = 0; row < grid.Rows; row += stride)
                {
                    int best = -1;
                    for (int dx = 0; dx < stride && column + dx < grid.Columns; dx++)
                        for (int dy = 0; dy < stride && row + dy < grid.Rows; dy++)
                        {
                            int id = grid.TileId(column + dx, row + dy);
                            if (survey[id].Issue != ManagementIssue.None && (best < 0 || survey[id].Severity > survey[best].Severity)) best = id;
                        }
                    if (best < 0 || !world.TryGetTileCenter(best, out var centre)) continue;
                    Vector3 view = WorldToView(centre + new Vector3(0, 0, 0.5f), rotx, roty);
                    var screen = new NVec2((float)((view.X - screenX) * zoom), (float)(Height - (view.Y - screenY) * zoom));
                    if (screen.X < -size || screen.Y < -size || screen.X > Width + size || screen.Y > Height + size) continue;
                    var issue = survey[best].Issue;
                    float marker = size * (issue == ManagementIssue.Harvestable ? 0.75f : 0.85f + 0.08f * survey[best].Severity);
                    draw.AddCircleFilled(screen, marker * 0.55f, ImGui.ColorConvertFloat4ToU32(ManagementView.IssueColor(issue) with { W = 0.9f }));
                    draw.AddCircle(screen, marker * 0.55f, 0xc0ffffff, 0, 1.5f);
                    // Serious issues breathe a soft halo in their own colour, so attention follows severity.
                    if (survey[best].Severity > .5f && issue != ManagementIssue.Harvestable)
                    {
                        float breath = UiMotion.Pulse();
                        draw.AddCircle(screen, marker * (0.62f + 0.16f * breath),
                            ImGui.ColorConvertFloat4ToU32(ManagementView.IssueColor(issue) with { W = 0.55f * (1 - breath) + 0.15f }), 0, 2f);
                    }
                    GameIcons.Draw(draw, ManagementView.IssueIcon(issue), screen - new NVec2(marker * 0.38f), marker * 0.76f, 0xffffffff);
                }
        }

        // Picture quality and tree detail: the graphics window and the menu's settings page show the same two controls.
        private void DrawDetailControls()
        {
            var g = world.Graphics;
            int quality = (int)g.Quality;
            if (ImGui.Combo("Minőség", ref quality, "Alacsony\0Közepes\0Magas\0")) g.Quality = (GraphicsQuality)quality;
            int forestDetail = (int)g.ForestQuality.Mode;
            if (ImGui.Combo("Famodell", ref forestDetail, "Adaptív\0Rögzített közepes\0Rögzített magas\0Zoom alapján\0")) {
                g.ForestQuality.Mode = (ForestDetailMode)forestDetail;
                if (RememberDisplayPreferences) forestDetailSaveFailed = !DisplayPreference.Save(DisplayPreference.ForestDetailFile, g.ForestQuality.Mode);
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Az adaptív mód tartós GPU-terhelés alapján vált. A magas szinthez elegendő grafikus memória szükséges.");
        }

        private void DrawGraphicsWindow()
        {
            if (!BeginGameWindow("Grafika", ref showGraphics, new NVec2(Width * 0.5f - 180, toolbarBottom + 60), 360)) return;
            var g = world.Graphics;

            DrawDetailControls();
            if (g.ForestQuality.Mode == ForestDetailMode.Adaptive) {
                ImGui.Checkbox("Adaptív effektminőség", ref g.AdaptiveEffects);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Nagy GPU-terhelésnél kevesebb mintával rajzol. A kép felbontása változatlan.");
                if (g.ReducedEffects) ImGui.TextDisabled("Csökkentett mintaszám aktív");
            }
            HudTheme.KeyValue("Famodell célszintje", world.CurrentForestLod switch {
                ForestLod.Near => "Magas", ForestLod.Medium => "Közepes", _ => "Távoli"
            });
            int readyForest = world.ReadyVisibleForestChunks(world.CurrentForestLod);
            if (readyForest < world.VisibleChunkCount)
                PlainText.Disabled($"{readyForest}/{world.VisibleChunkCount} erdőszakasz kész a célszinten.");
            if (world.ForestNearMemoryLimited)
                ImGui.TextDisabled("A magas szinthez kevés a videomemória.");
            else if (g.ForestQuality.Mode == ForestDetailMode.Adaptive && world.CurrentForestLod == ForestLod.Far)
                ImGui.TextDisabled("Csökkentett részletesség a GPU terhelése miatt.");
            if (forestDetailSaveFailed) ImGui.TextDisabled("A famodell módját nem sikerült elmenteni.");
            if (!string.IsNullOrEmpty(graphicsAdapter)) PlainText.Wrapped($"GPU · {graphicsAdapter}");

            ImGui.SetNextItemWidth(200);
            int generation = g.CurvedEstate ? 1 : 0;
            if (ImGui.Combo("Birtok terepmodellje", ref generation, "I. Klasszikus\0II. Íves\0")) {
                g.CurvedEstate = generation == 1;
                g.TerrainReliefView = 0;
                if (RememberDisplayPreferences)
                    terrainPreferenceFailed = !DisplayPreference.Save(DisplayPreference.TerrainFile, (TerrainGeneration)generation);
            }
            if (terrainPreferenceFailed) ImGui.TextDisabled("A terepmodell választását nem sikerült elmenteni.");
            ImGui.SetNextItemWidth(200);
            ImGui.Combo("3D nézet", ref g.TerrainReliefView, "Birtok\0Klasszikus domborzat\0Íves domborzat\0");
            if (g.TerrainReliefView != 0)
                ImGui.TextWrapped("A saját térképed terepe, vizei és útjai. Az emelés, a süllyesztés és az útépítés itt is a birtokot módosítja.");
            if (ImGui.Button("Terepmodell-próba")) showTerrainStudy = true;
            if (!g.Enhanced)
            {
                ImGui.TextColored(HudTheme.AmberAccent, "Klasszikus színalapú mód aktív.");
                if (ImGui.Button("Modern megjelenítés bekapcsolása")) g.Enhanced = true;
                ImGui.End();
                return;
            }

            ImGui.SeparatorText("Diorama hatások");
            ImGui.Checkbox("Diorama utófeldolgozás", ref g.Diorama);
            if (g.Diorama)
            {
                ImGui.Indent();
                ImGui.Checkbox("Tilt-shift mélységélesség", ref g.TiltShift);
                if (g.TiltShift) ImGui.SliderFloat("Életlenség", ref g.TiltShiftStrength, 0.1f, 1f, "%.2f");
                ImGui.Checkbox("Kontakt-árnyékolás (AO)", ref g.AmbientOcclusion);
                if (g.AmbientOcclusion)
                {
                    if (g.Quality == GraphicsQuality.Low) ImGui.TextDisabled("Alacsony minőségen kikapcsolva.");
                    else ImGui.SliderFloat("AO erőssége", ref g.AmbientOcclusionStrength, 0.2f, 1.5f, "%.2f");
                }
                ImGui.Checkbox("Színkorrekció (makró fotó)", ref g.ColorGrading);
                ImGui.Checkbox("Vignetta", ref g.Vignette);
                ImGui.Checkbox("Stúdió háttér", ref g.StudioBackdrop);
                ImGui.Unindent();
            }

            ImGui.SeparatorText("Fény és árnyék");
            ImGui.Checkbox("Napfény", ref g.Lighting);
            ImGui.SameLine(170);
            ImGui.Checkbox("Vetett árnyékok", ref g.Shadows);
            ImGui.Checkbox("Napszakok és évszakos színek", ref g.TimeOfDay);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("A Nap a naptár szerint jár: hajnal, dél, alkony, holdfényes éjszaka (egy látható nap egy hónap).\nA fű tavasszal friss, ősszel sárgul, télen fakó.");
            ImGui.BeginDisabled(g.TimeOfDay);
            ImGui.SliderFloat("Nap iránya", ref g.SunAzimuth, 0, 360, "%.0f°");
            ImGui.SliderFloat("Nap magassága", ref g.SunElevation, 8, 80, "%.0f°");
            ImGui.EndDisabled();

            ImGui.SeparatorText("Részletek");
            ImGui.Checkbox("Textúrák", ref g.Textures);
            ImGui.SameLine(170);
            ImGui.Checkbox("Csemperács", ref g.ShowGrid);
            ImGui.Checkbox("Kövek, vadvirágok, füvek és cserjék", ref g.GroundDecor);
            ImGui.Checkbox("Átlátszó lomb az utak, sínek és dolgozó gépek fölött", ref g.CanopyReveal);
            ImGui.Checkbox("Telepítések és erdőrészlethatárok", ref g.ShowPlantations);
            ImGui.Checkbox("Járműkontúrok", ref g.VehicleOutlines);
            ImGui.SameLine(170);
            ImGui.Checkbox("Szarvaskontúrok", ref g.WildlifeOutlines);
            ImGui.Checkbox("Erdei szarvasok", ref g.Wildlife);
            ImGui.SameLine(170);
            if (ImGui.SmallButton("Szarvas megkeresése")) FocusOnDeer();

            ImGui.SeparatorText("Időjárás látványa");
            ImGui.Checkbox("Időjárás", ref g.Weather);
            if (g.Weather)
            {
                ImGui.SameLine(170);
                ImGui.Checkbox("Felhőzet", ref g.Clouds);
                ImGui.Checkbox("Villámlás", ref g.Lightning);
                ImGui.SameLine(170);
                ImGui.Checkbox("Talajköd", ref g.Fog);
                if (g.Fog) ImGui.SliderFloat("Köd sűrűsége", ref g.FogDensity, 0, 1, "%.2f");
            }

            ImGui.Separator();
            if (ImGui.SmallButton("Klasszikus színalapú mód")) g.Enhanced = false;
            ImGui.End();
        }

        // The state of the living world and its test events, always on screen while testing.
        private bool showDisturbanceTest;
        private void DrawDisturbanceTestWindow()
        {
            if (!showDisturbanceTest) return;
            ImGui.SetNextWindowPos(new NVec2(Width - 12, toolbarBottom + 10), ImGuiCond.FirstUseEver, new NVec2(1, 0));
            if (ImGui.Begin("Környezet", ref showDisturbanceTest, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse))
            {
                environmentPanel.Draw(world);
                HudTheme.KeyValue("Részecskék", $"{world.DisturbanceParticleCount}");
            }
            ImGui.End();
        }

        // ── Developer tools: everything that is not part of playing the game ─
        private void DrawDeveloperWindow()
        {
            if (!BeginGameWindow("Fejlesztői eszközök", ref showDeveloper, new NVec2(12, toolbarBottom + 10), 380)) return;
            var g = world.Graphics;
            ImGui.Checkbox("Környezet: állapot és próbaesemények", ref showDisturbanceTest);
            if (ImGui.CollapsingHeader("Szabálymodell"))
            {
                ImGui.TextWrapped("Az editor közös szabályprojektje automatikusan frissül; minden váltás naplózott parancs.");
                PlainText.Wrapped(ruleProjectLink.Path);
                if (ruleProjectLink.Error != null) PlainText.Wrapped("Projekt betöltési hiba: " + ruleProjectLink.Error);
                if (world.DynamicsError != null) PlainText.Wrapped(world.DynamicsError);
                PlainText.Wrapped($"Aktív projekt: {world.ActiveRuleProjectName}");
                ImGui.InputText("JSON-fájl", ref ruleModelPath, 1024);
                if (ImGui.Button("Szabálymodell alkalmazása"))
                {
                    try
                    {
                        var (_, expected) = RuleProjectFile.Read(ruleProjectLink.Path);
                        var (json, _) = RuleProjectFile.Read(ruleModelPath);
                        if (json == null) throw new System.IO.FileNotFoundException("A szabályprojekt nem található.", ruleModelPath);
                        var project = RuleProject.FromJson(json);
                        GameWorld.ValidateRuleProject(project);
                        RuleProjectFile.Write(ruleProjectLink.Path, project.ToJson(), expected);
                        ruleImportStatus = "A közös szabályprojekt frissült; a játék automatikusan alkalmazza.";
                    }
                    catch (Exception e) when (e is System.IO.IOException or System.Text.Json.JsonException or ArgumentException or InvalidOperationException or UnauthorizedAccessException or NotSupportedException)
                    { ruleImportStatus = e.Message; }
                }
                if (ruleImportStatus.Length > 0) PlainText.Wrapped(ruleImportStatus);
                PlainText.Wrapped(world.LastRuleSample);
                if (world.BehaviorError != null) PlainText.Wrapped(world.BehaviorError);
            }

            if (ImGui.CollapsingHeader("Teljesítmény", ImGuiTreeNodeFlags.DefaultOpen))
            {
                HudTheme.KeyValue("FPS", $"{ImGui.GetIO().Framerate:F0}");
                HudTheme.KeyValue("Képkocka", $"{performance.FrameMilliseconds:F1} ms");
                HudTheme.KeyValue("Kihagyott szimulációs idő", $"{performance.DroppedSimulationSeconds:F2} s");
                HudTheme.KeyValue("Szimuláció", $"{performance.SimulationMilliseconds:F2} ms · tick {simulationClock.Tick}");
                HudTheme.KeyValue("Megőrzött időhátralék", $"{simulationClock.PendingSimulationSeconds:F2} s");
                if (world.UpdatePending) HudTheme.KeyValue("Folyamatban", world.ActiveWorkProcess);
                HudTheme.KeyValue("Renderelés", $"{performance.RenderMilliseconds:F1} ms · {performance.DrawCalls} draw");
                HudTheme.KeyValue("GC / képkocka", $"{performance.AllocatedBytes / 1024.0:F1} KiB");
                HudTheme.KeyValue("Chunkok", $"{world.VisibleChunkCount}/{world.TotalChunkCount} · erdő újraépítés {world.ForestChunkRebuilds}");
                HudTheme.KeyValue("Erdő cache", $"CPU {world.ForestCpuPayloadBytes / 1048576.0:F1} MiB · GPU {world.ForestGpuPayloadBytes / 1048576.0:F1} MiB");
                HudTheme.KeyValue("LOD-cache", $"{world.ForestResidentLods} réteg · {world.ForestCacheEvictions} ürítés · kerettúllépés {world.ForestBudgetExcessBytes / 1048576.0:F1} MiB");
                HudTheme.KeyValue("Terep cache", $"CPU {world.StaticCpuPayloadBytes / 1048576.0:F1} MiB · GPU {world.StaticGpuPayloadBytes / 1048576.0:F1} MiB · túllépés {world.StaticBudgetExcessBytes / 1048576.0:F1} MiB");
                HudTheme.KeyValue("Időjárási effekt", $"{world.WeatherParticleCount}/{g.RainBudget} részecske · {world.WeatherCloudSteps} felhőlépés");
                HudTheme.KeyValue("Effekt CPU / keret", $"{world.WeatherCpuMilliseconds:F2}/{g.EffectCpuBudgetMilliseconds:F2} ms · {(world.WeatherCpuMilliseconds > g.EffectCpuBudgetMilliseconds ? "túllépés" : "kereten belül")}");
                HudTheme.KeyValue("Effekt adat", $"CPU {world.WeatherCpuPayloadBytes / 1048576.0:F1} MiB · GPU {world.WeatherGpuPayloadBytes / 1048576.0:F1} MiB");
                HudTheme.KeyValue("Köd", $"{world.FogParticleCount}/{g.FogSourceBudget * g.FogLayers} részecske · {(world.FogDepthFallback ? "egyszerű metszés" : "lágy metszés")}");
                HudTheme.KeyValue("Akciójelölők", $"{world.MarkerRenderedCount}/{world.ActiveMarkerCount} rajzolt/aktív · {world.DroppedMarkers} kapacitás miatti csere");
                HudTheme.KeyValue("Objektumok", $"{world.VehicleCount} jármű · {world.WildlifeCount} szarvas · {world.FishCount} hal");
            }

            if (ImGui.CollapsingHeader("Időjárás teszt"))
            {
                ImGui.Checkbox("Szimulált időjárás látványa", ref g.AutomaticWeather);
                ImGui.TextDisabled("Kikapcsolva a lenti képválasztás érvényes (csak látvány).");
                int preset = (int)g.Preset;
                if (ImGui.Combo("Időjárási kép", ref preset, "Napsütés\0Borult\0Eső\0Havazás\0Vihar\0Aszály\0"))
                {
                    g.Preset = (WeatherPreset)preset;
                    g.ExperimentalSnow = true;
                    g.AutomaticWeather = false;
                }
                if (HudTheme.LabeledIconButton("Villám most", GameIcon.Lightning, false, 28f))
                {
                    g.Lightning = true;
                    g.LightningRequest++;
                }

                ImGui.SeparatorText("Környezeti esemény (menthető)");
                ImGui.Combo("Esemény", ref environmentPreset, "Napos\0Borult\0Eső\0Havazás\0Vihar\0Aszály\0");
                ImGui.SliderInt("Csúcsintenzitás", ref environmentIntensity, 0, 60, "%d mm/óra");
                ImGui.SliderInt("Időtartam", ref environmentDuration, 20, 300, "%d s");
                ImGui.TextDisabled("Módosítja a vízkészletet, a mentés visszajátssza.");
                if (ImGui.Button("Esemény indítása"))
                {
                    world.QueueWeather((WeatherPreset)environmentPreset, environmentIntensity, environmentDuration);
                    g.AutomaticWeather = true;
                }
            }

            if (ImGui.CollapsingHeader("Világ"))
            {
                if (ImGui.Button("512×512 stresszteszt")) RegenerateTerrain(512);
                HudTheme.KeyValue("Térképméret", $"{currentMapTiles} × {currentMapTiles}");
            }

            if (ImGui.CollapsingHeader("Kamera"))
            {
                HudTheme.KeyValue("Zoom", $"{zoom:F1} px/egység");
                HudTheme.KeyValue("Forgatás / dőlés", $"{roty:F0}° / {rotx:F0}°");
                if (ImGui.Button("Kamera alaphelyzet")) ResetCamera();
            }

            ImGui.End();
        }

        private void DrawHelpWindow()
        {
            if (!BeginGameWindow("Súgó", ref showHelp, new NVec2(Width * 0.5f - 210, toolbarBottom + 40), 420)) return;

            ImGui.SeparatorText("Első lépések");
            HudTheme.IconText(GameIcon.Depot, "1. Építs telephelyet út mellé: itt áll a processzor, a forwarder és a rönkszállító.");
            HudTheme.IconText(GameIcon.Sawmill, "2. Építs fűrészmalmot, és kösd úttal a telephelyhez.");
            HudTheme.IconText(GameIcon.Harvest, "3. Jelölj ki vágást, és húzz közelítő nyomot az úttól a vágásig.");
            HudTheme.IconText(GameIcon.Vehicles, "4. Járművek (V): küldd a gépeket és a rönkszállítót a vágásra.");
            HudTheme.IconText(GameIcon.Plant, "5. Telepíts új erdőt a letermelt helyekre.");

            ImGui.SeparatorText("Műveletek a terepen");
            ImGui.TextWrapped("Vizsgálatkor kattintással rögzítheted az adatlapot. Erdészeti munkánál a kattintás az egész részletre, a húzás a kijelölt téglalapra vonatkozik.");
            ImGui.TextWrapped("A kezdőpontra kattintva zárd le a határt. Húzd a sarkokat a javításhoz. A Backspace visszavonja a módosítást, az Enter ment.");
            ImGui.TextWrapped("Útbontás és teljes kitermelés előtt nézd át a kijelölést. Enterrel jóváhagyhatod, Esc-pel elvetheted.");
            ImGui.SeparatorText("Kamera");
            HudTheme.KeyValue("Bal húzás", "forgatás (Vizsgálat eszközzel)");
            HudTheme.KeyValue("Jobb húzás", "mozgatás");
            HudTheme.KeyValue("Jobb kattintás", "útlánc lezárása");
            HudTheme.KeyValue("Görgő", "nagyítás");
            HudTheme.KeyValue("← / →", "90°-os forgatás");
            HudTheme.KeyValue("↑ / ↓", "dőlésszög");
            HudTheme.KeyValue("C / Esc", "következő úton lévő autó / követés vége");
            HudTheme.KeyValue("Home", "alaphelyzet");

            ImGui.SeparatorText("Gyorsbillentyűk");
            HudTheme.KeyValue("Q / W / E / R / T", "Megfigyel / Gondoz / Termel / Épít / Szállít");
            HudTheme.KeyValue("1 – 8", "eszközök közvetlenül");
            HudTheme.KeyValue("Esc", "mégse, útlánc vége, vagy vissza a vizsgálathoz");
            HudTheme.KeyValue("Tab", "út- vagy sínszakasz kanyarjának fordítása, épület forgatása");
            HudTheme.KeyValue("B", "buldózer");
            HudTheme.KeyValue("I", "infó: a kurzor alatti csempe adatai");
            HudTheme.KeyValue("P", "erdőrészletek a terepen: be / ki");
            if (world.Logistics?.Land != null) HudTheme.KeyValue("N", "birtokok: kié a föld, mennyiért vehető meg");
            if (world.Contest) HudTheme.KeyValue("L", "rangsor: hogy állsz a másik erdészettel");
            HudTheme.KeyValue("Space", "szünet");
            HudTheme.KeyValue("V / F / K / M / G", "járművek / erdészet / környezet / erdőgazdálkodás / grafika");
            HudTheme.KeyValue("F12", "fejlesztői eszközök");
            HudTheme.KeyValue("Ctrl+S / Ctrl+L", "gyorsmentés / gyorsbetöltés");
            ImGui.End();
        }

        // ── Hotkeys ──────────────────────────────────────────────────────────
        private bool HandleShortcut(GameShortcut shortcut)
        {
            switch (shortcut)
            {
                case GameShortcut.Save: QuickSave(); return true;
                case GameShortcut.Load: QuickLoad(); return true;
                case GameShortcut.Pause: simulationClock.IsPaused = !simulationClock.IsPaused; return true;
                case GameShortcut.Inspect: verb = Verb.None; SelectTool(TerrainEditTool.Inspect); return true;
                case GameShortcut.Observe: ChooseVerb(Verb.Observe); return true;
                case GameShortcut.Tend: ChooseVerb(Verb.Tend); return true;
                case GameShortcut.Build: ChooseVerb(Verb.Build); return true;
                case GameShortcut.InspectTool: SelectTool(TerrainEditTool.Inspect); return true;
                case GameShortcut.Raise: SelectTool(TerrainEditTool.Raise); return true;
                case GameShortcut.Lower: SelectTool(TerrainEditTool.Lower); return true;
                case GameShortcut.Road: SelectTool(TerrainEditTool.Road); return true;
                case GameShortcut.RemoveRoad: SelectTool(TerrainEditTool.RoadRemove); return true;
                case GameShortcut.Plant: SelectTool(TerrainEditTool.PlantForest); return true;
                case GameShortcut.Harvest: SelectTool(TerrainEditTool.HarvestForest); return true;
                case GameShortcut.Mill: SelectTool(TerrainEditTool.PlaceSawmill); return true;
                case GameShortcut.RepairRoad: SelectTool(TerrainEditTool.RoadRepair); return true;
                case GameShortcut.SkidTrail: SelectTool(TerrainEditTool.SkidTrail); return true;
                case GameShortcut.Transport: ChooseVerb(Verb.Transport); return true;
                case GameShortcut.FollowCar:
                    var cars = world.Logistics.Foresters.Where(f => f.Phase is ForesterPhase.Driving or ForesterPhase.Returning &&
                        !f.AtEnd && f.Ride != null).OrderBy(f => f.Id).ToArray();
                    var next = cars.FirstOrDefault(f => f.Id > (followCar?.Id ?? 0)) ?? cars.FirstOrDefault();
                    if (next != null) FollowCar(next);
                    return true;
                case GameShortcut.Vehicles: showVehicles = !showVehicles; return true;
                case GameShortcut.Development: if (showDevelopment) showDevelopment = false; else if (world.Career != null) OpenDevelopment(); return true;
                case GameShortcut.Forestry: showForestry = !showForestry; return true;
                case GameShortcut.Produce: ChooseVerb(Verb.Produce); return true;
                case GameShortcut.Environment: showEnvironment = !showEnvironment; return true;
                case GameShortcut.Management: showManagement = !showManagement; return true;
                case GameShortcut.Land: showLand = !showLand && world.Logistics?.Land != null; return true;
                case GameShortcut.Ranking: showRanking = !showRanking && world.Contest; return true;
                case GameShortcut.Graphics: showGraphics = !showGraphics; return true;
                case GameShortcut.Developer: showDeveloper = !showDeveloper; return true;
                case GameShortcut.Help: showHelp = !showHelp; return true;
                case GameShortcut.Info: ToggleInfo(); return true;
                case GameShortcut.HideTrees: hideTrees = !hideTrees; return true;
                case GameShortcut.Compartments: showCompartmentLayer = !showCompartmentLayer; return true;
                case GameShortcut.ResetCamera: ResetCamera(); return true;
                case GameShortcut.Bulldoze: verb = Verb.Build; SelectTool(TerrainEditTool.Bulldoze); return true;
            }
            return false;
        }

        private void FocusOnDeer()
        {
            if (!world.TryGetWildlifePosition(out var deer))
            {
                ShowToast("Nincs látható szarvas a térképen.", HudTheme.Muted);
                return;
            }
            FocusOn(deer + new Vector3(0, 0, 1), Math.Max(zoom, 35));
        }

        private Vector3 cameraFocus;
        private (int id, bool isTruck)? focusedActor;
        private Vector2 focusUv = new(.5f, .46f);

        private Forester followCar;

        private void FollowCar(Forester car)
        {
            if (!ForestryLogistics.CarPose(world.Map, car, RigPresentation.RoadAlpha(simulationClock.MotionInterpolationAlpha), out var point, out _)) return;
            FocusOn(point, Math.Max(zoom, 60));
            followCar = car;
        }

        private void UpdateDioramaFocus()
        {
            var target = new Vector2(.5f, .46f);
            if (focusedActor is { } selected) {
                long? actorId = selected.id;
                if (selected.isTruck) {
                    var truck = world.Logistics.OwnTrucks.Find(t => t.Id == selected.id);
                    actorId = truck?.Vehicle is { } vehicle ? ActorPresentationEvents.TruckId(vehicle) : null;
                    if (actorId == null && truck != null) cameraFocus = truck.Home.Position;
                }
                foreach (var actor in presenter.Frame.Emitters)
                    if (actor.Id == actorId) { cameraFocus = actor.Position; break; }
                Vector3 view = WorldToView(cameraFocus, rotx, roty);
                var uv = new Vector2((float)(view.X - screenX) * zoom / Width, (float)(view.Y - screenY) * zoom / Height);
                if (uv.X > .04f && uv.X < .96f && uv.Y > .05f && uv.Y < .95f) target = uv;
            }
            focusUv = Vector2.Lerp(focusUv, target, 1 - MathF.Exp(-9 * frameClock.DeltaTimeSeconds));
            world.Graphics.FocusUv = focusUv;
        }

        /// <summary>Centres the view on a world point at the given zoom.</summary>
        private void FocusOn(Vector3 point, float newZoom)
        {
            followCar = null;
            focusedActor = null;
            cameraFocus = point;
            rotationPivotActive = false;
            targetRotY = roty;
            zoom = targetZoom = newZoom;
            ClampZoomToTerrainWindow();
            Vector3 view = WorldToView(point, rotx, roty);
            screenX = view.X - Width / (2.0 * zoom);
            screenY = view.Y - Height / (2.0 * zoom);
            pickMatricesReady = false;
        }

        private void MapSizeMenuItem(int tileCount)
        {
            if (ImGui.MenuItem($"{tileCount} × {tileCount}", "", currentMapTiles == tileCount))
                RegenerateTerrain(tileCount);
        }

        private static string ForestSpeciesName(ForestSpecies species) =>
            species == ForestSpecies.None ? "nincs" : ForestSpeciesTraits.For(species).Name.ToLowerInvariant();

        private static bool ForestryActionSucceeded(ForestryActionResult result) =>
            result is ForestryActionResult.Tended or ForestryActionResult.Designated or ForestryActionResult.ThinningDesignated or ForestryActionResult.Planted or ForestryActionResult.Harvested;

        private static string ForestryActionText(ForestryActionResult result) => result switch
        {
            ForestryActionResult.Tended => "Az ültetvény ápolása elkészült.",
            ForestryActionResult.NoAccess => "A gépek nem érnek el idáig. Húzz utat vagy közelítőnyomot a gépudvartól.",
            ForestryActionResult.NotOwnLand => SimulationWorld.StateLand,
            ForestryActionResult.OutOfSeason => "A művelet a jelenlegi hónapban szünetel.",
            ForestryActionResult.NoEligiblePlantation => "Nincs idén ápolható fiatal telepítés a területen.",
            ForestryActionResult.Planted => "Ültetés sikeres – a facsemete már látható.",
            ForestryActionResult.ThinningDesignated => "Gyérítés kijelölve. A megjelölt fákat a processzor termeli ki.",
            ForestryActionResult.Designated => "Kitermelési terület kijelölve – a fák rakodáskor fogynak.",
            ForestryActionResult.Harvested => "Fakitermelés sikeres.",
            ForestryActionResult.TileOccupied => "Ültetés sikertelen: a csempe már foglalt.",
            ForestryActionResult.UnsuitableTerrain => "Ültetés sikertelen: víz, út vagy térképszél.",
            ForestryActionResult.NoForest => "Nincs kitermelhető fa ezen a csempén.",
            ForestryActionResult.PreviewChanged => "A jelölés megváltozott. Kérj új gyérítési előnézetet.",
            _ => "Érvénytelen erdészeti művelet."
        };
    }
}
