using System.IO;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    /// <summary>
    /// --capture-frame: scripted HUD and diorama review shots, saved after the HUD is drawn
    /// and before the swap, so the PNGs show exactly what a player sees.
    /// </summary>
    sealed partial class Viewport
    {
        private readonly string captureDirectory;
        private readonly bool captureSeasons, captureOakTour;
        private int oakWorkShot;
        private ulong oakHoldUntil;
        private double oakWorkStarted;
        private ulong? oakCycleStart, oakLastSample;
        private long oakContact;
        private bool seasonalCaptureStarted;
        private int seasonalCaptureSample;
        private ulong seasonalCaptureFrames;
        private int captureParcelTile = -1, captureU, captureV, captureRoadU = -1, captureRoadV, captureRailTile = -1;

        /// <summary>Puts the pointer over a tile, as the player's mouse would, for scripted tool shots.</summary>
        private void SaveCapture(string name)
        {
            Directory.CreateDirectory(captureDirectory);
            FramebufferCapture.SavePng(Path.Combine(captureDirectory, name + ".png"), FramebufferWidth, FramebufferHeight);
        }

        // Frame the whole capture stroke in the view the build panel leaves free, as the network plan does.
        private void FrameCaptureStroke()
        {
            var map = world.Map;
            if (captureRoadU < 0 || !world.TryGetTileCenter(map.GetTile(captureRoadU, captureRoadV).Id, out var first)
                || !world.TryGetTileCenter(map.GetTile(captureRoadU + 9, captureRoadV + 4).Id, out var last)) return;
            var area = RuntimeHud.PlanArea(Width, Height, toolbarBottom);
            FocusBounds(Vector3.ComponentMin(first, last), Vector3.ComponentMax(first, last), area.Width, area.Height);
            screenX += (Width - area.Left - area.Right) * .5 / zoom;
            screenY += (area.Top + area.Bottom - Height) * .5 / zoom;
        }

        private void HoverTile(int u, int v)
        {
            var tile = world.Map.GetTile(u, v);
            if (tile != null && world.TryGetTileCenter(tile.Id, out var centre) && WorldToScreen(centre, out var at))
                UpdateHover((int)at.X, (int)at.Y);
        }

        internal bool CaptureTraffic;
        private long trafficFrameStart;
        private ulong trafficTick, trafficRevision;
        private readonly System.Collections.Generic.List<double> trafficFrames = new();
        private void RunCaptureScript()
        {
            if (captureOakTour) { RunOakTour(); return; }
            if (captureSeasons) { RunSeasonalCapture(); return; }
            void Save(string name)
            {
                System.Console.WriteLine($"Capture {name}: forest resident={world.ForestResidentLods}, rebuilt={world.ForestChunkRebuilds}, visible={world.VisibleChunkCount}, CPU={world.ForestCpuPayloadBytes}, GPU={world.ForestGpuPayloadBytes}, enhanced={world.Graphics.Enhanced}, grid={world.Graphics.ShowGrid}");
                SaveCapture(name);
            }

            if (CaptureTraffic) {
                if (frameIndex == 1) {
                    simulationClock.IsPaused = false;
                    world.Graphics.ShowGrid = false;
                    ShowTraffic(world.Logistics.Trucks[0]);
                    estateOnly = true;
                }
                if (frameIndex == 10) simulationClock.IsPaused = true;
                if (frameIndex == 25) {
                    trafficTick = world.SimulationTick;
                    trafficRevision = world.Map.NavigationVersion;
                }
                if (frameIndex == 275) {
                    Save("1920-queue");
                    BeginAccess(world.Logistics.Traffic.Target, true);
                }
                if (frameIndex == 285) {
                    Save("1920-build");
                    BeginTimberHaul(resumeTraffic: true);
                }
                if (frameIndex == 295) {
                    if (!TrafficOpen || world.Logistics.Traffic.Source != world.Logistics.Trucks[0].Source ||
                        world.SimulationTick != trafficTick || world.Map.NavigationVersion != trafficRevision ||
                        interaction.PreviewAccess != null) throw new InvalidDataException("Traffic inspection changed the paused estate.");
                    System.Console.WriteLine($"Queue focus and cancelled construction retained selection at tick {trafficTick}.");
                    Close();
                }
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                if (trafficFrameStart != 0)
                    trafficFrames.Add(System.Diagnostics.Stopwatch.GetElapsedTime(trafficFrameStart, now).TotalMilliseconds);
                trafficFrameStart = now;
                if (frameIndex is 25 or 65 or 105 or 155 or 195 or 235) trafficFrames.Clear();
                if (frameIndex is 55 or 95 or 135 or 185 or 225 or 265) {
                    string mode = estateOnly ? "estate" : world.Logistics.Traffic.Network ? "network" : "route";
                    Save($"{FramebufferWidth}-{mode}");
                    trafficFrames.Sort();
                    double p95 = trafficFrames[(int)System.Math.Ceiling(trafficFrames.Count * .95) - 1];
                    System.Console.WriteLine($"{mode} frame p95 {p95:F2}ms {performance.DrawCalls} draws");
                    if (frameIndex == 265) {
                        var queued = world.Logistics.Trucks.Find(t => HaulTraffic.Queued(t.Vehicle));
                        if (queued == null) throw new InvalidDataException("No queue in the traffic fixture.");
                        FocusTraffic(queued.Vehicle.TrafficTile);
                    }
                    else if (frameIndex == 135) {
                        ClientSize = new Vector2i(1920,1080);
                        ShowTraffic(world.Logistics.Trucks[0]);
                        estateOnly = true;
                    } else if (estateOnly) estateOnly = false;
                    else world.Logistics.Traffic.Network = true;
                }
                return;
            }
            switch (frameIndex)
            {
                case 1: Save("00-first-frame"); break;
                case 12 when world.Logistics.Railways.Count > 0:
                    OpenRailway(false);
                    FocusTrain(world.Logistics.Railways[0]);
                    break;
                case 35 when showRailway:
                    Save("01-railway");
                    showRailway = false;
                    ResetCamera();
                    break;
                case 60: Save("01-hud-default"); break;
                case 61:
                    showGraphics = showDeveloper = showForestry = true;
                    SelectTool(TerrainEditTool.PlantForest);
                    break;
                case 90: Save("02-hud-windows"); break;
                case 91:
                    showGraphics = showDeveloper = showForestry = false;
                    SelectTool(TerrainEditTool.Inspect);
                    world.Graphics.Diorama = false;
                    break;
                case 120: Save("03-without-diorama"); break;
                case 121: world.Graphics.Diorama = true; FocusOnDeer(); break;
                case 170: Save("04-deer-closeup"); break;
                case 171:
                    world.Graphics.ShowGrid = true;
                    // Felled at a tick boundary like a player's order: a rule step may still be running in slices now.
                    world.AtTickBoundary(() => { if (world.DiagnosticFellForestBlock(out var block)) FocusOn(block, 30f); });
                    break;
                case 230: Save("05-stumps-grid"); break;
                case 231: FocusOn(cameraFocus, 60f); world.Graphics.ShowGrid = false; break;
                case 270: Save("06-species-closeup"); break;
                case 271:
                    world.Graphics.ShowGrid = true;
                    SelectTool(TerrainEditTool.Inspect);
                    GameSpeed = ForestCalendar.MaximumSpeed;
                    simulationClock.IsPaused = false;
                    break;
                case 285: Save("07-fast-forward-menu"); break;
                case 286:
                    GameSpeed = 1;
                    simulationClock.IsPaused = true;
                    ResetCamera();
                    showManagement = true;
                    management.Select(ManagementView.Lens.Todo);
                    break;
                case 320: Save("08-management-todo"); break;
                case 321: management.Select(ManagementView.Lens.Water); break;
                case 350: Save("09-management-water"); break;
                case 351: management.Select(ManagementView.Lens.Health); break;
                case 380: Save("10-management-health"); break;
                case 381: showManagement = false; break;
                case 400: Save("11-management-closed"); break;
                case 401: ChooseVerb(Verb.Build); break;
                case 420: Save("12-verb-build"); break;
                case 421: ChooseVerb(Verb.Transport); break;
                case 440: Save("13-verb-transport"); break;
                case 441:
                {
                    // The diorama's cut sides: the soil horizons under the edge tiles, seen from outside the map.
                    var settings = world.Map.Settings;
                    var edge = world.Map.GetNode(settings.TileColumns / 2, 0);
                    FocusOn(new Vector3(edge.xPos, edge.yPos, edge.zPos), 4f);
                    break;
                }
                case 470: Save("14-diorama-sides"); break;
                case 471: ResetCamera(); showVehicles = false; ChooseVerb(Verb.Produce); break;
                case 472:
                {
                    // A compartment around the densest stand, hovered with the harvest tool: the scope label before a click.
                    management.EnsureSurvey(world);
                    var survey = management.Survey;
                    if (survey == null) break;
                    int densest = 0;
                    for (int t = 1; t < survey.Length; t++) if (survey[t].Trees > survey[densest].Trees) densest = t;
                    var settings = world.Map.Settings;
                    for (int u = 2; u < settings.TileColumns - 3; u++)
                        for (int v = 2; v < settings.TileRows - 3; v++)
                            if (world.Map.GetTile(u, v).Id == densest) {
                                int Corner(int du, int dv) => world.Map.GetTile(u + du, v + dv).Id;
                                world.QueueCompartment([Corner(-2, -2), Corner(2, -2), Corner(2, 2), Corner(-2, 2)]);
                                world.ExecutePendingCommands();
                                captureParcelTile = densest; captureU = u; captureV = v;
                            }
                    break;
                }
                case 473:
                    if (world.TryGetTileCenter(captureParcelTile, out var centre)) FocusOn(centre, System.Math.Max(zoom, 30));
                    break;
                case > 480 and < 500: UpdateHover(Width / 2, Height / 2); interaction.UpdateGesture(); break;
                case 500: Save("15-forestry-scope"); break;
                case 501: Confirm(world.HoveredTileId); break;
                case 506: Save("16-order-accepted"); break;
                case 507:
                    ChooseVerb(Verb.Tend); SelectTool(TerrainEditTool.ThinForest);
                    management.SelectTile(captureParcelTile);
                    PreviewPickedCompartment(captureParcelTile, 30);
                    break;
                case 540: if (world.TryGetTileCenter(captureParcelTile, out var near)) FocusOn(near, 70); break;
                case 570: Save("17-stem-marks"); break;
                case 571: if (world.TryGetTileCenter(captureParcelTile, out var far)) FocusOn(far, 14); break;
                case 600: Save("18-stem-marks-far"); break;
                case 601:
                {
                    // Two named compartments, the first selected: name plates on the terrain and the order plate under it.
                    management.Selection.ClearPreview();
                    int Corner(int du, int dv) => world.Map.GetTile(System.Math.Clamp(captureU + du, 0, world.Map.Settings.TileColumns - 1),
                        System.Math.Clamp(captureV + dv, 0, world.Map.Settings.TileRows - 1)).Id;
                    world.QueueCompartment([Corner(3, -2), Corner(7, -2), Corner(7, 2), Corner(3, 2)]);
                    world.ExecutePendingCommands();
                    if (world.Logistics.CompartmentAt(captureParcelTile) is { } first) world.QueueCompartmentRename(first, "Tölgyes-dűlő");
                    world.ExecutePendingCommands();
                    ChooseVerb(Verb.Tend); SelectTool(TerrainEditTool.Compartment);
                    management.SelectTile(captureParcelTile);
                    if (world.TryGetTileCenter(captureParcelTile, out var middle)) FocusOn(middle, 30);
                    break;
                }
                case 640: Save("19-compartment-orders"); break;
                case 641: showCompartmentRegister = true; break;
                case 660: Save("20-compartment-register"); break;
                case 661:
                    // Both compartments behind game fence, close enough to see posts and mesh.
                    showCompartmentRegister = false; SelectTool(TerrainEditTool.Inspect);
                    foreach (var parcel in world.Logistics.Compartments) world.Logistics.RestoreFence(parcel.Number);
                    if (world.TryGetTileCenter(world.Map.GetTile(captureU + 3, captureV).Id, out var fence)) FocusOn(fence, 45);
                    break;
                case 680: Save("20-game-fence"); break;
                case 681:
                    world.Graphics.CurvedEstate = true; ResetCamera();
                    break;
                case 700: Save("21-curved-estate"); break;
                case 701:
                {
                    // The steepest node neighbourhood: where the rounded relief has the most to show.
                    var map = world.Map; Node best = null; int relief = -1;
                    for (int u = 1; u < map.Settings.NodeColumns - 1; u++)
                        for (int v = 1; v < map.Settings.NodeRows - 1; v++) {
                            int w = map.GetNode(u, v).W, d = 0;
                            d = System.Math.Max(d, System.Math.Abs(w - map.GetNode(u + 1, v).W));
                            d = System.Math.Max(d, System.Math.Abs(w - map.GetNode(u, v + 1).W));
                            d += System.Math.Abs(w - map.GetNode(u - 1, v).W) + System.Math.Abs(w - map.GetNode(u, v - 1).W);
                            if (d > relief) { relief = d; best = map.GetNode(u, v); }
                        }
                    if (best != null) FocusOn(new Vector3(best.xPos, best.yPos, best.zPos), 40f);
                    break;
                }
                case 740: Save("22-curved-closeup"); break;
                case 741:
                {
                    // The lake tile with a dry neighbour nearest the map centre: an inland shoreline, not the sea.
                    var map = world.Map; Tile shore = null; float nearest = float.MaxValue;
                    float cu = map.Settings.NodeColumns / 2f, cv = map.Settings.NodeRows / 2f;
                    foreach (var tile in map.Tiles) {
                        if (!map.HasDynamicWater(tile)) continue;
                        var next = map.Tiles[System.Math.Min(tile.Id + 1, map.Tiles.Count - 1)];
                        float d = (tile.W.U - cu) * (tile.W.U - cu) + (tile.W.V - cv) * (tile.W.V - cv);
                        if (!map.HasDynamicWater(next) && d < nearest) { shore = tile; nearest = d; }
                    }
                    if (shore != null) FocusOn(new Vector3((shore.W.xPos + shore.E.xPos) / 2, (shore.W.yPos + shore.E.yPos) / 2, shore.E.zPos), 60f);
                    break;
                }
                case 780: Save("23-curved-shore"); break;
                case 781:
                {
                    // Road tool review: one built stroke, the chained next one hanging from its end, then turned round its corner.
                    world.Graphics.CurvedEstate = false;
                    ChooseVerb(Verb.Build); SelectTool(TerrainEditTool.Road);
                    var map = world.Map; int cu = map.Settings.TileColumns / 2, cv = map.Settings.TileRows / 2;
                    bool Clear(int u0, int v0) {
                        for (int u = u0; u < u0 + 10; u++)
                            for (int v = v0; v < v0 + 5; v++) {
                                var tile = map.GetTile(u, v);
                                if (tile == null || map.HasDynamicWater(tile) || map.IsNetworkTile(tile.Id)) return false;
                            }
                        return true;
                    }
                    for (int r = 0; r < cu - 6 && captureRoadU < 0; r++)
                        for (int du = -r; du <= r && captureRoadU < 0; du++)
                            for (int dv = -r; dv <= r && captureRoadU < 0; dv++)
                                if (Clear(cu + du - 5, cv + dv - 2)) { captureRoadU = cu + du - 5; captureRoadV = cv + dv - 2; }
                    FrameCaptureStroke();
                    break;
                }
                case 800:
                    if (captureRoadU < 0) break;
                    HoverTile(captureRoadU, captureRoadV); interaction.BeginPrimaryGesture();
                    HoverTile(captureRoadU + 5, captureRoadV); interaction.UpdateGesture(); interaction.EndPrimaryGesture(false);
                    world.ExecutePendingCommands();
                    break;
                case > 805 and < 815:
                    if (captureRoadU < 0) break;
                    // One step along v first: the hand picks the bend.
                    if (frameIndex < 810) HoverTile(captureRoadU + 5, captureRoadV + 1);
                    else HoverTile(captureRoadU + 9, captureRoadV + 4);
                    interaction.UpdateGesture();
                    break;
                case 830: Save("24-road-chain"); break;
                case 831: interaction.FlipBend(); break;
                case 850: Save("25-road-bend-flipped"); break;
                case 851:
                {
                    // Code-built models seen low: the end of a railway bed and a forestry office must read solid.
                    interaction.CancelGesture(); SelectTool(TerrainEditTool.Inspect);
                    if (captureRoadU < 0) break;
                    var map = world.Map;
                    for (int dv = 6; dv < 12 && captureRailTile < 0; dv++) {
                        int from = map.GetTile(captureRoadU, captureRoadV + dv)?.Id ?? -1, to = map.GetTile(captureRoadU + 6, captureRoadV + dv)?.Id ?? -1;
                        if (from < 0 || to < 0) continue;
                        var plan = world.Logistics.PlanTrack(from, to);
                        if (plan.Problem != null) continue;
                        world.QueueRailBuild(plan);
                        captureRailTile = from;
                    }
                    world.QueuePlaceForestryOffice(map.GetTile(captureRoadU + 2, captureRoadV - 2).Id);
                    world.ExecutePendingCommands();
                    if (world.TryGetTileCenter(captureRailTile, out var railEnd)) FocusOn(railEnd, 45f);
                    break;
                }
                case 860: camera.StepTilt(-1); camera.StepTilt(-1); break;
                case 880: Save("26-rail-end-low"); break;
                case 881:
                    if (world.TryGetTileCenter(world.Map.GetTile(captureRoadU + 2, captureRoadV - 2).Id, out var office)) FocusOn(office, 60f);
                    break;
                case 910: Save("27-office-low"); break;
                case 911: camera.StepTilt(1); camera.StepTilt(1); break;
                case 941:
                {
                    // A worn earth road: from fresh, to a first pair of tracks, to several deep ones.
                    interaction.CancelGesture();
                    if (captureRoadU < 0) break;
                    ChooseVerb(Verb.Build); SelectTool(TerrainEditTool.Road);
                    interaction.RoadSurface = ForesTycoon.Map.RoadPaving.Dirt;
                    if (world.TryGetTileCenter(world.Map.GetTile(captureRoadU + 2, captureRoadV + 2).Id, out var road)) FocusOn(road, 28f);
                    break;
                }
                case 945:
                {
                    if (captureRoadU < 0) break;
                    HoverTile(captureRoadU, captureRoadV + 2); interaction.BeginPrimaryGesture();
                    HoverTile(captureRoadU + 4, captureRoadV + 2); interaction.UpdateGesture(); interaction.EndPrimaryGesture(false);
                    world.ExecutePendingCommands();
                    interaction.CancelGesture(); SelectTool(TerrainEditTool.Inspect);
                    float[] wear = { 0, .05f, .2f, .4f, .65f };
                    for (int i = 0; i < wear.Length; i++) world.Map.WearRoad(world.Map.GetTile(captureRoadU + i, captureRoadV + 2).Id, wear[i]);
                    break;
                }
                case 960: Save("29-dirt-road-wear"); break;
                case 961:
                {
                    // The rail tool shows its section as a ghost track, as the road tool shows a ghost road.
                    interaction.CancelGesture();
                    if (captureRoadU < 0) break;
                    SelectTool(TerrainEditTool.RailTrack);
                    FrameCaptureStroke();
                    break;
                }
                case 965:
                    if (captureRoadU < 0) break;
                    HoverTile(captureRoadU + 6, captureRoadV + 1); interaction.BeginPrimaryGesture();
                    break;
                case > 966 and < 976:
                    if (captureRoadU < 0) break;
                    if (frameIndex < 970) HoverTile(captureRoadU + 7, captureRoadV + 1);
                    else HoverTile(captureRoadU + 9, captureRoadV + 3);
                    interaction.UpdateGesture();
                    break;
                case 990: Save("28-rail-ghost"); break;
                case 991: interaction.CancelGesture(); SelectTool(TerrainEditTool.Inspect); ResetCamera(); break;
                case 1010: Save("30-compartment-plates"); break;
                // Ordinary play with the compartment layer on: thin lines and names, no wash.
                case 1011: if (world.TryGetTileCenter(captureParcelTile, out var layer)) FocusOn(layer, 30); break;
                case 1030: Save("31-compartment-layer"); break;
                // Close on a rounded corner: the line must stay whole where it turns.
                case 1031:
                    SelectTool(TerrainEditTool.Compartment);
                    if (captureU >= 0 && world.TryGetTileCenter(world.Map.GetTile(captureU + 2, captureV + 2).Id, out var corner)) FocusOn(corner, 90);
                    break;
                case 1050: Save("32-compartment-corner"); break;
                // The boundary brush in mid-stroke, then the saved free shape in ordinary play.
                case 1051:
                    if (world.TryGetTileCenter(captureParcelTile, out var brushed)) FocusOn(brushed, 34);
                    management.SelectTile(captureParcelTile); management.Selection.Select(world, captureParcelTile);
                    management.Selection.EditBoundary(world);
                    management.Selection.Paint(world, world.Map.GetTile(captureU - 2, captureV + 3).Id, true);
                    management.Selection.Paint(world, world.Map.GetTile(captureU + 1, captureV + 3).Id, false);
                    break;
                case 1070: Save("33-boundary-brush"); break;
                case 1071:
                    management.Selection.ReleaseStroke(world);
                    CompartmentPanel.ConfirmBoundary(world, management.Selection, management.SelectTile);
                    SelectTool(TerrainEditTool.Inspect);
                    break;
                case 1090: Save("34-free-shape"); break;
                case 1091: Close(); break;
            }
        }

        private void RunOakTour()
        {
            Directory.CreateDirectory(captureDirectory);
            if (frameIndex == 1) simulationClock.IsPaused = true;
            var site = world.Logistics.Sites[0];
            world.TryGetTileCenter(site.Tiles[0], out var stand);
            world.TryGetTileCenter(world.Logistics.Stacks[1].Tile, out var landing);
            void Save(string name) => SaveCapture(name);
            if (frameIndex == 30) { Save("estate"); FocusOn(stand, 20); }
            if (frameIndex == 75) { Save("stand"); FocusOn(stand, 42); }
            if (frameIndex == 130) Save("oak");
            if (frameIndex >= 131 && frameIndex <= 220) {
                Save($"pan-{frameIndex - 131:D3}");
                float t = (frameIndex - 130) / 90f;
                t = t * t * (3 - 2 * t);
                FocusOn(Vector3.Lerp(stand, landing, t), 42 - 15 * t);
            }
            if (frameIndex == 221) {
                Save("landing");
                GameSpeed = 1;
                simulationClock.IsPaused = false;
                oakWorkStarted = frameClock.TotalTimeSeconds;
            }
            if (frameIndex <= 221) return;
            // Seek between camera shots without changing the played-back machine motion.
            if (!simulationClock.IsPaused && simulationClock.PendingSimulationSeconds < simulationClock.StepSeconds)
                simulationClock.RequestTime(.5);
            if (frameClock.TotalTimeSeconds - oakWorkStarted > 180)
                throw new System.InvalidOperationException($"Oak haul did not complete work shot {oakWorkShot}.");
            if (oakHoldUntil != 0) {
                if (frameIndex < oakHoldUntil) return;
                Save(oakWorkShot == 0 ? "grapple" : "truck");
                if (oakWorkShot == 0) {
                    oakCycleStart = world.SimulationTick;
                    GameSpeed = 1;
                }
                oakWorkShot++;
                oakHoldUntil = 0;
                simulationClock.IsPaused = oakCycleStart.HasValue;
            }
            var fleet = world.Logistics;
            var machine = fleet.Machines.Find(m => m.Kind == ForestMachineKind.Forwarder);
            var truck = fleet.Trucks[0].Vehicle;
            if (oakCycleStart is ulong start) {
                ulong elapsed = world.SimulationTick - start;
                if (world.SimulationTick != oakLastSample) {
                    Save($"work-{elapsed:D4}");
                    if (oakLastSample.HasValue && machine.LogContacts > oakContact)
                        System.Console.WriteLine($"Oak haul work clip: timber contact at tick {elapsed}.");
                    oakContact = machine.LogContacts;
                    oakLastSample = world.SimulationTick;
                    if (elapsed < 300 && machine.State == ForestMachineState.Unloading)
                        simulationClock.RequestTime(simulationClock.StepSeconds * 2);
                }
                if (elapsed < 300 && machine.State == ForestMachineState.Unloading) return;
                oakCycleStart = null;
                simulationClock.IsPaused = false;
                GameSpeed = 1;
            }
            long actor = oakWorkShot switch {
                0 when machine.State == ForestMachineState.Unloading && machine.LogTransferVolume > 0 => machine.Id,
                1 when truck != null && truck.CargoAmount > 0 && truck.CurrentSpeed > .001 => ActorPresentationEvents.TruckId(truck),
                _ => -1
            };
            foreach (var sample in presenter.Frame.Emitters) {
                if (actor != sample.Id) continue;
                simulationClock.IsPaused = true;
                FocusOn(sample.Position + Vector3.UnitZ * .6f, 65);
                oakHoldUntil = frameIndex + 8;
                break;
            }
            if (oakWorkShot == 2 && fleet.Mills[0].Received >= 1) {
                System.Console.WriteLine($"Oak haul reached the mill at tick {world.SimulationTick}, delivered {fleet.Mills[0].Received:F2} m³, income {fleet.Income:F2} eFt.");
                Close();
            }
        }

        // Runs the real viewport, HUD, world, wall-clock simulation runner and diorama.
        // No synchronous meshes, fixture world, artificial weather or accelerated year.
        private void RunSeasonalCapture()
        {
            if (frameIndex == 1)
            {
                simulationClock.IsPaused = true;
                int rows = world.Map.Settings.TileRows, columns = world.Map.Settings.TileColumns;
                int bestId = 0, bestScore = -1;
                for (int u = 3; u < columns - 3; u++)
                for (int v = 3; v < rows - 3; v++)
                {
                    int trees = 0;
                    var species = new System.Collections.Generic.HashSet<ForestSpecies>();
                    for (int du = -2; du <= 2; du++)
                    for (int dv = -2; dv <= 2; dv++)
                        if (world.TryGetForestStand((u + du) * rows + v + dv, out var stand))
                        { trees++; species.Add(stand.Species); }
                    int score = trees + species.Count * 10;
                    if (score > bestScore) { bestScore = score; bestId = u * rows + v; }
                }
                if (!world.TryGetTileCenter(bestId, out var centre))
                    throw new System.InvalidOperationException("No seasonal capture forest centre.");
                FocusOn(centre + new OpenTK.Mathematics.Vector3(0, 0, 2), 45);
            }
            if (frameClock.TotalTimeSeconds > 60 + world.Environment.ForestYearSeconds) // a large estate reaches a fraction of 48x
                throw new System.InvalidOperationException("Seasonal viewport capture timed out.");
            int visible = world.VisibleChunkCount, near = world.ReadyVisibleForestChunks(ForestLod.Near);
            if (!seasonalCaptureStarted)
            {
                if (frameIndex < 30 || visible == 0 || near != visible) return;
                seasonalCaptureStarted = true;
                GameSpeed = ForestCalendar.MaximumSpeed;
                simulationClock.IsPaused = false;
                return;
            }
            if (near != visible || world.ReadyVisibleForestChunks(ForestLod.Medium) != 0
                || world.ReadyVisibleForestChunks(ForestLod.Far) != 0)
                throw new System.InvalidOperationException($"Close-up seasonal LOD degraded: near={near}, visible={visible}.");
            if (GameSpeed != ForestCalendar.MaximumSpeed && world.HasQueuedOrRunningCommands) return;
            if (!world.Graphics.Diorama || GameSpeed != ForestCalendar.MaximumSpeed)
                throw new System.InvalidOperationException($"Seasonal capture lost the diorama or {ForestCalendar.MaximumSpeed}x speed.");
            seasonalCaptureFrames++;
            double year = world.Environment.Time / world.Environment.ForestYearSeconds;
            if (year + 1e-6 >= seasonalCaptureSample / 24.0)
            {
                string name = $"season-{seasonalCaptureSample:D2}";
                SaveCapture(name);
                System.Console.WriteLine($"{name}: year={year:F4}, speed={GameSpeed}, Near={near}/{visible}, diorama={world.Graphics.Diorama}, frame={frameIndex}, rebuilt={world.ForestChunkRebuilds}");
                seasonalCaptureSample++;
            }
            if (seasonalCaptureSample > 48)
            {
                RenderDevice.CheckErrors("maximum-speed seasonal close-up viewport");
                System.Console.WriteLine($"Seasonal viewport passed: {seasonalCaptureFrames} frames, two years at {ForestCalendar.MaximumSpeed}x, all visible chunks stayed Near, diorama retained.");
                Close();
            }
        }
    }
}
