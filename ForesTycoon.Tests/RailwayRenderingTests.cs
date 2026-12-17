using OpenTK.Mathematics;

namespace ForesTycoon.Tests;

[Collection("Graphics backend")]
public class RailwayRenderingTests
{
    [Fact]
    public void LiveSceneRedrawsTheTimberLoadWithoutRebuildingTheTrack()
    {
        int uploads = 0;
        var backend = new GraphicsBackendTests.RecordingGraphicsBackend { OnGeometryUpload = _ => uploads++ };
        var environment = new RenderEnvironment(backend);
        using var active = environment.Activate();
        using var resources = environment;
        RenderDevice.Initialize();
        RenderDevice.SetCamera(Matrix4.CreateScale(.02f));
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        using var terrain = new Terrain(map, deferGeometry: true);
        var logistics = new ForestryLogistics(map, new ForestSystem(map));
        var piece = new RailLine { Tiles = [136, 152, 153] };
        logistics.Tracks.Add(piece);
        var line = new RailService { Route = piece.Tiles };
        logistics.Railways.Add(line);
        using var scene = new WorldContentRenderer();
        var classic = new GraphicsSettings { Enhanced = false };
        int Draw(float load)
        {
            line.Cargo = load;
            scene.DrawMills(terrain, logistics, classic);
            return backend.Vertices.Length;
        }
        int empty = Draw(0);
        Assert.True(empty > 0);
        int partial = Draw(3);
        Assert.True(partial > empty);
        Assert.True(Draw(RailService.Capacity) > partial);
        Assert.Equal(empty, Draw(0));
        Assert.Equal(1, uploads);
        logistics.Railways.Clear();
        logistics.Tracks.Clear();
        scene.DrawMills(terrain, logistics, classic);
        Assert.Equal(0, backend.LiveBuffers);
        logistics.Tracks.Add(new RailLine { From = -1, To = -1, Tiles = [136,152] });
        scene.DrawMills(terrain, logistics, classic);
        Assert.Equal(1, backend.LiveBuffers);
        Assert.Equal(2, uploads);
    }

    [Theory]
    [InlineData(137)]
    [InlineData(152)]
    public void ShedStandsBehindTheLoadingWagonFromTheOpeningView(int bend)
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        using var terrain = new Terrain(map, deferGeometry: true);
        var track = new RailwayTrack(terrain, [136, bend, 153]);
        var wagon = track.Train(0).Wagon.Row3.Xyz;
        var view = new IsometricCamera().CreateViewMatrix();
        Assert.True(Vector3.TransformPosition(track.Shed.Row3.Xyz, view).Z < Vector3.TransformPosition(wagon, view).Z);
    }

    [Fact]
    public void LoadingDockFoundationReachesTheDownhillBank()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, v) => v <= 8 ? 5 : 4);
        using var terrain = new Terrain(map, deferGeometry: true);
        var track = new RailwayTrack(terrain, [136, 152]);
        var outerFace = track.Geometry().Select(v => v.Position).Where(p => p.X < 3 && p.Y > 2.6f);
        Assert.Contains(outerFace, p => terrain.TryGetVisualGround(p.X, p.Y, out var z) && p.Z <= z);
    }

    [Fact]
    public void RailsReachBothOuterEdgesAndTheCarsTakeTheCornerIndependently()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        using var terrain = new Terrain(map, deferGeometry: true);
        // East, then north. The corner's entry and exit are (3, .5) and (5.5, 3).
        var track = new RailwayTrack(terrain, [136, 152, 153]);
        var vertices = track.Geometry();
        Assert.All(vertices, v => Assert.True(float.IsFinite(v.Position.LengthSquared)));
        var start = vertices.Where(v => Math.Abs(v.Position.X + 2) < .001f).ToArray();
        var finish = vertices.Where(v => Math.Abs(v.Position.Y - 8) < .001f).ToArray();
        var (engine, wagon) = track.Train(1);
        Assert.Contains(start, v => v.Position.Y < .5f && v.Position.Z == wagon.Row3.Z);
        Assert.Contains(start, v => v.Position.Y > .5f && v.Position.Z == wagon.Row3.Z);
        Assert.Contains(finish, v => v.Position.X < 5.5f && v.Position.Z == engine.Row3.Z);
        Assert.Contains(finish, v => v.Position.X > 5.5f && v.Position.Z == engine.Row3.Z);
        Assert.True(engine.Row0.Y > engine.Row0.X && wagon.Row0.X > wagon.Row0.Y);
        Assert.True(engine.Row3.X > wagon.Row3.X && engine.Row3.Y > wagon.Row3.Y);
        Assert.InRange(engine.Row3.Z, 8.01f, 9);
        Assert.Equal(engine.Row3.Z, wagon.Row3.Z, 4);
    }

    [Fact]
    public void ShortestLineKeepsBothCarsOnItsRailsAndMovesBetweenStops()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        using var terrain = new Terrain(map, deferGeometry: true);
        var track = new RailwayTrack(terrain, [136, 137]);
        var start = track.Train(0);
        var finish = track.Train(1);
        Assert.True(start.Wagon.Row3.Y < finish.Wagon.Row3.Y);
        Assert.True(start.Engine.Row3.Y < finish.Engine.Row3.Y);
        Assert.InRange(start.Wagon.Row3.Y, 0, 1);
        Assert.InRange(finish.Engine.Row3.Y, 5, 6);
        Assert.InRange(start.Engine.Row3.Y - start.Wagon.Row3.Y, 3.9f, 5);
        Assert.Equal(start.Engine.Row3.Y - start.Wagon.Row3.Y, finish.Engine.Row3.Y - finish.Wagon.Row3.Y, 4);
    }

    [Fact]
    public void FormationIsAsWideAsTheRoad()
    {
        Assert.Equal(Terrain.RoadSurfaceWidthFactor, 2 * RailwayTrack.HalfFormation, 3);
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        using var terrain = new Terrain(map, deferGeometry: true);
        var track = new RailwayTrack(terrain, [136, 137, 138, 139]);
        float tile = Math.Min(terrain.TileWidth, terrain.TileHeight);
        map.TryGetTileCenter(136, out var c);
        // The tiles run along Y, so lateral distance is |X - centre|.
        Assert.All(track.Geometry(true, false, false), v =>
            Assert.True(Math.Abs(v.Position.X - c.X) <= (RailwayTrack.HalfFormation + .03f) * tile + 1e-3f));
    }

    [Fact]
    public void CrossingTileHasNoBallastAboveRoad()
    {
        using var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        Assert.Equal(3, world.Map.BuildRoadTilePath(136, 168).Length);
        var plan = world.Logistics.PlanTrack(151, 153);
        Assert.Null(plan.Problem);
        world.QueueRailBuild(plan);
        world.ExecutePendingCommands();
        Assert.True(world.Map.IsLevelCrossing(152));
        using var terrain = new Terrain(world.Map, deferGeometry: true);
        var track = new RailwayTrack(terrain, [151, 152, 153]);
        float tile = Math.Min(terrain.TileWidth, terrain.TileHeight);
        world.Map.TryGetTileCenter(152, out var c);
        Assert.True(world.Map.TryGetRoadSurface(152, out var road, out var gradient));
        var inside = track.Geometry(true, false, false).Select(v => v.Position).Where(p =>
            Math.Abs(p.X - c.X) < terrain.TileWidth / 2 - 1e-3f && Math.Abs(p.Y - c.Y) < terrain.TileHeight / 2 - 1e-3f).ToArray();
        Assert.NotEmpty(inside);
        Assert.All(inside, p => Assert.True(p.Z <= road.Z + Vector2.Dot(gradient, p.Xy - road.Xy) + .012f * tile + 1e-4f, p.ToString()));
    }

    [Fact]
    public void OpenCrossingRaisesBothArms()
    {
        var backend = new GraphicsBackendTests.RecordingGraphicsBackend();
        var environment = new RenderEnvironment(backend);
        using var active = environment.Activate();
        using var resources = environment;
        RenderDevice.Initialize();
        RenderDevice.SetCamera(Matrix4.CreateScale(.02f));
        using var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(136, 168);
        world.QueueRailBuild(world.Logistics.PlanTrack(151, 153));
        world.ExecutePendingCommands();
        using var terrain = new Terrain(world.Map, deferGeometry: true);
        using var scene = new WorldContentRenderer();
        scene.DrawMills(terrain, world.Logistics, new GraphicsSettings { Enhanced = false }, 0);
        world.Map.TryGetRoadSurface(152, out var road, out _);
        float tile = Math.Min(terrain.TileWidth, terrain.TileHeight);
        // Two vertical arms reach well above the road on opposite verges.
        var tips = backend.Vertices.Select(v => v.Position).Where(p => p.Z > road.Z + .6f * tile).ToArray();
        Assert.Contains(tips, p => p.X > road.X);
        Assert.Contains(tips, p => p.X < road.X);
    }
}
