using System;
using System.Diagnostics;
using System.Linq;
using ImGuiNET;
using OpenTK.Mathematics;
using NVec2 = System.Numerics.Vector2;

namespace ForesTycoon
{
    sealed partial class Viewport
    {
        private StartupWorldLoad startup;
        private bool loadingPresented;
        private readonly string sceneProject;
        private RuleProject handoffProject;
        private SetRuleProjectCommand handoffCommand;

        private void RenderLoadingFrame()
        {
            isLoaded = false;
            if (startup == null && !modelsPrepared) { modelsPrepared = true; PrepareModels(); }
            // Present once before constructing the world so the very first expensive
            // initialization is covered too. GPU preparation remains on its owner thread.
            if (loadingPresented)
            {
                if (world == null)
                {
                    startup ??= new StartupWorldLoad(sceneProject, resumeWorld,
                        handoffProjectPath == null ? SaveRuntimePolicy.RequireCurrent : SaveRuntimePolicy.Handoff, rendering: true);
                    if (!startup.TryTake(out world)) { DrawLoadingScreen(); return; }
                    if (RememberDisplayPreferences)
                        world.Graphics.CurvedEstate = DisplayPreference.Read(DisplayPreference.TerrainFile, TerrainGeneration.Curved) == TerrainGeneration.Curved;
                    worldLoad.MapChanged(world);
                    world.Graphics.ForestQuality.Mode = captureDirectory == null ? ForestDetailMode.Adaptive : ForestDetailMode.Camera;
                    if (handoffProjectPath != null) {
                        handoffProject = RuleProject.FromJson(System.IO.File.ReadAllText(handoffProjectPath));
                        handoffCommand = world.QueueRuleProject(handoffProject);
                    }
                    simulationClock.Reset(world.SimulationTick);
                    if (FenceProbe != null || WildlifeProbe != null) simulationClock.IsPaused = true;
                    currentMapTiles = world.MapTileColumns;
                    FrameCompactEstate();
                    if (profileHaulPan) {
                        var sites = world.Logistics.Sites;
                        if (sites.Count == 0 || !world.Map.TryGetTileCenter(sites[0].Tiles[0], out var focus))
                            throw new InvalidOperationException("Haul profiling requires a designated forest site.");
                        FocusOn(focus, 10);
                        profileOrigin = screenX;
                        haulOriginY = screenY;
                    }
                    world.Graphics.InspectGrid = true;
                    if (world.Tuning[Tune.ForestWorkReach] > 0) world.Graphics.ShowGrid = false;
                    interaction = new WorldInteractionController(world) { TargetPicked = SendTargetPicked, RailPicked = RailPicked, HaulStopPicked = PickHaulStop,
                        CompartmentPoint = PickCompartmentPoint, CompartmentReleased = () => management.Selection.ReleaseStroke(world),
                        EditingStems = () => management.Selection.EditingStems, PreviewThinning = PreviewThinGesture };
                    if (profileNetwork) {
                        world.Graphics.CurvedEstate = true;
                        ShowTraffic(world.Logistics.Trucks.Find(t => t.Source != null && t.OnHaul)
                            ?? throw new InvalidOperationException("Network profiling requires an active haul."));
                        world.Logistics.Traffic.Network = true;
                    }
                }
                if (startup.PrepareView(world, CreateWorldRenderContext)) {
                    loadingPresented = false;
                    isLoaded = true;
                    if (startupForestDetailMode is ForestDetailMode mode)
                        world.Graphics.ForestQuality.Mode = mode;
                    else if (RememberDisplayPreferences)
                        world.Graphics.ForestQuality.Mode = DisplayPreference.Read(DisplayPreference.ForestDetailFile, ForestDetailMode.Adaptive);
                    frameClock.Reset();
                    SetupViewport();
                }
            }
            else loadingPresented = true;

            DrawLoadingScreen();
            if (isLoaded && handoffCommand != null) {
                if (handoffCommand.AppliedTick is not ulong tick || world.BoundaryPending)
                    throw new InvalidOperationException("Az átadott szabályprojekt alkalmazása nem fejeződött be.");
                ruleProjectLink.AdoptHandoff(world, handoffProject, tick);
                new RuntimeHandoffAcknowledgement(handoffProject.ContentRevision(), handoffProject.Algorithms?.Revision, tick)
                    .Write(runtimeAcknowledgement);
                handoffCommand = null; handoffProject = null;
            }
        }

        private bool modelsPrepared;
        // The heavy files that would otherwise be decoded mid-game, when the first elk, mill, truck or log comes into view.
        private static void PrepareModels()
        {
            string[] files = { "Wildlife/elk.glb", "Buildings/sawmill.glb", "Licensed/log-001.glb", "Licensed/harvester.glb", "Licensed/forwarder.glb" };
            ForesTycoon.Models.AnimatedGlbModel.Prepare(files.Select(f => System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", f)).Append(VehicleRenderer.ModelPath())
                .Concat(Enumerable.Range(0, ForestMachineRenderer.PileShapes.Length).Select(ForestMachineRenderer.PilePath)));
        }

        private void DrawLoadingScreen()
        {
            RenderDevice.SetViewport(FramebufferWidth, FramebufferHeight);
            RenderDevice.Clear(new Vector4(.045f, .075f, .055f, 1));
            float scale = DpiScale;
            imgui.Update(Width, Height, FramebufferWidth, FramebufferHeight, new NVec2(scale, scale), 1f / 60);
            ImGui.SetNextWindowPos(new NVec2(Width * .5f, Height * .5f), ImGuiCond.Always, new NVec2(.5f));
            ImGui.SetNextWindowSize(new NVec2(Math.Min(460, Width), 0));
            ImGui.Begin("Pálya betöltése", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove |
                ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.AlwaysAutoResize);
            ImGui.TextUnformatted("ForesTycoon");
            ImGui.Spacing();
            ImGui.TextUnformatted(world == null ? startup?.Stage ?? "A táj létrehozása…" : "Erdők és pályaelemek előkészítése…");
            if (world == null) {
                // Generation has no meaningful total yet: show activity, not a fabricated percentage.
                var start = ImGui.GetCursorScreenPos();
                var size = new NVec2(Math.Max(1, ImGui.GetContentRegionAvail().X), ImGui.GetFrameHeight());
                ImGui.InvisibleButton("##loading-activity", size);
                var draw = ImGui.GetWindowDrawList();
                draw.AddRectFilled(start, start + size, ImGui.GetColorU32(ImGuiCol.FrameBg), 3);
                float block = size.X * .22f;
                float x = (float)(.5 - .5 * Math.Cos(ImGui.GetTime() * 3)) * (size.X - block);
                draw.AddRectFilled(start + new NVec2(x, 0), start + new NVec2(x + block, size.Y), ImGui.GetColorU32(ImGuiCol.PlotHistogram), 3);
            }
            else ImGui.ProgressBar(startup.GeometryProgress, new NVec2(-1, 0));
            ImGui.TextWrapped("A terep és a kezdő nézet fái betöltődnek.");
            ImGui.End();
            imgui.Render();
            RenderBackendSelection.Window.Present(this);
        }
    }
}
