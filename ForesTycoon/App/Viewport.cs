using System;
using System.Drawing;
using System.IO;
using ForesTycoon.Audio;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;
using ImGuiNET;
using NVec2 = System.Numerics.Vector2;
using NVec4 = System.Numerics.Vector4;

namespace ForesTycoon
{
    /// <summary>
    /// Izometrikus OpenGL viewport – Transport Tycoon stílusú terepnézet.
    /// Bal egér: forgatás (csak roty, rotx rögzített az izometrikus szögön).
    /// Jobb egér: pan (eltolás).
    /// Görgő: zoom.
    /// </summary>
    sealed partial class Viewport : RenderGameWindow
    {
        // ── Vetítési paraméterek ─────────────────────────────────────────────

        // ── Kamera állapot ───────────────────────────────────────────────────
        private readonly IsometricCamera camera = new IsometricCamera();
        private float zoom { get => camera.Zoom; set => camera.Zoom = value; }
        private float targetZoom { get => camera.TargetZoom; set => camera.TargetZoom = value; }
        private float rotx => camera.Tilt;
        private float roty { get => camera.Yaw; set => camera.Yaw = value; }
        private float targetRotY { get => camera.TargetYaw; set => camera.TargetYaw = value; }
        private double screenX { get => camera.ScreenX; set => camera.ScreenX = value; }
        private double screenY { get => camera.ScreenY; set => camera.ScreenY = value; }
        private double mouseX  = 0;
        private double mouseY  = 0;

        private readonly GameSceneInput sceneInput;
        private bool rotationPivotActive;
        private bool rotationPivotKeepsScreenPoint;
        private Vector3 rotationPivotWorld;
        private int rotationPivotScreenX;
        private int rotationPivotScreenY;

        // ── OpenGL mátrixok (koordináta-visszaszámításhoz) ───────────────────
        private Matrix4d pickViewProjection;
        private int pickWidth, pickHeight;
        private Matrix4 projection = Matrix4.Identity;
        private Matrix4 modelView = Matrix4.Identity;
        private bool pickMatricesReady;
        private Vector3  worldPos    = new Vector3();

        // ── Játékállapot ─────────────────────────────────────────────────────
        private bool         nodeHovered  = false;
        private GameWorld    world        = null;
        private readonly RuleProjectLink ruleProjectLink;
        private readonly string resumeWorld;
        private WorldInteractionController interaction;

        private bool         isLoaded     = false;
        private bool glResourcesDisposed;
        private ImGuiController imgui;
        private DioramaPostProcess postProcess;
        protected override ImGuiController UiController => imgui;
        private readonly FrameClock frameClock = new FrameClock();
        private readonly SimulationFrameRunner simulation = SimulationFrameRunner.Interactive();
        private FixedStepClock simulationClock => simulation.Clock;
        internal const double GamePace = ForestCalendar.OperationalPace;
        private int GameSpeed { get => world.Calendar.Speed; set => world.QueueCalendarSpeed(value); }
        private readonly FramePerformanceMonitor performance = new FramePerformanceMonitor();
        private IForestFrameTiming forestFrameTiming;
        private ForestDetailMode? sampledForestMode;
        private readonly ForestDetailMode? startupForestDetailMode;
        private bool forestDetailSaveFailed;
        private string graphicsAdapter;
        private bool RememberDisplayPreferences => captureDirectory == null && !smokeTestFrameLimit.HasValue;
        private bool samplingForestTime;
        private double nextForestMemorySample;
        private ulong frameIndex;
        private int currentMapTiles = 64;
        private const int MaximumVisibleTiles = 64;
        private bool frameInProgress;
        private readonly ulong? smokeTestFrameLimit;

        private int Width => Math.Max(1, ClientSize.X);
        private int Height => Math.Max(1, ClientSize.Y);
        private float DpiScale => Width > 0 ? Math.Max(1f, FramebufferSize.X / (float)Width) : 1f;
        private int FramebufferWidth => Math.Max(1, FramebufferSize.X);
        private int FramebufferHeight => Math.Max(1, FramebufferSize.Y);

        private static Vector3 WorldToView(Vector3 point, float tiltDegrees, float yawDegrees)
            => new IsometricView(tiltDegrees, yawDegrees).Transform(point);

        private bool IsFullTerrainVisible()
        {
            if (world == null) return true;

            world.GetWorldBounds(out Vector3 min, out Vector3 max);
            new IsometricView(rotx, roty).ProjectBounds(min, max, out var lower, out var upper);

            double visibleMinX = screenX;
            double visibleMinY = screenY;
            double visibleMaxX = screenX + Width / zoom;
            double visibleMaxY = screenY + Height / zoom;
            const double margin = 2.0;

            return lower.X >= visibleMinX - margin
                && upper.X <= visibleMaxX + margin
                && lower.Y >= visibleMinY - margin
                && upper.Y <= visibleMaxY + margin;
        }

        private void BeginRotationPivot(int screenPixelX, int screenPixelY, Vector3 pivotWorld)
        {
            rotationPivotActive = true;
            rotationPivotKeepsScreenPoint = !IsFullTerrainVisible();
            rotationPivotWorld = pivotWorld;
            rotationPivotScreenX = screenPixelX;
            rotationPivotScreenY = screenPixelY;
        }

        private void SetRotationTargetAroundPivot(float newYaw, int screenPixelX, int screenPixelY, Vector3 pivotWorld)
        {
            if (!rotationPivotActive)
                BeginRotationPivot(screenPixelX, screenPixelY, pivotWorld);

            targetRotY = newYaw;
        }

        private void ApplyRotationPivotCompensation()
        {
            if (!rotationPivotActive || !rotationPivotKeepsScreenPoint) return;

            Vector3 pivotView = WorldToView(rotationPivotWorld, rotx, roty);
            screenX = pivotView.X - rotationPivotScreenX / zoom;
            screenY = pivotView.Y - (Height - rotationPivotScreenY) / zoom;
        }

        private void EndRotationPivotIfSettled()
        {
            if (sceneInput.Button == MouseButton.Left) return;
            if (Math.Abs(targetRotY - roty) <= 0.01f)
            {
                rotationPivotActive = false;
                rotationPivotKeepsScreenPoint = false;
            }
        }

        private void ClearRotationPivot()
        {
            rotationPivotActive = false;
            rotationPivotKeepsScreenPoint = false;
        }

        // ── Háttérszín (referenciakép alapján) ──────────────────────────────
        private static readonly Color BG_COLOR = Color.FromArgb(44, 53, 64);

        // ────────────────────────────────────────────────────────────────────
        public Viewport(ulong? smokeTestFrameLimit = null, string captureDirectory = null, bool visible = true, bool captureSeasons = false,
            string resumeWorld = null, string sceneProject = null,
            FrameProfileOptions profile = null, ForestDetailMode? forestDetailMode = null, bool captureOakTour = false) : base(
            new GameWindowSettings
            {
                UpdateFrequency = 0
            },
            RenderBackendSelection.Window.CreateSettings("ForesTycoon", new Vector2i(1280,720), visible, drawableSamples: 0))
        {
            sceneInput = new(camera, UpdateHover, (x, y) => BeginRotationPivot(x, y, worldPos),
                ClearRotationPivot, () => world.ClearHover(), (yaw, x, y) => SetRotationTargetAroundPivot(yaw, x, y, worldPos));
            this.smokeTestFrameLimit = smokeTestFrameLimit;
            this.captureDirectory = captureDirectory;
            this.captureSeasons = captureSeasons;
            this.captureOakTour = captureOakTour;
            this.resumeWorld = resumeWorld;
            this.sceneProject = sceneProject;
            if (profile != null) {
                frameProfilePath = profile.Path;
                profilePan = profile.Pan;
                profileHaulPan = profile.HaulPan;
                profileNetwork = profile.Network;
                profileFrameOnly = profile.FrameOnly || profile.Pipelined;
                profileCpuPasses = profile.CpuPasses;
                profilePipelined = profile.Pipelined || profile.CpuPasses;
                profileSpeed = profile.Speed;
            }
            startupForestDetailMode = forestDetailMode;
            // A fresh start runs the opening scene, which the editor's Apply also saves: the published copy is adopted, not re-applied.
            ruleProjectLink = new(path: sceneProject, backgroundFileReads: true,
                adoptRunning: sceneProject == null && (resumeWorld != null || WorldLoader.OpeningScenePath() != null));
        }

        protected override void LoadScene()
        {
            try
            {
                // Vsync paces frames evenly to the display; profiles and smoke runs measure the unthrottled frame.
                RenderBackendSelection.Window.SetSwapInterval(this, frameProfilePath == null && smokeTestFrameLimit == null ? 1 : 0);
                graphicsAdapter = RenderDevice.Backend.RendererName;
                if (profileNetwork) {
                    WindowBorder = WindowBorder.Hidden;
                    ClientSize = new Vector2i(1920, 1080);
                }
                postProcess = new DioramaPostProcess(multisampleScene: true);
                simulationClock.Speed = GamePace;
                imgui = GameIconAtlas.CreateUi(ImGuiController.Hud, rasterScale: DpiScale);
                HudTheme.Apply();
                isLoaded = false;
                frameClock.Reset();
                simulationClock.Reset();
                SetupViewport();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Viewport initialization failed:\n" + ex);
                throw;
            }
        }

        // ── Vetítési mátrix beállítása ───────────────────────────────────────
        private void SetupViewport()
        {
            if (!isLoaded) return;

            int fbWidth = FramebufferWidth;
            int fbHeight = FramebufferHeight;
            RenderDevice.SetViewport(fbWidth, fbHeight);
            projection = WorldView.Projection(camera, Width, Height, pixelCentred: true);
        }

        // ── Rajzolás ─────────────────────────────────────────────────────────
        private void Render(double elapsedSeconds)
        {
            var forestTiming = world.Graphics.ForestTiming;
            forestTiming?.BeginFrame(frameIndex);
            // Loading/UI frames precede the scene; establish the 3D depth state on every frame.
            // Without it the slab draws over the terrain and post-processing receives no scene depth.
            frameProfile?.Mark("viewport.setup", true);
            RenderDevice.InitializeFrameState();
            // The studio backdrop follows the sky: warm at dusk, deep blue at night (last frame's light).
            Vector3 backdrop = new Vector3(BG_COLOR.R / 255f, BG_COLOR.G / 255f, BG_COLOR.B / 255f) * Rendering.Daylight.Current.SkyTint;

            modelView = camera.CreateViewMatrix();
            RenderDevice.SetCamera(modelView * projection);
            CapturePickMatrices();

            frameIndex++;

            RenderContext renderContext = CreateWorldRenderContext();
            var selected = management.Selection;
            selected.Select(world, management.SelectedTile);
            world.SetParcelSelection(interaction.ActiveTool == TerrainEditTool.TimberHaul ? HaulBoundary() :
                ShowCompartmentSelection ? selected : null, UiCapturesPointer ? -1 : world.HoveredTileId);
            UpdateCompartmentPlates(ShowCompartmentSelection ? selected.Parcel : null);
            frameProfile?.Mark("viewport.setup", false);
            var output = new SceneFrameOutput(postProcess, FramebufferWidth, FramebufferHeight, DpiScale,
                new Vector4(backdrop, BG_COLOR.A / 255f), UpdateDioramaFocus);
            presenter.Present(world, renderContext, modelView, output, simulationClock.IsPaused, IsFocused, elapsedSeconds);
            CheckProbes();
            DrawFrameInterface(renderContext);

            if (smokeTestFrameLimit.HasValue && frameIndex == 10)
                ValidateSmokeFramebuffer();
            if (captureDirectory != null)
                RunCaptureScript();
            TakeAskedPicture();
            // The menu smoke test can leave a picture of each page for a person (or a reviewer) to look at.
            if (menuSmoke && menuSmokeFrames % 4 == 2 &&
                Environment.GetEnvironmentVariable("FORESTYCOON_MENU_PICTURES") is { Length: > 0 } pictures) {
                System.IO.Directory.CreateDirectory(pictures);
                FramebufferCapture.SavePng(System.IO.Path.Combine(pictures, (menuPage != MenuPage.Closed ? menuPage.ToString() : yearReview == null ? "FirstSteps-" + session.FirstStepsDone : "Review-" + (yearReview.Completed ? "Completed" : yearReview.Outcome)) + ".png"),
                    FramebufferWidth, FramebufferHeight);
            }
        }


        private void DrawFrameInterface(RenderContext context)
        {
            var forestTiming = world.Graphics.ForestTiming;
            if (forestTiming?.Recording == true) {
                var workload = world.GetForestFrameWorkload();
                bool settled = sceneInput.Button == null && Math.Abs(zoom - targetZoom) <= .01f &&
                    Math.Abs(roty - targetRotY) <= .01f;
                forestTiming.EndFrame(context.TotalTimeSeconds, workload with { Ready = workload.Ready && settled });
            }

            frameProfile?.Mark("viewport.hud", true);
            DrawImGui();
            frameProfile?.Mark("viewport.hud", false);

        }

        private double animationSeconds;
        private readonly ForestTempoMeter tempoMeter = new();

        private RenderContext CreateWorldRenderContext()
        {
            bool isTerrainEditTool = interaction.ActiveTool == TerrainEditTool.Raise || interaction.ActiveTool == TerrainEditTool.Lower;
            bool isRotating = interaction.ActiveTool == TerrainEditTool.Inspect && sceneInput.Button == MouseButton.Left;
            bool showTileHighlight = WildlifeProbe == null && FenceProbe == null && HaulCycle?.InspectStand != true && !isTerrainEditTool && !isRotating && !(captureOakTour && frameIndex > 220);
            float markerPixelRadius = Math.Max(4.0f, Math.Min(zoom * 0.55f, 9.0f));
            float nodeMarkerRadius = markerPixelRadius / Math.Max(zoom, 0.001f);

            // Ticks run late or in bursts under fast-forward load; the animation follows the frame clock instead.
            if (!simulationClock.IsPaused && simulationClock.Speed > 0) {
                animationSeconds += frameClock.DeltaTimeSeconds;
                tempoMeter.Sample(animationSeconds, world.DaysRun, world.DaySeconds, world.EffectiveCalendarSpeed);
                world.MeasuredCalendarSpeed = tempoMeter.Speed;
            }
            return WorldView.Context(frameClock.TotalTimeSeconds, frameClock.DeltaTimeSeconds, frameIndex, simulationClock, camera, Width, Height,
                zoom * FramebufferWidth / Math.Max(1, Width), isTerrainEditTool, showTileHighlight, nodeMarkerRadius) with { AnimationSeconds = animationSeconds };
        }

        private void ValidateSmokeFramebuffer()
        {
            int width = Math.Min(64, FramebufferWidth);
            int height = Math.Min(64, FramebufferHeight);
            byte[] pixels = new byte[width * height * 4];
            RenderDevice.ReadPixels((FramebufferWidth - width) / 2, (FramebufferHeight - height) / 2,
                width, height, pixels);

            for (int i = 0; i < pixels.Length; i += 4)
            {
                if (Math.Abs(pixels[i] - BG_COLOR.R) > 2
                    || Math.Abs(pixels[i + 1] - BG_COLOR.G) > 2
                    || Math.Abs(pixels[i + 2] - BG_COLOR.B) > 2)
                    return;
            }

            throw new InvalidOperationException("OpenGL core smoke test rendered only the clear color in the center sample.");
        }

        private double audioFrameMs;

        private bool RunFrame(double elapsedSeconds)
        {
            if (frameInProgress || !isLoaded || IsExiting || Width <= 0 || Height <= 0)
                return false;

            frameInProgress = true;
            try
            {
                if (frameProfilePath != null) {
                    if (frameProfile == null && profileSpeed is int speed) {
                        simulationClock.IsPaused = speed == 0;
                        if (speed > 0) GameSpeed = speed;
                    }
                    frameProfile ??= new(frameProfilePath, FramebufferWidth, FramebufferHeight, resumeWorld ?? sceneProject ?? WorldLoader.OpeningScenePath(), profileFrameOnly, profilePipelined, profileCpuPasses);
                    frameProfile.BeginFrame();
                }
                performance.BeginFrame();
                if (profileHaulPan) frameClock.RecordTime((frameIndex + 1) / 60.0);
                else frameClock.Tick();
                if (previousHudSize.X != Width || previousHudSize.Y != Height)
                    camera.Resize(previousHudSize.X, previousHudSize.Y, Width, Height);
                RefreshPointerHover();
                UpdateCameraFrame();
                if (profileHaulPan) {
                    // One sweep across the working stand, landing and adjacent forest every six seconds.
                    double angle = frameIndex * Math.Tau / 360;
                    screenX = profileOrigin + 55 * Math.Sin(angle);
                    screenY = haulOriginY + 14 * Math.Sin(2 * angle);
                } else if (profilePan && frameProfile != null) {
                    if (frameIndex == 0) profileOrigin = screenX;
                    screenX = profileOrigin + ViewportFrameProfile.PanOffset(frameIndex);
                }
                // Apply player commands and map handoffs before drawing. Background
                // ticks can run while the GPU completes the submitted world and HUD.
                bool foreground = world.ForegroundPending || world.CommandPending;
                if (foreground) AdvanceFrameSimulation();
                SetupViewport();
                UpdateForestBudget();
                performance.BeginRender();
                Render(elapsedSeconds);
                long audioTicks = presenter.AudioTicks;
                audioFrameMs = audioTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                long simulationTicks = 0;
                if (!foreground) {
                    long start = System.Diagnostics.Stopwatch.GetTimestamp();
                    AdvanceFrameSimulation();
                    simulationTicks = System.Diagnostics.Stopwatch.GetTimestamp() - start;
                }
                frameProfile?.BeforePresent();
                long swapStarted = frameProfile == null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
                RenderBackendSelection.Window.Present(this);
                frameProfile?.EndPresent(swapStarted);
                performance.EndRender(audioTicks + simulationTicks);
                return true;
            }
            finally
            {
                frameInProgress = false;
            }
        }

        private void AdvanceFrameSimulation()
        {
            frameProfile?.Mark("viewport.simulation", true);
            performance.BeginSimulation();
            SimulationFrameResult result = default;
            if (!worldLoad.AdvancePreparation() &&
                !management.Selection.Advance(world, management.SelectedTile)) {
                world.ForestStreamCapped = true;   // the game window is the one host that must never wait for the forest
                if (simulationClock.IsPaused) world.CompleteForestDayForCommands();
                result = simulation.AdvanceWork(frameClock.SimulationDeltaSeconds, world);
            }
            bool restored = false;
            if (worldLoad.TryFinish(world, out var load)) {
                bool loaded = restored = load.Applied;
                if (loaded) {
                    ruleProjectLink.ResumeCheckpoint(world);
                    session = EstateSession.Read(loadingFile);
                    journal.Clear();
                }
                ShowToast(loaded ? "Birtok betöltve." : load.Error ?? "Betöltés megszakítva.",
                    loaded ? HudTheme.Good : HudTheme.Info);
                frameClock.Reset();
            }
            if (worldLoad.MapChanged(world)) {
                sceneInput.Reset(interaction);
                if (!restored) { journal.Clear(); recentToast = null; }
                stalledSince.Clear();
                nextStallCheck = nextIssueCheck = 0;
                firstLoadStep = null;
                firstLoadTruck = null;
                pinnedTile = -1;
                nodeHovered = false;
                currentMapTiles = world.MapTileColumns;
                focusedActor = null;
                FrameEstate();
                simulationClock.Reset(world.SimulationTick); frameClock.Reset();
                quickSaveQueued = false; afterSave = null;   // a world swap or reset drops the queued tick-boundary save with the other actions
                if (!restored) session = new();   // a generated world is free play; a loaded one brought its own session
                savedTick = world.SimulationTick; autosaveMonth = -1;
                yearReview = null; yearStartStock = null; savedByPlayer = false;
                // The first sample of this estate starts its own season, even when loading an earlier month.
                lastSeason = -1;
                showSeasonCard = resumeAfterSeasonCard = seasonCardDue = false;
                yearCardShown = default;
                world.Graphics.ForestQuality.Reset();
                forestFrameTiming?.Discard();
                nextForestMemorySample = 0;
            }
            performance.EndSimulation(result.Commands, result.Ticks, simulationClock.DroppedSimulationSeconds);
            frameProfile?.Mark("viewport.simulation", false);
        }

        private void UpdateForestBudget()
        {
            var graphics = world.Graphics;
            var quality = graphics.ForestQuality;
            bool foreground = IsFocused || frameProfilePath != null;
            bool sample = foreground && quality.Mode == ForestDetailMode.Adaptive;
            if (sample != samplingForestTime || quality.Mode != sampledForestMode) {
                forestFrameTiming?.Discard();
                quality.DiscardHistory();
                samplingForestTime = sample;
                sampledForestMode = quality.Mode;
                nextForestMemorySample = 0;
            }

            if (foreground && (sample || quality.Mode == ForestDetailMode.FixedHigh)) {
                forestFrameTiming ??= SceneRenderBackends.Current.CreateForestFrameTiming();
                if (frameClock.TotalTimeSeconds >= nextForestMemorySample) {
                    quality.NearBudgetBytes = forestFrameTiming.NearBudgetBytes(world.ForestGpuPayloadBytes);
                    nextForestMemorySample = frameClock.TotalTimeSeconds + 1;
                }
            }
            if (forestFrameTiming != null) {
                while (forestFrameTiming.TryRead(out var completed))
                    if (sample && frameClock.TotalTimeSeconds - completed.Time <= 1)
                        quality.Observe(completed);
            }
            graphics.ForestTiming = sample ? forestFrameTiming : null;
        }

        private void RefreshPointerHover()
        {
            if (world == null || sceneInput.Captured || (imgui != null && imgui.WantCaptureMouse)) return;

            int x = (int)Math.Round(MousePosition.X);
            int y = (int)Math.Round(MousePosition.Y);
            if (x < 0 || y < 0 || x >= Width || y >= Height) return;

            UpdateHover(x, y);
            interaction.UpdateGesture();
        }

        private void UpdateCameraFrame()
        {
            ClampZoomToTerrainWindow();
            camera.Update(frameClock.DeltaTimeSeconds, mouseX, mouseY);
            ApplyRotationPivotCompensation();
            EndRotationPivotIfSettled();
            if (followCar is { } car) {
                if (!world.Logistics.Offices.Contains(car.Office) || car.Phase == ForesterPhase.Parked ||
                    !ForestryLogistics.CarPose(world.Map, car, RigPresentation.RoadAlpha(simulationClock.MotionInterpolationAlpha), out cameraFocus, out _)) {
                    followCar = null;
                    return;
                }
                var view = WorldToView(cameraFocus, rotx, roty);
                screenX = view.X - Width / (2.0 * zoom);
                screenY = view.Y - Height / (2.0 * zoom);
                pickMatricesReady = false;
            }
        }

        private void ClampZoomToTerrainWindow()
        {
            if (world == null) return;

            // Never render more than MaximumVisibleTiles across, whatever the map size.
            camera.ClampMinimumZoom(Math.Max(Math.Max(1, Width) / (world.TileWidth * (float)MaximumVisibleTiles),
                Math.Max(1, Height) / (world.TileHeight * (float)MaximumVisibleTiles)));
        }

        private void FrameEstate()
        {
            if (world == null) return;
            if (world.MapTileColumns > 24) {
                if (world.Logistics.Depots.Count > 0) FocusOn(world.Logistics.Depots[0].Position, 16);
                return;
            }
            world.GetWorldBounds(out var min, out var max);
            min.Z = Math.Min(min.Z, Terrain.PlinthBase);
            max.Z += 6; // Include the canopy and the soil section in the first view.
            FocusBounds(min, max, .86f * Width, .78f * Height);
        }

        private void FocusBounds(Vector3 min, Vector3 max, float width, float height, float limit = float.MaxValue)
        {
            new IsometricView(rotx, roty).ProjectBounds(min, max, out var low, out var high);
            float fit = Math.Min(width / Math.Max(1, high.X - low.X), height / Math.Max(1, high.Y - low.Y));
            FocusOn((min + max) * .5f, Math.Min(fit, limit));
        }

        private void SelectTool(TerrainEditTool tool)
        {
            if (tool != TerrainEditTool.Compartment && (interaction.ActiveTool != tool || tool == TerrainEditTool.Inspect)) {
                management.Selection.EndBoundary();
                management.Selection.ClearPreview();
            }
            followCar = null;
            focusedActor = null;
            accessSite = -1;
            interaction.PreviewAccess = null;
            accessOffer = null;
            accessMessage = null;
            pinnedTile = stationChoice = -1;
            interaction.SelectTool(tool);
            world.Graphics.InspectGrid = tool == TerrainEditTool.Inspect;
            world.Graphics.WorkGrid = world.Tuning[Tune.ForestWorkReach] > 0 && !world.Graphics.InspectGrid;
            world.Graphics.BuildingPreview = tool;
            world.Graphics.BuildingFront = interaction.Front;
            world.Graphics.PlantSide = interaction.Industry.PlotSide();
            world.Graphics.GameFixture = interaction.GameFixture;
            world.Graphics.SidingPreview = tool == TerrainEditTool.PlaceStack && interaction.LandingSiding;
        }

        private void ResetCamera()
        {
            focusedActor = null;
            camera.Reset();
            FrameEstate();
        }

        // Keep the displayed frame's camera, even if input moves the next frame's camera.
        private void CapturePickMatrices()
        {
            static Matrix4d DoublePrecision(Matrix4 m) => new(m.Row0, m.Row1, m.Row2, m.Row3);
            pickViewProjection = DoublePrecision(modelView) * DoublePrecision(projection);
            pickWidth = FramebufferWidth;
            pickHeight = FramebufferHeight;
            pickMatricesReady = pickWidth > 0 && pickHeight > 0;
        }

        internal static bool TryPickRay(int px, int py, int width, int height, in Matrix4d viewProjection,
            out Vector3 near, out Vector3 far)
        {
            near = far = Vector3.Zero;
            if (width <= 0 || height <= 0 || Math.Abs(viewProjection.Determinant) < 1e-12) return false;
            var inverse = Matrix4d.Invert(viewProjection);
            double x = (float)px / width * 2.0 - 1.0, y = (float)py / height * 2.0 - 1.0;
            var a = Vector4d.TransformRow(new Vector4d(x, y, -1, 1), inverse);
            var b = Vector4d.TransformRow(new Vector4d(x, y, 1, 1), inverse);
            if (a.W == 0 || b.W == 0) return false;
            near = (Vector3)(a.Xyz / a.W);
            far = (Vector3)(b.Xyz / b.W);
            return true;
        }

        private void UpdateHover(int x, int y)
        {
            if (interaction?.ActiveTool == TerrainEditTool.TimberHaul) UpdateHaulLabelHover(x,y);
            int screenPxY = Height - y;
            mouseX = screenX + x         / zoom;
            mouseY = screenY + screenPxY / zoom;

            if (!pickMatricesReady)
            {
                nodeHovered = false;
                world.ClearHover();
                return;
            }

            float scale = DpiScale;
            int px = Math.Clamp((int)Math.Round(x * scale), 0, pickWidth - 1);
            int fy = pickHeight - 1 - Math.Clamp((int)Math.Round(y * scale), 0, pickHeight - 1);
            if (!TryPickRay(px, fy, pickWidth, pickHeight, pickViewProjection, out var near, out var far)
                || !world.PickDisplayedTerrain(near, far, out worldPos))
                world.ClearTileHover();

            nodeHovered = world.Map.SearchScreenPoint(px, fy, 14.0 * scale, pickViewProjection, pickWidth, pickHeight);
        }

        private void RegenerateTerrain(int? tileCount = null, ForestPattern? forestPattern = null)
        {
            if (!isLoaded) return;
            // A GL-kontextus a render alatt aktuális, így a buffer-csere itt biztonságos.
            int seed = new Random().Next();
            if (tileCount.HasValue) currentMapTiles = tileCount.Value;
            interaction.CancelGesture();
            // A published world-editor map is the new world; an explicit size or pattern request still generates freely.
            if (world.RuleProjectDocument.World is WorldScenario scenario && tileCount == null && forestPattern == null) world.RequestScenario(scenario);
            else world.RequestRegenerate(TerrainSettings.Default.WithNodeSize(currentMapTiles + 1, seed).WithForestPattern(forestPattern ?? world.InitialForestPattern));
        }

        private System.Threading.Tasks.Task quickSaveWrite;
        private bool quickSaveQueued;

        private void QuickSave() => Save(SaveKind.Quick);

        /// <summary>False when nothing was started: another save is still being written.</summary>
        private bool Save(SaveKind kind, string name = null)
        {
            if (quickSaveQueued || quickSaveWrite != null) {
                if (kind != SaveKind.Auto) ShowToast("Egy mentés még folyamatban van; próbáld újra.", HudTheme.Info);
                return false;
            }
            if (seasonJump.Active) seasonJump.Stop(world);   // the jump is not saved: loaded, its speed would never end
            saving = (kind, name);
            quickSaveQueued = true;
            world.AtTickBoundary(QuickSaveAtBoundary);
            return true;
        }

        private void QuickSaveAtBoundary()
        {
            quickSaveQueued = false;
            try
            {
                string path = SaveSlots.File(SaveDirectory, saving.Kind);
                var snapshot = world.CaptureSaveData(1.0 / simulationClock.StepSeconds);
                var calendar = new ForesTycoon.Ecology.ForestWorkCalendar(ForestYears);
                var written = session = session with { Name = saving.Name ?? session.Name, Year = calendar.YearNumber, Month = calendar.Month,
                    Balance = world.Balance, SavedUtc = DateTime.UtcNow };
                quickSaveWrite = System.Threading.Tasks.Task.Run(() => {
                    SaveGameFile.Write(path, stream => WorldSaveSerializer.Write(stream, snapshot));
                    written.Write(path);
                });
                savingTick = world.SimulationTick;
                if (saving.Kind != SaveKind.Auto) ShowToast("Mentés folyamatban…", HudTheme.Info);
            }
            catch (Exception ex)
            {
                afterSave = null;
                ShowToast("Mentési hiba: " + ex.Message, HudTheme.Bad);
            }
        }

        private void CompleteQuickSave(bool wait = false)
        {
            if (quickSaveWrite == null || !wait && !quickSaveWrite.IsCompleted) return;
            var write = quickSaveWrite; quickSaveWrite = null;
            try {
                write.GetAwaiter().GetResult();
            } catch (Exception error) {
                // Nothing counts as saved: the unsaved-progress question stays, and what waited for the save does not happen.
                afterSave = null;
                ShowToast("Mentési hiba: " + error.Message, HudTheme.Bad);
                if (wait) Console.Error.WriteLine(error.Message);
                return;
            }
            savedTick = savingTick; savedByPlayer |= saving.Kind != SaveKind.Auto;
            ShowToast(saving.Kind == SaveKind.Quick ? $"Mentve: {SaveGamePath.Default}" : SaveSlots.Title(saving.Kind) + " kész.", HudTheme.Good);
            var next = afterSave; afterSave = null;
            next?.Invoke();
        }

        /// <summary>The window's own close button asks like the menu's Exit does; the menu's answer then closes for good.</summary>
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (plainLaunch && !menuSmoke && !smokeTestFrameLimit.HasValue && isLoaded && menuPage != MenuPage.Unsaved && AsksBeforeLeaving) {
                e.Cancel = true;
                OpenMenu();
                Guarded(Close);
                return;
            }
            base.OnClosing(e);
        }

        private readonly WorldLoadSession worldLoad = new();

        private void QuickLoad(string file = null)
        {
            CompleteQuickSave();
            if (quickSaveQueued || quickSaveWrite != null) {
                ShowToast("Betöltés a folyamatban lévő mentés után lehetséges.", HudTheme.Info);
                return;
            }
            try
            {
                loadingFile = file ?? SaveGamePath.Default;
                if (worldLoad.Start(world, loadingFile))
                    sceneInput.Reset(interaction);
            }
            catch (Exception ex)
            {
                ShowToast("Betöltési hiba: " + ex.Message, HudTheme.Bad);
            }
        }

        protected override void RenderScene(FrameEventArgs e)
        {
            frameProfile?.EnterCallback();
            CompleteQuickSave(); ReadAudioLevels(); AutosaveIfDue();
            // Loading ends when the loading frame finishes its own preparation pass and sets isLoaded. The renderer may already
            // report its geometry prepared (a generated world arrives prepared); skipping the loading frame then left the game
            // on the loading screen for good whenever that last pass needed more than one 4 ms slice.
            if (world == null || !isLoaded || !world.MapGeometryPrepared)
            {
                presenter.Audio.Update(null, e.Time, false);
                RenderLoadingFrame();
                return;
            }
            bool presented = world.WithSpecies(() =>
            {
                frameProfile?.BeginProjectPoll();
                if (!worldLoad.Pending) ruleProjectLink.Poll(world, e.Time, allowAutomaticWorldExport: simulationClock.IsPaused);
                frameProfile?.EndProjectPoll();
                return RunFrame(e.Time);
            });
            if (!presented) return;
            frameProfile?.Record(frameIndex, world, performance.SimulationTicks, screenX, screenY, rotx, roty, zoom,
                audioFrameMs, simulationClock.IsPaused ? 0 : GameSpeed,
                presenter.Audio.ActiveVoices, profileHaulPan || profileNetwork);
            if (smokeTestFrameLimit.HasValue)
            {
                RenderDevice.CheckErrors($"Game smoke test at frame {frameIndex}");
                CheckSavedWorldSmoke();
                if (frameIndex >= smokeTestFrameLimit.Value && !worldLoad.Pending)
                {
                    // The package trial reads this: a development machine's own sound library would hide a package without one.
                    if (menuSmoke) {
                        Console.WriteLine($"Menu smoke: pages drawn={System.Numerics.BitOperations.PopCount((uint)menuPagesDrawn & 0b11111110)} of 7, frames={menuSmokeFrames}");
                        if ((menuPagesDrawn & 0b11111110) != 0b11111110 || menuSmokeFrames < 56) Environment.ExitCode = 1;   // seven pages, four review cards, three states of the first-steps card
                    }
                    Console.WriteLine("Game smoke: sound library=" + (System.Linq.Enumerable.FirstOrDefault(System.Linq.Enumerable.Cast<System.Diagnostics.ProcessModule>(System.Diagnostics.Process.GetCurrentProcess().Modules),
                        module => module.ModuleName.StartsWith("openal32", StringComparison.OrdinalIgnoreCase))?.FileName ?? "none"));
                    Console.WriteLine($"Game smoke: smoothed full frame={performance.FrameMilliseconds:F2}ms, render={performance.RenderMilliseconds:F2}ms, simulation={performance.SimulationMilliseconds:F2}ms");
                    Close();
                }
            }
        }

        protected override void UnloadScene()
        {
            DisposeGlResources();
        }

        private void DisposeGlResources()
        {
            if (glResourcesDisposed) return;
            CompleteQuickSave(wait: true);
            presenter.Dispose();
            startup?.Dispose(); startup = null;
            frameProfile?.Dispose(); frameProfile = null;
            forestFrameTiming?.Dispose(); forestFrameTiming = null;
            roadSurveys.Dispose(); orderPreviews.Dispose(); haulPreviews.Dispose(); imgui?.Dispose(); postProcess?.Dispose(); world?.Dispose();
            imgui = null; postProcess = null; world = null; isLoaded = false; glResourcesDisposed = true;
        }

        protected override void ResizeScene(ResizeEventArgs e)
        {
            if (!isLoaded) return;
            SetupViewport();
        }

        private bool SceneInputEnabled => isLoaded && !worldLoad.Pending && menuPage == MenuPage.Closed;
        private bool UiCapturesPointer => imgui?.WantCaptureMouse == true;

        protected override void MouseMoveScene(MouseMoveEventArgs e)
        {
            if (!SceneInputEnabled) return;
            sceneInput.Move(interaction, (int)Math.Round(e.X), (int)Math.Round(e.Y), Height, UiCapturesPointer);
        }

        protected override void MouseDownScene(MouseButtonEventArgs e)
        {
            if (!SceneInputEnabled) return;
            if (e.Button == MouseButton.Left && !UiCapturesPointer &&
                TryEditTerrainStem(new(MousePosition.X, MousePosition.Y), (e.Modifiers & KeyModifiers.Shift) != 0)) {
                stemPointerDown = true; return;
            }
            if (!UiCapturesPointer) followCar = null;
            if (e.Button == MouseButton.Left) inspectDown = MousePosition;
            sceneInput.Down(interaction, e.Button, (int)Math.Round(MousePosition.X), (int)Math.Round(MousePosition.Y), Height, UiCapturesPointer);
        }

        // Where an Observe click started: a click without dragging picks the tile for the open map-table panel.
        private OpenTK.Mathematics.Vector2 inspectDown;
        private int pinnedTile = -1;

        protected override void MouseUpScene(MouseButtonEventArgs e)
        {
            if (e.Button == MouseButton.Left && stemPointerDown) { stemPointerDown = false; return; }
            if (!SceneInputEnabled) return;
            bool terrainClick = e.Button == MouseButton.Left && sceneInput.Button == e.Button &&
                !sceneInput.Captured && !UiCapturesPointer;
            if (terrainClick && world.HoveredTileId >= 0 && interaction.ActiveTool is TerrainEditTool.PlaceSawmill or TerrainEditTool.PlaceDepot or TerrainEditTool.PlaceParking
                or TerrainEditTool.PlaceForestryOffice or TerrainEditTool.PlaceStack or TerrainEditTool.PlaceGameFixture) placed = (world.HoveredTileId, PlacedCount());
            if (terrainClick && world.HoveredTileId >= 0 && interaction.IsRoadDragging && interaction.ActiveTool == TerrainEditTool.SkidTrail)
                trailAsked = (world.HoveredTileId, world.SkidTrailCount);
            if (terrainClick && interaction.ActiveTool == TerrainEditTool.Inspect && (MousePosition - inspectDown).LengthSquared < 16) {
                focusedActor = null; rivalPick = null;
                float best = 18 * 18;
                foreach (var actor in presenter.Frame.Emitters) {
                    if (!WorldToScreen(actor.Position, out var screen)) continue;
                    float distance = (screen - new System.Numerics.Vector2(MousePosition.X, MousePosition.Y)).LengthSquared();
                    if (distance >= best) continue;
                    if (world.Logistics.Trucks.Find(t => t.Vehicle != null && ActorPresentationEvents.TruckId(t.Vehicle) == actor.Id) is {} truck)
                        { focusedActor = truck.Estate == 0 ? (truck.Id, true) : null; rivalPick = truck.Estate == 0 ? null : actor.Id; }
                    else if (world.Logistics.Machines.Find(m => m.Id == actor.Id) is { } machine)
                        { focusedActor = machine.Estate == 0 ? ((int)actor.Id, false) : null; rivalPick = machine.Estate == 0 ? null : actor.Id; }
                    else continue;
                    best = distance;
                }
            }
            sceneInput.Up(interaction, e.Button, (int)Math.Round(MousePosition.X), (int)Math.Round(MousePosition.Y), nodeHovered, UiCapturesPointer);
            if (terrainClick && interaction.ActiveTool == TerrainEditTool.Inspect && (MousePosition - inspectDown).LengthSquared < 16) {
                if (showLand && world.HoveredTileId >= 0) landPick = world.Logistics.Land.ParcelOf(world.HoveredTileId);
                if (showInfo) pinnedTile = world.HoveredTileId;
                if (showManagement && world.HoveredTileId >= 0) management.SelectTile(world.HoveredTileId);
            }
            if (terrainClick && WorldInteractionController.IsForestryTool(interaction.ActiveTool) && interaction.Pending == null)
                forestryReleaseTile = world.HoveredTileId;
        }

        protected override void MouseWheelScene(MouseWheelEventArgs e)
        {
            if (!SceneInputEnabled) return;
            if (!UiCapturesPointer) sceneInput.Wheel(e.OffsetY);
        }

        protected override void KeyDownScene(KeyboardKeyEventArgs e)
        {
            if (e.Key == Keys.Escape && worldLoad.Pending) { worldLoad.Cancel(); return; }
            if (e.Key == Keys.Escape && popupOpen) { closePopup = true; return; }
            if (menuPage != MenuPage.Closed) {
                if (e.Key == Keys.Escape && !e.IsRepeat && !ImGui.GetIO().WantTextInput) MenuBack();
                return;
            }
            if (!SceneInputEnabled || imgui != null && ImGui.GetIO().WantTextInput) return;
            if (e.Key == Keys.Escape && !e.IsRepeat && (showDevelopment || showVehicles || showLand || showRanking)) { if (showDevelopment) showDevelopment = false; else if (showVehicles) showVehicles = false; else if (showRanking) showRanking = false; else showLand = false; return; }
            if (e.Key == Keys.Escape && followCar != null) { followCar = null; return; }
            if (interaction.Pending != null && !management.Selection.Drawing && !management.Selection.EditingStems &&
                e.Key is Keys.Enter or Keys.KeyPadEnter or Keys.Escape) {
                if (!e.IsRepeat) {
                    if (e.Key == Keys.Escape) interaction.CancelGesture();
                    else ConfirmFieldWork();
                }
                return;
            }
            if (e.Key == Keys.Tab && interaction.RotateBuilding()) {
                world.Graphics.BuildingFront = interaction.Front;
                return;
            }
            // An open road or rail stroke takes Tab (turn the corner) and Esc (end the chain) before the tool shortcuts.
            if (e.Key == Keys.Tab && interaction.FlipBend() || e.Key == Keys.Escape && interaction.EndChain()) {
                return;
            }
            if (e.Key == Keys.Escape && focusedActor != null && interaction.ActiveTool == TerrainEditTool.Inspect) {
                focusedActor = null;
                return;
            }
            if (pinnedTile >= 0 && e.Key == Keys.Escape) {
                pinnedTile = -1;
                return;
            }
            bool undoBoundary = e.Key == Keys.Backspace || e.Key == Keys.Z && (e.Modifiers & KeyModifiers.Control) != 0;
            if (management.Selection.Drawing && (e.Key is Keys.Enter or Keys.KeyPadEnter or Keys.Escape || undoBoundary)) {
                if (!e.IsRepeat) {
                    if (undoBoundary) management.Selection.UndoStroke(world);
                    else if (e.Key == Keys.Escape) management.Selection.EndBoundary();
                    else CompartmentPanel.ConfirmBoundary(world, management.Selection, management.SelectTile);
                }
                return;
            }
            // Esc with nothing left to cancel opens the pause menu (a switch-started game keeps Esc as the inspect key).
            if (plainLaunch && e.Key == Keys.Escape && !e.IsRepeat && interaction.ActiveTool == TerrainEditTool.Inspect && verb == Verb.None) {
                OpenMenu();
                return;
            }
            if (!HandleShortcut(GameShortcuts.Resolve(e.Key, e.Modifiers))) sceneInput.CameraKey(e.Key);
        }
    }
}
