using System.Collections.Generic;

namespace ForesTycoon;

/// <summary>Owns the terrain geometry and renderer for a game or editor world on its graphics thread.</summary>
internal sealed class DesktopWorldScene(GameWorld world) : IWorldScene
{
    internal Terrain Terrain { get; private set; }
    internal TerrainRenderer Renderer { get; private set; }
    public bool Attached => Renderer != null;
    public void VerifyAccess() => Renderer?.VerifyAccess();
    public void InvalidateGround() => Terrain?.InvalidateGround();

    public void BindQueries()
    {
        if (!Attached) return;
        world.VehicleState.TruckModel = VehicleRenderer.Geometry;
        Renderer.Presentation = () => world.Presentation;
        Renderer.CalendarSpeed = () => System.Math.Max(1, (int)System.Math.Round(world.MeasuredCalendarSpeed));
        Renderer.FloodDepth = id => world.Environment?.SurfaceDepth(id) ?? 0;
        Terrain.SideProfile = world.SideProfile;
        Terrain.GroundOf = world.TileGround;
        Terrain.InvalidateGround();
    }

    public void Attach() => world.WithSpecies(() => { SimulationWork.Complete(AttachWork()); return 0; });

    private IEnumerable<int> AttachWork()
    {
        if (Attached) { VerifyAccess(); yield break; }
        var terrain = new Terrain(world.Map, deferGeometry: true);
        try {
            foreach (int unit in terrain.PrepareBaseGeometryWork()) yield return unit;
            Renderer = new TerrainRenderer(terrain, world.VehicleState, world.EffectState, world.Forest,
                world.Graphics, world.Environment, world.Wildlife, world.Logistics) { Disasters = world.Disasters };
            Terrain = terrain;
            BindQueries();
        } finally { if (Terrain != terrain) terrain.Dispose(); }
    }

    public IEnumerable<int> PrepareWork() => PrepareWork(null);

    internal IEnumerable<int> PrepareWork(RenderContext? initialView)
    {
        foreach (int unit in AttachWork()) yield return unit;
        foreach (float progress in world.PrepareMapGeometry(initialView)) yield return 64;
    }

    public void ExchangeResources(IWorldScene candidate)
    {
        var other = (DesktopWorldScene)candidate;
        (Terrain, other.Terrain) = (other.Terrain, Terrain);
        (Renderer, other.Renderer) = (other.Renderer, Renderer);
    }

    public IEnumerable<int> DisposeWork()
    {
        Renderer?.Dispose();
        Renderer = null;
        if (Terrain != null) foreach (int unit in Terrain.DisposeWork()) yield return unit;
        Terrain = null;
    }
}
