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
        private const double Z_NEAR = -1000.0;
        private const double Z_FAR  = +1000.0;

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
        private double[] projMatrix  = new double[16];
        private double[] modelMatrix = new double[16];
        private readonly double[] pickProjMatrix = new double[16];
        private readonly double[] pickModelMatrix = new double[16];
        private readonly int[] pickViewMatrix = new int[4];
        private Matrix4 projection = Matrix4.Identity;
        private Matrix4 modelView = Matrix4.Identity;
        private bool pickMatricesReady;
        private int[]    viewMatrix  = new int[4];
        private Vector3  worldPos    = new Vector3();

        // ── Játékállapot ─────────────────────────────────────────────────────
        private bool         nodeHovered  = false;
        private GameWorld    world        = null;
        private readonly RuleProjectLink ruleProjectLink;
        private readonly string resumeWorld, runtimeAcknowledgement, handoffProjectPath;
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
            string resumeWorld = null, string runtimeAcknowledgement = null, string sceneProject = null, string handoffProjectPath = null,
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
            this.resumeWorld = resumeWorld; this.runtimeAcknowledgement = runtimeAcknowledgement;
            this.handoffProjectPath = handoffProjectPath;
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
            // No automatic whole-code graph bootstrap: the built code runs unless a project carries an edited algorithm bundle.
            // A fresh start runs the opening scene, which the editor's Apply also saves: the published copy is adopted, not
            // re-applied. A resumed save applies the frozen handoff project before its first poll.
            ruleProjectLink = new(path: sceneProject, closeOldRuntime: Close, bootstrapAlgorithms: false, backgroundFileReads: true,
                adoptRunning: sceneProject == null && handoffProjectPath == null && (resumeWorld != null || WorldLoader.OpeningScenePath() != null));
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
                imgui = new ImGuiController(ImGuiController.Hud, rasterScale: DpiScale);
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
            float wc = (Width  - 1.0f) / zoom;
            float hc = (Height - 1.0f) / zoom;
            float pc = 0.5f / zoom;

            RenderDevice.SetViewport(fbWidth, fbHeight);
            projection = Matrix4.CreateOrthographicOffCenter(
                (float)(screenX - pc), (float)(screenX + wc + pc),
                (float)(screenY - pc), (float)(screenY + hc + pc),
                (float)Z_NEAR, (float)Z_FAR);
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
            return new RenderContext(
                frameClock.TotalTimeSeconds,
                frameClock.DeltaTimeSeconds,
                frameIndex,
                simulationClock.PresentationTimeSeconds,
                simulationClock.Tick,
                simulationClock.InterpolationAlpha,
                isTerrainEditTool,
                showTileHighlight,
                nodeMarkerRadius,
                rotx,
                roty,
                screenX,
                screenY,
                screenX + Width / zoom,
                screenY + Height / zoom,
                zoom * FramebufferWidth / Math.Max(1, Width), simulationClock.MotionInterpolationAlpha) { AnimationSeconds = animationSeconds };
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

        private void RequestFrame()
        {
            // GameWindow renders continuously. Kept as an intent marker for event handlers.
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
                bool foreground = world.ForegroundPending || world.CommandPending || ruleProjectLink.HandoffPending;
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
            if (!worldLoad.AdvancePreparation() && !ruleProjectLink.HandoffPending &&
                !management.Selection.Advance(world, management.SelectedTile)) {
                world.ForestStreamCapped = true;   // the game window is the one host that must never wait for the forest
                result = simulation.AdvanceWork(frameClock.SimulationDeltaSeconds, world);
            }
            if (worldLoad.TryFinish(world, out var load)) {
                bool loaded = load.Applied;
                if (loaded) ruleProjectLink.ResumeCheckpoint(world);
                ShowToast(loaded ? "Birtok betöltve." : load.Error ?? "Betöltés megszakítva.",
                    loaded ? HudTheme.Good : HudTheme.Info);
                frameClock.Reset();
            }
            if (worldLoad.MapChanged(world)) {
                sceneInput.Reset(interaction);
                pinnedTile = -1;
                nodeHovered = false;
                currentMapTiles = world.MapTileColumns;
                focusedActor = null;
                FrameCompactEstate();
                simulationClock.Reset(world.SimulationTick); frameClock.Reset();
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
        }

        private void ClampZoomToTerrainWindow()
        {
            if (world == null) return;

            float minimumZoom = MapViewConstraints.MinimumZoomForTileWindow(
                Math.Max(1, Width), Math.Max(1, Height),
                world.TileWidth, world.TileHeight, MaximumVisibleTiles);
            camera.ClampMinimumZoom(minimumZoom);
        }

        private void FrameCompactEstate()
        {
            if (world == null || world.MapTileColumns > 24) return;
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
            accessSite = -1;
            interaction.PreviewAccess = null;
            accessOffer = null;
            accessMessage = null;
            pinnedTile = stationChoice = -1;
            interaction.SelectTool(tool);
            world.Graphics.InspectGrid = tool == TerrainEditTool.Inspect;
            world.Graphics.WorkGrid = world.Tuning[Tune.ForestWorkReach] > 0 && !world.Graphics.InspectGrid;
            world.Graphics.SawmillPreview = tool is TerrainEditTool.PlaceSawmill or TerrainEditTool.PlaceDepot or TerrainEditTool.PlaceForestryOffice;
            RequestFrame();
        }

        private void ResetCamera()
        {
            focusedActor = null;
            camera.Reset();
            FrameCompactEstate();
            RequestFrame();
        }

        // ── OpenGL mátrixok kiolvasása (egér → világ koordináta) ────────────
        private void CapturePickMatrices()
        {
            CopyMatrix(projection, projMatrix);
            CopyMatrix(modelView, modelMatrix);
            viewMatrix[0] = 0;
            viewMatrix[1] = 0;
            viewMatrix[2] = FramebufferWidth;
            viewMatrix[3] = FramebufferHeight;
            Array.Copy(projMatrix, pickProjMatrix, projMatrix.Length);
            Array.Copy(modelMatrix, pickModelMatrix, modelMatrix.Length);
            Array.Copy(viewMatrix, pickViewMatrix, viewMatrix.Length);
            pickMatricesReady = pickViewMatrix[2] > 0 && pickViewMatrix[3] > 0;
        }

        private static void CopyMatrix(Matrix4 matrix, double[] destination)
        {
            destination[0] = matrix.M11; destination[1] = matrix.M12;
            destination[2] = matrix.M13; destination[3] = matrix.M14;
            destination[4] = matrix.M21; destination[5] = matrix.M22;
            destination[6] = matrix.M23; destination[7] = matrix.M24;
            destination[8] = matrix.M31; destination[9] = matrix.M32;
            destination[10] = matrix.M33; destination[11] = matrix.M34;
            destination[12] = matrix.M41; destination[13] = matrix.M42;
            destination[14] = matrix.M43; destination[15] = matrix.M44;
        }

        private bool UpdateWorldPosition(int x, int y)
        {
            if (!pickMatricesReady) return false;

            float scale = DpiScale;
            int px = Math.Max(0, Math.Min(pickViewMatrix[2] - 1, (int)Math.Round(x * scale)));
            int py = Math.Max(0, Math.Min(pickViewMatrix[3] - 1, (int)Math.Round(y * scale)));
            int fy = pickViewMatrix[3] - 1 - py;

            if (!CustomUnProject(new Vector3(px, fy, 0.0f), pickModelMatrix, pickProjMatrix, pickViewMatrix, out Vector3 rayNear)) return false;
            if (!CustomUnProject(new Vector3(px, fy, 1.0f), pickModelMatrix, pickProjMatrix, pickViewMatrix, out Vector3 rayFar)) return false;

            return world != null && world.PickDisplayedTerrain(rayNear, rayFar, out worldPos);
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
            int px = Math.Max(0, Math.Min(pickViewMatrix[2] - 1, (int)Math.Round(x * scale)));
            int py = Math.Max(0, Math.Min(pickViewMatrix[3] - 1, (int)Math.Round(y * scale)));
            int fy = pickViewMatrix[3] - 1 - py;
            if (!UpdateWorldPosition(x, y))
                world.ClearTileHover();

            nodeHovered = world.SearchScreenPoint(px, fy, 14.0 * scale, pickModelMatrix, pickProjMatrix, pickViewMatrix);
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
            RequestFrame();
        }

        private System.Threading.Tasks.Task quickSaveWrite;
        private bool quickSaveQueued;

        private void QuickSave()
        {
            if (quickSaveQueued || quickSaveWrite != null) return;
            quickSaveQueued = true;
            world.AtTickBoundary(QuickSaveAtBoundary);
        }

        private void QuickSaveAtBoundary()
        {
            quickSaveQueued = false;
            try
            {
                string path = SaveGamePath.Default;
                var snapshot = world.CaptureSaveData(1.0 / simulationClock.StepSeconds);
                quickSaveWrite = System.Threading.Tasks.Task.Run(() =>
                    SaveGameFile.Write(path, stream => WorldSaveSerializer.Write(stream, snapshot)));
                ShowToast("Mentés folyamatban…", HudTheme.Info);
            }
            catch (Exception ex)
            {
                ShowToast("Mentési hiba: " + ex.Message, HudTheme.Bad);
            }
        }

        private void CompleteQuickSave(bool wait = false)
        {
            if (quickSaveWrite == null || !wait && !quickSaveWrite.IsCompleted) return;
            try {
                quickSaveWrite.GetAwaiter().GetResult();
                ShowToast($"Mentve: {SaveGamePath.Default}", HudTheme.Good);
            } catch (Exception error) {
                ShowToast("Mentési hiba: " + error.Message, HudTheme.Bad);
                if (wait) Console.Error.WriteLine(error.Message);
            } finally { quickSaveWrite = null; }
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
                if (worldLoad.Start(world, file ?? SaveGamePath.Default, SaveRuntimePolicy.RequireCurrent))
                    sceneInput.Reset(interaction);
            }
            catch (Exception ex)
            {
                ShowToast("Betöltési hiba: " + ex.Message, HudTheme.Bad);
            }
        }

        private bool CustomUnProject(Vector3 win, double[] model, double[] proj, int[] view, out Vector3 obj)
        {
            Matrix4d modelM = new Matrix4d(
                model[0], model[1], model[2], model[3],
                model[4], model[5], model[6], model[7],
                model[8], model[9], model[10], model[11],
                model[12], model[13], model[14], model[15]);

            Matrix4d projM = new Matrix4d(
                proj[0], proj[1], proj[2], proj[3],
                proj[4], proj[5], proj[6], proj[7],
                proj[8], proj[9], proj[10], proj[11],
                proj[12], proj[13], proj[14], proj[15]);

            Matrix4d viewProj = modelM * projM;
            if (Math.Abs(viewProj.Determinant) < 1e-12)
            {
                obj = Vector3.Zero;
                return false;
            }

            Matrix4d viewProjInv = Matrix4d.Invert(viewProj);

            Vector4d pos = new Vector4d(
                (win.X - view[0]) / view[2] * 2.0 - 1.0,
                (win.Y - view[1]) / view[3] * 2.0 - 1.0,
                win.Z * 2.0 - 1.0,
                1.0);

            double x = pos.X * viewProjInv.Row0.X + pos.Y * viewProjInv.Row1.X + pos.Z * viewProjInv.Row2.X + pos.W * viewProjInv.Row3.X;
            double y = pos.X * viewProjInv.Row0.Y + pos.Y * viewProjInv.Row1.Y + pos.Z * viewProjInv.Row2.Y + pos.W * viewProjInv.Row3.Y;
            double z = pos.X * viewProjInv.Row0.Z + pos.Y * viewProjInv.Row1.Z + pos.Z * viewProjInv.Row2.Z + pos.W * viewProjInv.Row3.Z;
            double w = pos.X * viewProjInv.Row0.W + pos.Y * viewProjInv.Row1.W + pos.Z * viewProjInv.Row2.W + pos.W * viewProjInv.Row3.W;

            if (w == 0.0)
            {
                obj = Vector3.Zero;
                return false;
            }

            obj = new Vector3((float)(x / w), (float)(y / w), (float)(z / w));
            return true;
        }

        protected override void RenderScene(FrameEventArgs e)
        {
            frameProfile?.EnterCallback();
            CompleteQuickSave();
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
            RequestFrame();
        }

        private bool SceneInputEnabled => isLoaded && !ruleProjectLink.HandoffPending && !worldLoad.Pending;
        private bool UiCapturesPointer => imgui?.WantCaptureMouse == true;

        protected override void MouseMoveScene(MouseMoveEventArgs e)
        {
            if (!SceneInputEnabled) return;
            sceneInput.Move(interaction, (int)Math.Round(e.X), (int)Math.Round(e.Y), Height, UiCapturesPointer);
            RequestFrame();
        }

        protected override void MouseDownScene(MouseButtonEventArgs e)
        {
            if (!SceneInputEnabled) return;
            if (e.Button == MouseButton.Left && !UiCapturesPointer &&
                TryEditTerrainStem(new(MousePosition.X, MousePosition.Y), (e.Modifiers & KeyModifiers.Shift) != 0)) {
                stemPointerDown = true; RequestFrame(); return;
            }
            if (e.Button == MouseButton.Left) inspectDown = MousePosition;
            sceneInput.Down(interaction, e.Button, (int)Math.Round(MousePosition.X), (int)Math.Round(MousePosition.Y), Height, UiCapturesPointer);
            RequestFrame();
        }

        // Where an Observe click started: a click without dragging picks the tile for the open map-table panel.
        private OpenTK.Mathematics.Vector2 inspectDown;
        private int pinnedTile = -1;

        protected override void MouseUpScene(MouseButtonEventArgs e)
        {
            if (e.Button == MouseButton.Left && stemPointerDown) { stemPointerDown = false; RequestFrame(); return; }
            if (!SceneInputEnabled) return;
            bool terrainClick = e.Button == MouseButton.Left && sceneInput.Button == e.Button &&
                !sceneInput.Captured && !UiCapturesPointer;
            sceneInput.Up(interaction, e.Button, (int)Math.Round(MousePosition.X), (int)Math.Round(MousePosition.Y), nodeHovered, UiCapturesPointer);
            if (terrainClick && interaction.ActiveTool == TerrainEditTool.Inspect && (MousePosition - inspectDown).LengthSquared < 16) {
                if (showInfo) pinnedTile = world.HoveredTileId;
                if (showManagement && world.HoveredTileId >= 0) management.SelectTile(world.HoveredTileId);
            }
            if (terrainClick && WorldInteractionController.IsForestryTool(interaction.ActiveTool) && interaction.Pending == null)
                forestryReleaseTile = world.HoveredTileId;
            RequestFrame();
        }

        protected override void MouseWheelScene(MouseWheelEventArgs e)
        {
            if (!SceneInputEnabled) return;
            if (!UiCapturesPointer) sceneInput.Wheel(e.OffsetY);
            RequestFrame();
        }

        protected override void KeyDownScene(KeyboardKeyEventArgs e)
        {
            if (e.Key == Keys.Escape && worldLoad.Pending) { worldLoad.Cancel(); return; }
            if (!SceneInputEnabled || imgui != null && ImGui.GetIO().WantTextInput) return;
            if (interaction.Pending != null && !management.Selection.Drawing && !management.Selection.EditingStems &&
                e.Key is Keys.Enter or Keys.KeyPadEnter or Keys.Escape) {
                if (!e.IsRepeat) {
                    if (e.Key == Keys.Escape) interaction.CancelGesture();
                    else ConfirmFieldWork();
                }
                RequestFrame(); return;
            }
            // An open road or rail stroke takes Tab (turn the corner) and Esc (end the chain) before the tool shortcuts.
            if (e.Key == Keys.Tab && interaction.FlipBend() || e.Key == Keys.Escape && interaction.EndChain()) {
                RequestFrame(); return;
            }
            if (pinnedTile >= 0 && e.Key == Keys.Escape) {
                pinnedTile = -1;
                RequestFrame(); return;
            }
            bool undoBoundary = e.Key == Keys.Backspace || e.Key == Keys.Z && (e.Modifiers & KeyModifiers.Control) != 0;
            if (management.Selection.Drawing && (e.Key is Keys.Enter or Keys.KeyPadEnter || undoBoundary)) {
                if (!e.IsRepeat) {
                    if (undoBoundary) management.Selection.UndoPoint(world);
                    else CompartmentPanel.ConfirmBoundary(world, management.Selection, management.SelectTile);
                }
                RequestFrame(); return;
            }
            if (HandleShortcut(GameShortcuts.Resolve(e.Key, e.Modifiers)) || sceneInput.CameraKey(e.Key)) RequestFrame();
        }
    }
}
