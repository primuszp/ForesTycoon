using System;
using System.Collections.Generic;
using System.Diagnostics;
using ImGuiNET;
using OpenTK.Mathematics;
using NVec2 = System.Numerics.Vector2;

namespace ForesTycoon
{
    sealed partial class Viewport
    {
        private IEnumerator<float> mapPreparation;
        private IEnumerator<int> worldCreation;
        private readonly WorkResult<GameWorld> createdWorld = new();
        private bool loadingPresented;
        private float loadingProgress;
        private string loadingStage = "A táj létrehozása…";
        private readonly string sceneProject;
        private RuleProject handoffProject;
        private SetRuleProjectCommand handoffCommand;

        private void RenderLoadingFrame()
        {
            isLoaded = false;
            // Present once before constructing the world so the very first expensive
            // initialization is covered too. GPU preparation remains on its owner thread.
            if (loadingPresented)
            {
                if (world == null)
                {
                    void Stage(string stage) { if (!string.IsNullOrEmpty(stage)) loadingStage = stage; }
                    worldCreation ??= (resumeWorld == null
                        ? WorldLoader.CreateStartWork(createdWorld, sceneProject, reportStage: Stage)
                        : WorldLoader.CreateSavedWork(createdWorld, resumeWorld, handoffProjectPath == null ? SaveRuntimePolicy.RequireCurrent : SaveRuntimePolicy.Handoff, true, Stage)).GetEnumerator();
                    long creationStarted = Stopwatch.GetTimestamp();
                    int slices = 0;
                    while (slices++ < 4096 && Stopwatch.GetElapsedTime(creationStarted).TotalMilliseconds < 4) {
                        if (worldCreation.MoveNext()) continue;
                        worldCreation.Dispose(); worldCreation = null; world = createdWorld.Value; break;
                    }
                    if (world == null) { DrawLoadingScreen(); return; }
                    world.Graphics.ForestQuality.Mode = captureDirectory == null ? ForestDetailMode.Adaptive : ForestDetailMode.Camera;
                    if (handoffProjectPath != null) {
                        handoffProject = RuleProject.FromJson(System.IO.File.ReadAllText(handoffProjectPath));
                        handoffCommand = world.QueueRuleProject(handoffProject);
                    }
                    simulationClock.Reset(world.SimulationTick);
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
                    interaction = new WorldInteractionController(world) { TargetPicked = SendTargetPicked };
                }
                if (world.ForegroundPending) {
                    long commandsStarted = Stopwatch.GetTimestamp();
                    do { world.ContinueCommands(); }
                    while (world.ForegroundPending && Stopwatch.GetElapsedTime(commandsStarted).TotalMilliseconds < 4);
                    if (world.ForegroundPending) { DrawLoadingScreen(); return; }
                }
                mapPreparation ??= world.PrepareMapGeometry(CreateWorldRenderContext()).GetEnumerator();
                long started = Stopwatch.GetTimestamp();
                do
                {
                    if (!mapPreparation.MoveNext())
                    {
                        mapPreparation.Dispose(); mapPreparation = null;
                        loadingProgress = 1;
                        loadingPresented = false;
                        isLoaded = true;
                        if (startupForestDetailMode is ForestDetailMode mode)
                            world.Graphics.ForestQuality.Mode = mode;
                        else if (RememberForestDetail)
                            world.Graphics.ForestQuality.Mode = ForestDetailPreference.Read();
                        frameClock.Reset();
                        SetupViewport();
                        break;
                    }
                    loadingProgress = mapPreparation.Current;
                }
                while (Stopwatch.GetElapsedTime(started).TotalMilliseconds < 4);
            }
            else
            {
                loadingProgress = 0;
                loadingPresented = true;
            }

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
            ImGui.TextUnformatted(world == null ? loadingStage : "Erdők és pályaelemek előkészítése…");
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
            else ImGui.ProgressBar(loadingProgress, new NVec2(-1, 0));
            ImGui.TextWrapped("A terep és a kezdő nézet fái betöltődnek.");
            ImGui.End();
            imgui.Render();
            RenderBackendSelection.Window.Present(this);
        }
    }
}
