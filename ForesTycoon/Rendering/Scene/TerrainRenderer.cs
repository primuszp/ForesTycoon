using System;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    /// <summary>
    /// Owns terrain-specific GPU draw ordering and transient render state.
    /// Terrain presents the independently owned TerrainMap; this class orders its rendering.
    /// </summary>
    sealed class TerrainRenderer : IDisposable
    {
        private readonly RenderEnvironment owner = RenderDevice.Environment;
        private bool disposed;
        internal void VerifyAccess() { ObjectDisposedException.ThrowIf(disposed, this); owner.VerifyAccess(); }
        private readonly Terrain terrain;
        internal bool MapGeometryPrepared { get; private set; }
        internal System.Collections.Generic.IEnumerable<float> PrepareMapGeometry(RenderContext? initialView = null, bool completeForestCache = false)
        {
            VerifyAccess();
            foreach (int unit in terrain.SetCurvedEstateWork(graphics.CurvedEstate && graphics.TerrainReliefView == 0)) yield return 0;
            if (!MapGeometryPrepared || completeForestCache) {
                terrain.SkidTrailTrackWidthWorld = machines.ForwarderTrackWidthWorld(logistics);
                foreach (int unit in surfaces.PrepareWork()) yield return 0;
                foreach (float progress in terrain.PrepareMapGeometry(forest, graphics, completeForestCache)) yield return progress;
            }
            if (initialView is RenderContext view)
                foreach (float progress in terrain.PrepareForestView(forest, graphics, view)) yield return progress;
            MapGeometryPrepared = true;
        }
        internal bool CraneOutOfReach => machines.CraneOutOfReach;
        private readonly VehicleSystem vehicles;
        private readonly WorldEffectSystem effects;
        private readonly ForestSystem forest;
        private readonly RenderPipeline pipeline = new RenderPipeline();
        private RenderStateScope decalState;
        private readonly GraphicsSettings graphics;
        private readonly WeatherVisualState weather = new WeatherVisualState();
        private readonly EnvironmentSystem environment;
        private readonly SurfaceVisualRenderer surfaces;
        private readonly ForestryLogistics logistics;
        private readonly WorldContentRenderer content = new WorldContentRenderer();
        private readonly EstateYards yards = new();
        private readonly GameFixtureRenderer gameFixtures = new();
        private readonly ForestMachineRenderer machines = new ForestMachineRenderer();
        internal int FishCount => content.FishCount;
        internal int WeatherParticleCount => precipitation.Metrics.Particles;
        internal int WeatherCloudSteps => clouds.Metrics.CloudSteps;
        internal long WeatherCpuPayloadBytes => precipitation.Metrics.CpuPayloadBytes + clouds.Metrics.CpuPayloadBytes + forestWeather.Metrics.CpuPayloadBytes;
        internal long WeatherGpuPayloadBytes => precipitation.Metrics.GpuPayloadBytes + clouds.Metrics.GpuPayloadBytes + forestWeather.Metrics.GpuPayloadBytes;
        internal double WeatherCpuMilliseconds => precipitation.Metrics.CpuMilliseconds + clouds.Metrics.CpuMilliseconds + forestWeather.Metrics.CpuMilliseconds;
        internal int FogParticleCount => forestWeather.Metrics.FogParticles;
        internal bool FogDepthFallback => forestWeather.Metrics.DepthFallback;
        internal int MarkerRenderedCount { get; private set; }
        /// <summary>Surface water depth (mm) of a tile, drawn as flood water; by default the environment's.</summary>
        internal Func<int, double> FloodDepth { get; set; }
        /// <summary>Natural disturbances to draw: scorched ground, fire, smoke, swarms and fire trucks.</summary>
        internal DisasterSystem Disasters { get; set; }
        internal Func<int> CalendarSpeed { get; set; }
        internal int FloodTilesDrawn => terrain.FloodTilesDrawn;
        internal int DisasterElementsDrawn => terrain.DisasterElementsDrawn;
        private readonly ForestWeatherRenderer forestWeather = new ForestWeatherRenderer();
        private double lastIceTime;
        private readonly IParticleBackend particles = SceneRenderBackends.Current.CreateParticles();
        private readonly System.Collections.Generic.List<ParticleSource> particleSources = new();
        internal int DisturbanceParticleCount => particles?.SubmittedParticles ?? 0;
        private readonly CloudRenderer clouds = new CloudRenderer();
        private readonly WildlifeRenderer wildlife;
        internal Func<ForesTycoon.Rules.PresentationProfile> Presentation { get; set; }
        internal int WildlifeCount => graphics.Wildlife ? wildlife.Count : 0;
        internal bool TryGetWildlifePosition(out OpenTK.Mathematics.Vector3 position) => wildlife.TryGetPosition(out position);
        private readonly WeatherRenderer precipitation = new WeatherRenderer();
        private readonly TerrainWeatherSurface weatherSurface;

        public TerrainRenderer(Terrain terrain, VehicleSystem vehicles, WorldEffectSystem effects, ForestSystem forest, GraphicsSettings graphics = null, EnvironmentSystem environment = null, WildlifeSystem wildlifeSystem = null, ForestryLogistics logistics = null)
        {
            this.environment = environment;
            if (environment != null) FloodDepth = environment.SurfaceDepth;
            this.logistics = logistics;
            wildlife = new WildlifeRenderer(wildlifeSystem ?? new WildlifeSystem()) { Bindings = () => Presentation?.Invoke() ?? ForesTycoon.Rules.PresentationProfile.Default };
            this.terrain = terrain ?? throw new ArgumentNullException(nameof(terrain));
            this.vehicles = vehicles ?? throw new ArgumentNullException(nameof(vehicles));
            this.effects = effects ?? throw new ArgumentNullException(nameof(effects));
            this.forest = forest ?? throw new ArgumentNullException(nameof(forest));
            this.graphics = graphics ?? new GraphicsSettings { Enhanced = false };
            weatherSurface = new TerrainWeatherSurface(terrain, forest);
            try
            {
                surfaces = new SurfaceVisualRenderer(this.graphics, weather, environment, terrain);
                // Geometry is requested by visible chunks at draw time; construction never warms a whole map.
                terrain.StreamGeometry = true;
                RegisterPasses();
            }
            catch { Dispose(); throw; }
        }

        private WorldPresentationFrame activeFrame;
        private double yearFraction;

        private byte[] canopyReveal;
        /// <summary>Marks the tiles of roads, tracks and working machines: trees that hide them from the camera are drawn thinned.</summary>
        private void UpdateCanopyReveal(RenderContext context)
        {
            var shader = ForestShaderFrame.Current;
            var map = terrain.Map;
            int columns = map.Settings.TileColumns, rows = map.Settings.TileRows;
            if (!graphics.CanopyReveal || logistics == null || columns < 2 || rows < 2) { shader.Reveal = null; return; }
            if (canopyReveal == null || canopyReveal.Length != columns * rows) canopyReveal = new byte[columns * rows];
            // shortcut: the whole mask is rebuilt and uploaded every frame, upgrade to dirty tracking if large maps show it in the frame time.
            Array.Clear(canopyReveal);
            void Mark(int tile) { if ((uint)tile < (uint)canopyReveal.Length) canopyReveal[tile % rows * columns + tile / rows] = 255; }
            for (int tile = 0; tile < canopyReveal.Length; tile++) if (map.IsRoadTile(tile)) Mark(tile);
            foreach (var line in logistics.AllTracks) foreach (int tile in line.Tiles) Mark(tile);
            foreach (var machine in logistics.Machines)
                if (machine.State != ForestMachineState.Parked && machine.Path is { Length: > 0 }) Mark(machine.Tile);
            static Vector2 Centre(Tile t) => new((t.W.xPos + t.S.xPos + t.E.xPos + t.N.xPos) * .25f, (t.W.yPos + t.S.yPos + t.E.yPos + t.N.yPos) * .25f);
            Vector2 origin = Centre(map.GetTile(0, 0)), du = Centre(map.GetTile(1, 0)) - origin, dv = Centre(map.GetTile(0, 1)) - origin;
            float det = du.X * dv.Y - du.Y * dv.X;
            if (MathF.Abs(det) < 1e-6f) { shader.Reveal = null; return; }
            Vector2 u = new Vector2(dv.Y, -dv.X) / det, v = new Vector2(-du.Y, du.X) / det;
            shader.RevealU = new Vector3(u.X, u.Y, .5f - Vector2.Dot(u, origin)) / columns;
            shader.RevealV = new Vector3(v.X, v.Y, .5f - Vector2.Dot(v, origin)) / rows;
            double yaw = context.CameraYaw * Math.PI / 180, tilt = context.CameraTilt * Math.PI / 180;
            shader.View = new((float)(Math.Sin(tilt) * Math.Sin(yaw)), (float)(Math.Sin(tilt) * Math.Cos(yaw)), (float)Math.Cos(tilt));
            shader.Reveal = canopyReveal; shader.RevealColumns = columns; shader.RevealRows = rows; shader.RevealRevision++;
        }

        public void Draw(RenderContext context, SceneFrameOutput output = default, WorldPresentationFrame frame = null)
        {
            VerifyAccess();
            precipitation.BeginFrame(); clouds.BeginFrame(); forestWeather.BeginFrame(graphics); MarkerRenderedCount = 0;
            RenderPipeline.PassProbe?.Invoke("frame-preparation", true);
            try
            {
                terrain.SetCurvedEstate(graphics.CurvedEstate && graphics.TerrainReliefView == 0);
                terrain.UpdateVisibleTiles(context);
                var sample = frame?.Environment ?? (environment == null ? default : EnvironmentSample.From(environment));
                yearFraction = sample.YearFraction;
                terrain.SetHerbSeason(forest.Gameplay, new ForestWorkCalendar(frame != null || environment != null ? yearFraction : forest.ForestYear).Month);
                double animation = context.AnimationSeconds;
                if (WeatherSampleOverride is { } forced) weather.Update(forced with { Time = animation }, graphics, animation);
                else if (environment != null && graphics.AutomaticWeather) weather.Update(sample, graphics, animation);
                else weather.Update(animation, graphics);
                // A restored or newly attached view samples the same canopy pose at the same game time.
                double gustPhase = animation * 1.7 % Math.Tau;
                var bend = graphics.Weather ? ForestWindBend.Lean(weather.Wind) : default;
                ForestShaderFrame.Current.Wind = new(bend.X, bend.Y, (float)gustPhase);
                terrain.TrackProcessorTrees(logistics);
                UpdateCanopyReveal(context);
                ForestShaderFrame.Current.FallYears = ForestFall.Years(CalendarSpeed?.Invoke() ?? 1, environment?.ForestYearSeconds ?? ForesTycoon.Ecology.EcologyTime.DefaultGameSecondsPerYear);
                terrain.GroundDecor = graphics.GroundDecor;
                if (environment != null) {
                    double iceStep = Math.Clamp(context.SimulationTimeSeconds - lastIceTime, 0, 1);
                    terrain.WaterIceLevel = WaterIce.Step(terrain.WaterIceLevel, environment.Temperature, iceStep);
                }
                lastIceTime = context.SimulationTimeSeconds;
                // Time of day and season: the light follows the calendar.
                if (Daylight.Override is { } fixedLight)
                {
                    Daylight.Current = fixedLight;
                    graphics.SunAzimuth = fixedLight.Azimuth; graphics.SunElevation = fixedLight.Elevation;
                }
                else if (graphics.TimeOfDay && environment != null)
                {
                    var light = SeasonLight.At(yearFraction);
                    // The shadow map follows the sun in whole-degree steps: a light that turns a little every frame makes
                    // shadow edges crawl. Colours change smoothly; only the direction is stepped.
                    light = light with { Azimuth = MathF.Round(light.Azimuth), Elevation = MathF.Round(light.Elevation) };
                    Daylight.Current = light;
                    graphics.SunAzimuth = light.Azimuth; graphics.SunElevation = light.Elevation;
                }
                else Daylight.Current = Daylight.Neutral with { Azimuth = graphics.SunAzimuth, Elevation = graphics.SunElevation };
                surfaces.BeginFrame(Terrain.WaterAnimationTime(context));
                VehicleRenderer.BeginFrame(context, graphics);
                terrain.PrepareRoadWorks(effects, context.MotionInterpolationAlpha);
            }
            finally { RenderPipeline.PassProbe?.Invoke("frame-preparation", false); }
            var previous = RenderDevice.Visuals;
            RenderDevice.Visuals = surfaces;
            try
            {
                if (graphics.TerrainReliefView != 0)
                {
                    output.Begin(graphics);
                    terrain.DrawRelief(context, graphics.TerrainReliefView == 2, graphics.ShowGrid);
                }
                else DrawEstateFrame(context, output, frame);
            }
            catch { output.Abort(); throw; }
            finally { activeFrame = null; EndDecals(); RenderDevice.Visuals = previous; ForestShaderFrame.Current.Wind = default; }

            try { output.Compose(graphics, context); }
            catch { output.Abort(); throw; }
            // Submit the complete world image before CPU-side streaming, sound, UI and simulation.
            RenderPipeline.PassProbe?.Invoke("world-submit", true);
            try { RenderDevice.Backend.SubmitPendingDraws(); }
            finally { RenderPipeline.PassProbe?.Invoke("world-submit", false); }
            RenderPipeline.PassProbe?.Invoke("forest-maintenance", true);
            try { if (graphics.TerrainReliefView == 0) terrain.FinishForestFrame(forest, graphics); }
            finally { RenderPipeline.PassProbe?.Invoke("forest-maintenance", false); }
        }

        private void DrawEstateFrame(RenderContext context, SceneFrameOutput output, WorldPresentationFrame frame)
        {
            if (!terrain.CurvedEstate && terrain.HasReliefGeometry) terrain.ReleaseRelief();
            bool shadowDrawn = false;
            RenderPipeline.PassProbe?.Invoke("shadow-map", true);
            try
            {
                surfaces.RenderShadows(terrain, texelsPerWorldUnit =>
                {
                    shadowDrawn = true;
                    // Expanded camera footprint includes nearby off-screen shadow casters.
                    var shadowContext = new RenderContext(context.TotalTimeSeconds, context.DeltaTimeSeconds,
                        context.FrameIndex, context.SimulationTimeSeconds, context.SimulationTick, context.InterpolationAlpha,
                        false, false, 1, context.CameraTilt, context.CameraYaw,
                        context.ViewMinX - 40, context.ViewMinY - 40, context.ViewMaxX + 40, context.ViewMaxY + 40,
                        texelsPerWorldUnit, context.MotionInterpolationAlpha) { AnimationSeconds = context.AnimationSeconds };
                    terrain.UpdateVisibleTiles(shadowContext);
                    if (terrain.CurvedEstate) terrain.PrepareEstateRelief(trim: true);
                    terrain.DrawTerrainBase();
                    terrain.DrawGroundDecor();
                    terrain.DrawTrees(forest, shadowContext, graphics);
                    yards.DrawProps();
                    gameFixtures.Draw(terrain, logistics);
                    content.DrawMills(terrain, logistics, graphics, context.AnimationSeconds, activeFrame?.Profile ?? Presentation?.Invoke(), alpha: context.MotionInterpolationAlpha);
                    wildlife.Draw(terrain, forest, graphics, context);
                    VehicleRenderer.Draw(vehicles, terrain, context.MotionInterpolationAlpha, Presentation?.Invoke(), frame);
                    machines.Draw(terrain, logistics, graphics, context.MotionInterpolationAlpha, activeFrame?.Profile ?? Presentation?.Invoke(), frame, effects, context.SimulationTimeSeconds);
                    Guests?.Invoke();
                });
            }
            finally { RenderPipeline.PassProbe?.Invoke("shadow-map", false); }
            if (shadowDrawn) terrain.UpdateVisibleTiles(context);
            if (terrain.CurvedEstate) terrain.PrepareEstateRelief(trim: !shadowDrawn);
            var depth = output.Begin(graphics);
            activeFrame = frame;
            pipeline.Render(context with { SceneDepth = depth });
        }

        /// <summary>Diagnostics: a fixed environmental weather sample (for example a blizzard) instead of the world's.</summary>
        internal EnvironmentSample? WeatherSampleOverride { get; set; }
        /// <summary>Diagnostics: draws models that are not in play yet among the vehicles, for the shadow map too.</summary>
        internal Action Guests { get; set; }
        /// <summary>Diagnostics: a uniform drought stress (0-1) on the ground; negative uses the environment.</summary>
        internal float DroughtOverride { get => surfaces?.DroughtOverride ?? -1; set { if (surfaces != null) surfaces.DroughtOverride = value; } }

        private bool ShowTileGrid => !graphics.Enhanced || graphics.ShowGrid || graphics.WorkGrid;

        private void RegisterPasses()
        {
            pipeline.Add(RenderLayer.TerrainBase, "terrain-base", _ => DrawSurface(SurfaceKind.Ground, terrain.DrawTerrainBase));
            pipeline.Add(RenderLayer.TerrainSkirts, "terrain-skirts", _ => DrawSurface(SurfaceKind.Skirt, terrain.DrawSkirts));
            pipeline.Add(RenderLayer.Underwater, "fish", context => content.DrawFish(terrain, graphics, context));
            pipeline.Add(RenderLayer.WaterSurface, "water-surface", context => DrawSurface(SurfaceKind.Water, () => terrain.DrawWater(context, ShowTileGrid)));
            pipeline.Add(RenderLayer.WaterWalls, "water-walls", context => DrawSurface(SurfaceKind.Water, () => terrain.DrawWaterWalls(context)));
            pipeline.Add(RenderLayer.RiverFallback, "river-fallback", context => DrawSurface(SurfaceKind.Water, () => terrain.DrawRivers(context, ShowTileGrid)));
            pipeline.Add(RenderLayer.RiverFallback, "flood-water", context => DrawSurface(SurfaceKind.Water, () => terrain.DrawFloodWater(context, FloodDepth)));
            pipeline.Add(RenderLayer.Foundations, "road-foundations", _ => DrawSurface(SurfaceKind.Road, terrain.DrawRoadFoundations));
            pipeline.Add(RenderLayer.DecalBegin, "decal-state-begin", _ => BeginDecals());
            pipeline.Add(RenderLayer.Grid, "terrain-grid", context =>
            {
                bool winter = environment != null && (int)Math.Floor(yearFraction * 4 + 1e-9) % 4 == 3;
                if (ShowTileGrid)
                    DrawSurface(SurfaceKind.Plain, () => terrain.DrawTerrainDecals(context, winter || weather.SnowCover > .05f, graphics.InspectGrid));
            });
            pipeline.Add(RenderLayer.Roads, "roads", _ => DrawSurface(SurfaceKind.Road, terrain.DrawRoads));
            pipeline.Add(RenderLayer.Roads, "yards", _ => yards.DrawGround(terrain, logistics));
            pipeline.Add(RenderLayer.Roads, "skid-trails", _ => DrawSurface(SurfaceKind.Track, terrain.DrawSkidTrails));
            pipeline.Add(RenderLayer.PlacementPreview, "skid-trail-highlight", _ => { if (terrain.HighlightSkidTrails) DrawSurface(SurfaceKind.Plain, terrain.DrawSkidTrailHighlight); });
            pipeline.Add(RenderLayer.HoverOverlay, "hover-overlay", context =>
            {
                surfaces.Kind = SurfaceKind.Plain;
                if (context.ShowTileHighlight) terrain.DrawHoveredTile();
            });
            pipeline.Add(RenderLayer.PlacementPreview, "forestry-preview", _ => DrawSurface(SurfaceKind.Plain, () =>
            {
                terrain.DrawManagementOverlay();
                terrain.DrawScorchedGround(Disasters, forest.ForestYear, Disasters?.ScorchFadeYears ?? 1);
                terrain.DrawPlantations(forest, graphics, logistics);
                terrain.DrawHarvestSites(logistics, activeFrame?.Timber);
                surfaces.Kind = SurfaceKind.Macadam;
                terrain.DrawStackSites(logistics, activeFrame?.Timber);
                surfaces.Kind = SurfaceKind.Plain;
                terrain.DrawForestryPreview();
                terrain.DrawParcelGround();
                content.DrawBuildingPreview(terrain, forest, logistics, graphics.BuildingPreview, graphics.BuildingFront, graphics.PlantSide);
                if (graphics.SidingPreview) content.DrawSidingPreview(terrain, logistics);
                if (graphics.BuildingPreview == TerrainEditTool.PlaceGameFixture) GameFixtureRenderer.DrawPreview(terrain, logistics, new(graphics.GameFixture, Math.Max(graphics.BuildingFront, 1)));
            }));
            pipeline.Add(RenderLayer.DecalEnd, "decal-state-end", _ => EndDecals());
            pipeline.Add(RenderLayer.Props, "ground-decor", _ => terrain.DrawGroundDecor());
            pipeline.Add(RenderLayer.Props, "props", context => {
                var timing = graphics.HideTrees ? null : graphics.ForestTiming;
                timing?.MarkForest(true);
                terrain.DrawTrees(forest, context, graphics, deferMaintenance: true);
                timing?.MarkForest(false);
            });
            pipeline.Add(RenderLayer.Buildings, "yard-props", _ => { yards.DrawProps(); gameFixtures.Draw(terrain, logistics); });
            pipeline.Add(RenderLayer.Buildings, "buildings", context => content.DrawMills(terrain, logistics, graphics, context.AnimationSeconds, activeFrame?.Profile ?? Presentation?.Invoke(), context.MotionInterpolationAlpha));
            pipeline.Add(RenderLayer.Animals, "wildlife", context => wildlife.Draw(terrain, forest, graphics, context));
            pipeline.Add(RenderLayer.Vehicles, "vehicles", context =>
                DrawSurface(SurfaceKind.Vehicle, () => VehicleRenderer.Draw(vehicles, terrain, context.MotionInterpolationAlpha, activeFrame?.Profile ?? Presentation?.Invoke(), activeFrame)));
            pipeline.Add(RenderLayer.Vehicles, "forest-machines", context =>
                DrawSurface(SurfaceKind.Vehicle, () => machines.Draw(terrain, logistics, graphics, context.MotionInterpolationAlpha, activeFrame?.Profile ?? Presentation?.Invoke(), activeFrame, effects, context.SimulationTimeSeconds)));
            pipeline.Add(RenderLayer.Vehicles, "guests", _ => { if (Guests != null) DrawSurface(SurfaceKind.Vehicle, Guests); });
            pipeline.Add(RenderLayer.Effects, "order-overlay", context =>
                DrawSurface(SurfaceKind.Plain, () => terrain.DrawOrderOverlay(context.SimulationTimeSeconds)));
            pipeline.Add(RenderLayer.Effects, "world-effects", context =>
                DrawSurface(SurfaceKind.Plain, () => { MarkerRenderedCount = EffectRenderer.Draw(effects, context.InterpolationAlpha, graphics.MarkerBudget); }));
            pipeline.Add(RenderLayer.Effects, "disasters", context =>
                DrawSurface(SurfaceKind.Plain, () => {
                    terrain.DrawDisasterEffects(Disasters, context.AnimationSeconds, forest.ForestYear, context.MotionInterpolationAlpha);
                    if (particles == null) return;
                    var focus = new OpenTK.Mathematics.Vector3((float)(context.ViewMinX + context.ViewMaxX) / 2, (float)(context.ViewMinY + context.ViewMaxY) / 2, 0);
                    terrain.CollectDisturbanceParticles(Disasters, CalendarSpeed?.Invoke() ?? 1, focus, particleSources);
                    particleSources.AddRange(content.Smoke);
                    var basis = FogParticleMotion.CameraBasis(context.CameraYaw, context.CameraTilt);
                    particles.Draw(particleSources, basis.Right, basis.Up, weather.Wind, (float)context.AnimationSeconds);
                }));
            pipeline.Add(RenderLayer.Effects, "cloud-wisps", _ => {
                if (graphics.Enhanced && graphics.Weather && graphics.Clouds)
                    clouds.Draw(weatherSurface, weather, graphics);
            }, writesDepth: false);
            pipeline.Add(RenderLayer.Weather, "weather", context =>
            {
                if (graphics.Enhanced && graphics.Weather)
                {
                    forestWeather.Draw(terrain, forest, weather, graphics, context, environment);
                    precipitation.Draw(weatherSurface, weather, context, graphics);
                }
            }, writesDepth: false);
            pipeline.Add(RenderLayer.DebugOverlay, "debug-overlay", context =>
            {
                surfaces.Kind = SurfaceKind.Plain;
                terrain.DrawNodeMarker(context.NodeMarkerRadius);
            }, writesDepth: true, enabled: context => context.ShowNodeMarker);
        }

        private void BeginDecals()
        {
            decalState?.Dispose();
            decalState = RenderDevice.CreateStateScope().Disable(RenderCapability.DepthTest).DepthWrite(false);
        }

        private void EndDecals()
        {
            decalState?.Dispose();
            decalState = null;
        }

        private void DrawSurface(SurfaceKind kind, Action draw) { surfaces.Kind = kind; draw(); }

        public void Dispose()
        {
            if (disposed) return; VerifyAccess();
            EndDecals(); content.Dispose(); yards.Dispose(); gameFixtures.Dispose(); machines.Dispose(); wildlife?.Dispose(); forestWeather.Dispose(); particles?.Dispose(); clouds.Dispose(); precipitation.Dispose(); surfaces?.Dispose();
            disposed = true;
        }
    }
}
