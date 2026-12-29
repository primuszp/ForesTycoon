using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>Game host adapter: presentation resources surround the independent simulation world.</summary>
sealed partial class GameWorld : SimulationWorld, IWorldInteractionTarget
{
    private DesktopWorldScene Scene => (DesktopWorldScene)SceneResources;
    private Terrain terrain => Scene.Terrain;
    private TerrainRenderer terrainRenderer => Scene.Renderer;
    internal GraphicsSettings Graphics { get; }
    internal int VisibleForestTileNearestCentre() => terrain?.VisibleForestTileNearestCentre(Forest) ?? -1;
    internal bool PickDisplayedTerrain(Vector3 near, Vector3 far, out Vector3 hit) =>
        (Graphics.TerrainReliefView != 0 || Graphics.CurvedEstate) && terrain != null && terrain.HasReliefGeometry
            ? terrain.PickRelief(near, far, out hit) : TryRaycastTerrain(near, far, out hit);

    internal GameWorld(TerrainSettings settings, double forestYearSeconds = EcologyTime.DefaultGameSecondsPerYear,
        SoilLandscapeDefinition soils = null, ClimateDefinition climate = null, bool enableRendering = true,
        EcologyResponseProgram responseRules = null, WorldScenario scene = null)
        : base(settings, forestYearSeconds, soils, climate, responseRules, scene)
    {
        Graphics = new GraphicsSettings { AutomaticWeather = true };
        SceneResources = new DesktopWorldScene(this);
        try { if (enableRendering) AttachRendering(); } catch { Dispose(); throw; }
    }

    internal GameWorld(TerrainMap map, double forestYearSeconds = EcologyTime.DefaultGameSecondsPerYear)
        : base(map, forestYearSeconds)
    {
        Graphics = new GraphicsSettings { AutomaticWeather = true };
        SceneResources = new DesktopWorldScene(this);
    }

    private GameWorld(TerrainMap map, GraphicsSettings graphics, double yearSeconds, SoilLandscapeDefinition soils,
        ClimateDefinition climate, Ecosystem ecosystem, bool deferRules, EcologyResponseProgram responses, WorldScenario scene)
        : base(map, yearSeconds, soils, climate, ecosystem, deferRules, responses, scene)
    {
        Graphics = graphics;
        SceneResources = new DesktopWorldScene(this);
    }

    protected override SimulationWorld CreateCandidate(TerrainMap map, double yearSeconds, SoilLandscapeDefinition soils,
        ClimateDefinition climate, Ecosystem preparedEcosystem = null, bool deferRules = false,
        EcologyResponseProgram initialResponses = null, WorldScenario scene = null)
        => new GameWorld(map, Graphics, yearSeconds, soils, climate, preparedEcosystem, deferRules, initialResponses, scene);

    internal void AttachRendering()
    {
        EnsureAvailable();
        Scene.Attach();
    }

    internal IEnumerable<int> PrepareScenePresentation(RenderContext? initialView = null)
    {
        EnsureAvailable();
        return Scene.PrepareWork(initialView);
    }

    internal int ReadyVisibleForestChunks(ForestLod lod) => terrain?.ReadyVisibleForestChunks(lod) ?? 0;
    internal ForestLod CurrentForestLod => terrain?.CurrentForestLod ?? ForestLod.Medium;
    internal bool ForestNearMemoryLimited => terrain?.ForestNearMemoryLimited == true;
    internal ForestFrameWorkload GetForestFrameWorkload() => terrain?.GetForestFrameWorkload(Graphics) ?? default;

    public int RoadPreviewCount => terrain?.RoadPreviewCount ?? 0;
    public bool CanalPreviewValid => terrain?.CanalPreviewValid ?? false;

    internal int FishCount=>terrainRenderer?.FishCount ?? 0;
    internal int FloodTilesDrawn => terrainRenderer?.FloodTilesDrawn ?? 0;
    internal int DisasterElementsDrawn => terrainRenderer?.DisasterElementsDrawn ?? 0;
    internal int WildlifeCount => terrainRenderer?.WildlifeCount ?? 0;
    internal bool TryGetWildlifePosition(out Vector3 position)
    {
        if (terrainRenderer != null) return terrainRenderer.TryGetWildlifePosition(out position);
        position = default; return false;
    }

    /// <summary>Per-tile RGBA tint of the active management lens drawn onto the terrain; null clears it.</summary>
    internal void SetManagementOverlay(uint[] colours) => terrain?.SetManagementOverlay(colours);
    internal void SetParcelSelection(CompartmentSelection selection, int hover) {
        if (terrain != null) { terrain.ParcelSelection = selection; terrain.BoundaryHover = hover;
            terrain.BoundaryBrush = selection?.Drawing == true && hover >= 0 ? selection.BrushAt(this, hover) : null; }
    }
    internal bool HighlightSkidTrails { set { if (terrain != null) terrain.HighlightSkidTrails = value; } }
    internal Vector3 SelectionPoint(int tile, float u, float v) => terrain.SelectionPoint(tile, u, v);
    internal List<Terrain.CompartmentPlate> CompartmentPlates => terrain?.CompartmentPlates;


    public int VisibleChunkCount => terrain?.VisibleChunkCount ?? 0;
    public int ForestChunkRebuilds => terrain?.ForestChunkRebuilds ?? 0;
    public long ForestGpuPayloadBytes => terrain?.ForestGpuPayloadBytes ?? 0;
    public long ForestCpuPayloadBytes => terrain?.ForestCpuPayloadBytes ?? 0;
    public long ForestBudgetExcessBytes => terrain?.ForestBudgetExcessBytes ?? 0;
    public int ForestResidentLods => terrain?.ForestResidentLods ?? 0;
    public int ForestCacheEvictions => terrain?.ForestCacheEvictions ?? 0;
    public long StaticGpuPayloadBytes => terrain?.StaticGpuPayloadBytes ?? 0;
    public long StaticCpuPayloadBytes => terrain?.StaticCpuPayloadBytes ?? 0;
    public long StaticBudgetExcessBytes => terrain?.StaticBudgetExcessBytes ?? 0;
    internal int DisturbanceParticleCount => terrainRenderer?.DisturbanceParticleCount ?? 0;
    public int WeatherParticleCount => terrainRenderer?.WeatherParticleCount ?? 0;
    public int WeatherCloudSteps => terrainRenderer?.WeatherCloudSteps ?? 0;
    public long WeatherCpuPayloadBytes => terrainRenderer?.WeatherCpuPayloadBytes ?? 0;
    public long WeatherGpuPayloadBytes => terrainRenderer?.WeatherGpuPayloadBytes ?? 0;
    public double WeatherCpuMilliseconds => terrainRenderer?.WeatherCpuMilliseconds ?? 0;
    public int FogParticleCount => terrainRenderer?.FogParticleCount ?? 0;
    public bool FogDepthFallback => terrainRenderer?.FogDepthFallback ?? false;
    public int MarkerRenderedCount => terrainRenderer?.MarkerRenderedCount ?? 0;

    public void SetSkidTrailPreview(int startTileId, int endTileId, bool remove) =>
        terrain?.SetSkidTrailPreview(startTileId, endTileId, remove);
    public void SetCanalPreview(int startTileId, int endTileId) => terrain?.SetCanalPreview(startTileId, endTileId);

    /// <summary>Order-tool marks drawn on the ground (targets, cursor tile, routes).</summary>
    internal OrderOverlay Orders => terrain?.Orders ?? throw new InvalidOperationException("Attach rendering before using visual overlays.");
    public void SetPassingPlacePreview(int start, int end, bool remove) =>
        terrain?.SetPassingPlacePreview(RoadNetworkPlan.PassingPlace(this, start, end, remove), remove);
    public void SetMaintenancePreview(int start, int end) => terrain?.SetMaintenancePreview(start, end);
    public void SetRoadRepairPreview(int startTileId, int endTileId) => terrain?.SetRoadRepairPreview(startTileId, endTileId);

    public bool TryQueueCompartment(int tile, TerrainEditTool tool, ForestSpecies species, int percent)
    {
        if (Logistics.CompartmentAt(tile) == null) return false;
        switch (tool) {
            case TerrainEditTool.PlantForest: QueueCompartmentOrder(tile, CompartmentWork.Plant, (int)species); break;
            case TerrainEditTool.ThinForest: QueueCompartmentOrder(tile, CompartmentWork.Thin, percent); break;
            case TerrainEditTool.TendPlantation: QueueCompartmentOrder(tile, CompartmentWork.Tend); break;
            case TerrainEditTool.HarvestForest: QueueCompartmentOrder(tile, CompartmentWork.Harvest); break;
            default: return false;
        }
        return true;
    }

    public void SetForestryPreview(int startTileId, int endTileId, bool removal) =>
        terrain?.SetForestryPreview(startTileId, endTileId, removal, startTileId == endTileId ? Logistics.CompartmentAt(startTileId)?.Tiles : null);
    public void ClearForestryPreview() => terrain?.ClearForestryPreview();
    ulong IWorldInteractionTarget.NavigationVersion => Map.NavigationVersion;
    public int[] CompartmentTiles(int tile) => Logistics.CompartmentAt(tile)?.Tiles;
    public int ForestryPreviewCount => terrain?.ForestryPreviewCount ?? 0;


    public void Draw(RenderContext context) => Draw(context, default);

    internal void Draw(RenderContext context, SceneFrameOutput output, WorldPresentationFrame frame = null)
    {
        EnsureAvailable();
        if (terrainRenderer == null) throw new InvalidOperationException("Attach rendering before drawing a headless world.");
        ForestSpeciesBook.WithContext(SpeciesContext, () => { terrainRenderer.Draw(context, output, frame); return 0; });
    }
    internal bool MapGeometryPrepared => terrainRenderer?.MapGeometryPrepared == true;
    internal System.Collections.Generic.IEnumerable<float> PrepareMapGeometry(RenderContext? initialView = null)
    {
        EnsureAvailable();
        if (terrainRenderer == null) throw new InvalidOperationException("Attach rendering before preparing a map.");
        return PrepareMapGeometryWithSpecies(initialView);
    }
    private IEnumerable<float> PrepareMapGeometryWithSpecies(RenderContext? initialView)
    {
        using var work = terrainRenderer.PrepareMapGeometry(initialView).GetEnumerator();
        while (ForestSpeciesBook.WithContext(SpeciesContext, () => work.MoveNext())) yield return work.Current;
    }

    public void SetRoadPreview(int startTileId, int endTileId, bool remove, RoadBend bend, RoadPaving surface) =>
        terrain?.SetRoadPreview(startTileId, endTileId, remove, bend, surface);
    public RoadBend BendToward(int start, int next) => Map.BendToward(start, next);
    public RoadBend ResolveBend(int start, int end, RoadBend bend) => Map.ResolveBend(start, end, bend);
    public void ClearRoadPreview() => terrain?.ClearRoadPreview();


}
