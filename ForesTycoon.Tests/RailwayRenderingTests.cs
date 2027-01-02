using OpenTK.Mathematics;

namespace ForesTycoon.Tests;

[Collection("Graphics backend")]
public class RailwayRenderingTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CrossingDeckMatchesWheelHeightInBothDirections(bool east)
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        int[] rail = east ? [135, 136, 137] : [120, 136, 152];
        map.BuildRoadTilePath(east ? 120 : 135, east ? 152 : 137);
        map.BuildRailBed(rail);
        using var terrain = new Terrain(map, deferGeometry: true);
        var centre = new RailwayTrack(terrain, rail).Crossing(1).Row3.Xyz;
        float Surface(float distance)
        {
            var point = centre + (east ? Vector3.UnitX : Vector3.UnitY) * distance * WorldScale.MetresToWorld;
            Assert.True(map.TryGetDrivingSurfaceZ(point.X, point.Y, out var z));
            return z;
        }
        Assert.Equal(centre.Z, Surface(0), 4);
        Assert.Equal(centre.Z, Surface(.72f), 4);
        Assert.Equal(Surface(3), Surface(-3), 4);
        Assert.True(Surface(0) > Surface(3) && Surface(3) > Surface(5));
        Assert.Equal(Surface(7), Surface(9), 4);
        terrain.SetCurvedEstate(true);
        Assert.True(terrain.TryGetVisualDrivingSurface(centre.X, centre.Y, out var curved));
        Assert.Equal(centre.Z, curved, 4);
    }

    [Fact]
    public void LiveSceneRedrawsTheTimberLoadWithoutRebuildingTheTrack()
    {
        int uploads = 0;
        var backend = new GraphicsBackendTests.RecordingGraphicsBackend { OnGeometryUpload = _ => uploads++ };
        var environment = new RenderEnvironment(backend);
        using var active = environment.Activate();
        using var resources = environment;
        Models.ModelRenderBackends.Create = _ => new NoModels();
        RenderDevice.Initialize();
        RenderDevice.SetCamera(Matrix4.CreateScale(.02f));
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        using var terrain = new Terrain(map, deferGeometry: true);
        var logistics = new ForestryLogistics(map, new ForestSystem(map));
        var line = new RailLine { Tiles = [136, 152, 153] };
        logistics.Railways.Add(line);
        using var scene = new WorldContentRenderer();
        var classic = new GraphicsSettings { Enhanced = false };
        int Draw(float load)
        {
            line.Cargo = load;
            scene.DrawMills(terrain, logistics, classic, 0);
            return backend.Vertices.Length;
        }
        int empty = Draw(0);
        Assert.True(empty > 0);
        int partial = Draw(3);
        Assert.True(partial > empty);
        Assert.True(Draw(logistics.TrainCapacity(line)) > partial);
        Assert.Equal(empty, Draw(0));
        Assert.Equal(2, uploads); // the network's track and this line's stations

        logistics.Railways.Clear();
        scene.DrawMills(terrain, logistics, classic, 0);
        Assert.Equal(0, backend.LiveBuffers);
        logistics.UnfinishedTracks.Add(new RailLine { From = -1, To = -1, Tiles = [136,152] });
        scene.DrawMills(terrain, logistics, classic, 0);
        Assert.Equal(1, backend.LiveBuffers); // no stations yet: only the track
        Assert.Equal(3, uploads);
    }

    [Theory]
    [InlineData(137)]
    [InlineData(152)]
    public void ShedStandsBehindTheLoadingWagonFromTheOpeningView(int bend)
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        using var terrain = new Terrain(map, deferGeometry: true);
        var track = new RailwayTrack(terrain, [136, bend, 153]);
        var wagon = track.Train(0).Wagon.Body.Row3.Xyz;
        var view = new IsometricCamera().CreateViewMatrix();
        Assert.True(Vector3.TransformPosition(track.Shed.Row3.Xyz, view).Z < Vector3.TransformPosition(wagon, view).Z);
    }

    [Fact]
    public void LoadingDockFoundationReachesTheDownhillBank()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, v) => v <= 8 ? 5 : 4);
        using var terrain = new Terrain(map, deferGeometry: true);
        var track = new RailwayTrack(terrain, [136, 152]);
        var outerFace = track.Geometry().Select(v => v.Position).Where(p => p.X < 3 && p.Y > 1.7f);
        Assert.Contains(outerFace, p => terrain.TryGetVisualGround(p.X, p.Y, out var z) && p.Z <= z);
    }

    [Fact]
    public void RailsReachBothOuterEdgesAndTheCarsTakeTheCornerIndependently()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        using var terrain = new Terrain(map, deferGeometry: true);
        // East, then north. The corner's entry and exit are (3, .5) and (5.5, 3).
        var track = new RailwayTrack(terrain, [136, 152, 153]);
        var vertices = RailwayRenderer.NetworkGeometry(terrain, [[136, 152, 153]]);
        Assert.All(vertices, v => Assert.True(float.IsFinite(v.Position.LengthSquared)));
        var start = vertices.Where(v => Math.Abs(v.Position.X + 2) < .001f).ToArray();
        var finish = vertices.Where(v => Math.Abs(v.Position.Y - 8) < .001f).ToArray();
        var (engine, wagon) = track.Train(1);
        Assert.Contains(start, v => v.Position.Y < .5f && v.Position.Z == wagon.Body.Row3.Z);
        Assert.Contains(start, v => v.Position.Y > .5f && v.Position.Z == wagon.Body.Row3.Z);
        Assert.Contains(finish, v => v.Position.X < 5.5f && v.Position.Z == engine.Body.Row3.Z);
        Assert.Contains(finish, v => v.Position.X > 5.5f && v.Position.Z == engine.Body.Row3.Z);
        Assert.True(engine.Body.Row0.Y > engine.Body.Row0.X && wagon.Body.Row0.X > wagon.Body.Row0.Y);
        Assert.True(engine.Body.Row3.X > wagon.Body.Row3.X && engine.Body.Row3.Y > wagon.Body.Row3.Y);
        Assert.InRange(engine.Body.Row3.Z, 8.01f, 9);
        Assert.Equal(engine.Body.Row3.Z, wagon.Body.Row3.Z, 4);
    }

    // The track is laid tile by tile from the network; the sleepers stay where the line's own track had them.
    [Fact]
    public void NetworkPiecesLaySleepersAlongTheTrainsRails()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        using var terrain = new Terrain(map, deferGeometry: true);
        var line = new RailwayTrack(terrain, [136, 152, 153]).Ties().Select(t => t.Row3.Xyz).ToArray();
        var straight = RailwayTrack.Piece(terrain, 136, 152, -1).Ties().ToArray();
        var curve = RailwayTrack.Piece(terrain, 152, 136, 153).Ties().ToArray();
        var end = RailwayTrack.Piece(terrain, 153, 152, -1).Ties().ToArray();
        Assert.Equal((int)Math.Round(50 / DioramaScale.RailUnit), straight.Length);
        Assert.Equal((int)Math.Round(39.27f / DioramaScale.RailUnit), curve.Length); // a quarter circle is π/4 of the straight
        var pieces = straight.Concat(curve).Concat(end).Select(t => t.Row3.Xyz).ToArray();
        // Each piece rounds its own number of sleepers, so the two layouts may drift by part of a sleeper's spacing.
        Assert.InRange(pieces.Length, line.Length - 1, line.Length + 1);
        float tile = terrain.TileWidth;
        Assert.All(pieces, p => Assert.True(line.Min(q => (q - p).Length) < .035f * tile));
    }

    // The branch's bed lies lower inside the switch; at the tile's edge a step would let the grass show through.
    [Fact]
    public void BranchBedMeetsTheNextTileWithoutAStep()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        using var terrain = new Terrain(map, deferGeometry: true);
        int[][] network = [[120, 136, 152, 168], [120, 136, 137, 138]];
        float tile = DioramaScale.RailUnit;
        map.TryGetTileCenter(136, out var from);
        map.TryGetTileCenter(137, out var to);
        var edge = (from + to) * .5f;
        var across = (to - from).Normalized();
        float head = RailwayTrack.Piece(terrain, 137, 136, 138).Ties().First().Row3.Z;
        var depths = RailwayRenderer.NetworkGeometry(terrain, network).Select(v => v.Position)
            .Where(p => Math.Abs(Vector3.Dot(p - edge, across)) < 1e-3f * tile && (p - edge).Xy.Length < .4f * tile)
            .Select(p => (head - p.Z) / tile).ToArray();
        Assert.Contains(depths, d => Math.Abs(d - .045f) < 2e-4f);
        Assert.DoesNotContain(depths, d => d is > .046f and < .0795f or > .081f and < .09f);
    }

    // The preview used to stop at the end tiles' centres and bend on its own curve with its own sleepers.
    [Fact]
    public void PreviewIsTheTrackItBuildsSleeperForSleeperOverAFoundation()
    {
        using var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        world.QueueElevationEdit(world.Map.GetNode(6, 6).Id, 1, 0, 1);
        world.ExecutePendingCommands();
        var map = world.Map;
        var plan = world.Logistics.PlanTrack(map.GetTile(2, 5).Id, map.GetTile(9, 8).Id);
        Assert.Null(plan.Problem);
        Matrix4[] Ties(Dictionary<int, int>? planned)
        {
            using var terrain = new Terrain(map, deferGeometry: true);
            return new RailwayTrack(terrain, plan.Tiles, planned).Ties().ToArray();
        }
        var preview = Ties(plan.BedHeights);
        world.QueueRailBuild(plan);
        world.ExecutePendingCommands();
        var built = Ties(null);
        Assert.Equal(built.Length, preview.Length);
        float rise = built.Max(t => t.Row3.Z) - built.Min(t => t.Row3.Z);
        Assert.True(rise > 1, "the line climbs over the raised corner");
        for (int i = 0; i < built.Length; i++)
            Assert.True((built[i].Row3.Xyz - preview[i].Row3.Xyz).Length < 1e-4f, $"sleeper {i}");
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(RailwayRenderer.BoughtStretch)]
    public void ShortestLineKeepsBothCarsOnItsRailsAndMovesBetweenStops(float requested)
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        using var terrain = new Terrain(map, deferGeometry: true);
        var track = new RailwayTrack(terrain, [136, 137]);
        var start = track.Train(0, requested);
        var finish = track.Train(1, requested);
        Assert.Equal(1f, start.Engine.Stretch);
        Assert.True(float.IsFinite(start.Engine.Front.Row0.LengthSquared));
        Assert.True(start.Wagon.Body.Row3.Y < finish.Wagon.Body.Row3.Y);
        Assert.True(start.Engine.Body.Row3.Y < finish.Engine.Body.Row3.Y);
        Assert.InRange(start.Wagon.Body.Row3.Y, 0, 1);
        Assert.InRange(finish.Engine.Body.Row3.Y, 5, 6);
        Assert.InRange(start.Engine.Body.Row3.Y - start.Wagon.Body.Row3.Y, .78f * DioramaScale.RailUnit, DioramaScale.RailUnit);
        Assert.Equal(start.Engine.Body.Row3.Y - start.Wagon.Body.Row3.Y, finish.Engine.Body.Row3.Y - finish.Wagon.Body.Row3.Y, 4);
    }

    private sealed class NoModels : Models.IModelRenderBackend
    {
        public Models.IModelRenderBatch BeginBatch() => null!;
        public void Draw(Models.AnimatedGlbModel.Pose pose, Matrix4 transform, in Models.ModelRenderFrame frame, ReadOnlySpan<int> order, Models.IModelRenderBatch batch) { }
        public void Dispose() { }
    }

    [Fact]
    public void CrossingRampMeetsBothFlatSurfacesTangentially()
    {
        foreach (float end in new[]{WorldScale.CrossingHalfDeck, WorldScale.CrossingHalfRamp})
            Assert.InRange(Math.Abs(WorldScale.CrossingRise(end - .01f) - WorldScale.CrossingRise(end + .01f)), 0, .0001f);
    }

    [Fact]
    public void SignalHasAWhiteAspectAndAlternatingRedLights()
    {
        Assert.Equal(0, RailwayRenderer.LitLamp(false, .1));
        Assert.Null(RailwayRenderer.LitLamp(false, .6));
        Assert.Equal(-1, RailwayRenderer.LitLamp(true, .1));
        Assert.Equal(1, RailwayRenderer.LitLamp(true, .6));
    }
}
