using OpenTK.Mathematics;
namespace ForesTycoon.Tests;
public class DioramaScaleTests
{
    private const float Tile = 5f;

    [Fact]
    public void SceneUsesTheSameMetreForTreesMachineryAndRoadVehicles()
    {
        Assert.Equal(WorldScale.MetresToWorld, TreeScale.MetresToWorld);
        Assert.Equal(WorldScale.MetresToWorld, ForestMachineRenderer.MetreScale);
        using var truck = VehicleRenderer.LoadModel(VehicleRenderer.ModelPath());
        var g = truck.Geometry;
        var body = g.Articulated ? g.Trailer : g.Cab;
        float metres = g.RoadScale / WorldScale.MetresToWorld;
        Assert.Equal(2.55f, (body.Max.Y - body.Min.Y) * metres, 4);
        Assert.True(truck.Width * g.RoadScale < WorldScale.LaneWidth);
        float length = (g.Cab.Max.X - body.Min.X) * metres;
        if (g.Articulated) Assert.InRange(length, 16, 17);
        Assert.True(length * WorldScale.MetresToWorld < Depot.BayDepth * Tile);
    }

    [Fact]
    public void RailCentreSpacingAndPavedWidthUseTerrainMetres()
    {
        using var terrain = new Terrain(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4), deferGeometry: true);
        Assert.Equal(7.2f, terrain.RoadLaneWidth / WorldScale.MetresToWorld, 4);
        Assert.Equal(1.435f, 2 * RailwayTrack.HalfGauge * DioramaScale.RailUnit / WorldScale.MetresToWorld, 4);
    }

    [Fact]
    public void TightExitStopsBeforeReversingStraightToTheGate()
    {
        Vector3 bay = new(4, -2.5f, 0), road = new(-2.5f, -8.675f, 0);
        Depot.YardPose At(float progress) => Depot.Yard(bay, -MathF.PI / 2, road, 0, Tile, progress, false);
        var stop = At(.67f);
        Assert.Equal(stop, At(.71f));
        Assert.True(stop.Position.X > bay.X);
        var reverse = At(.85f);
        Assert.InRange(reverse.Position.X, road.X, stop.Position.X);
        Assert.True(reverse.Travel < stop.Travel);
        Assert.Equal(0, reverse.Articulation);
        Assert.Equal(road, At(1).Position);
        Assert.Equal(0, new DepotMove(1, 0, false, .67, Align: true).Speed);
        Assert.Equal("visszatolat", new DepotMove(1, 0, false, .85, Align: true).Status);
    }

    [Fact]
    public void LongBodiesOnASlopeAreSeparatedAlongTheRoadNormal()
    {
        var shape = new BodyBounds(new(-4, -1, 0), new(4, 1, 1));
        var slope = Matrix4.CreateRotationY(.42f);
        var low = shape.Place(slope, 0, 1);
        var high = shape.Place(slope * Matrix4.CreateTranslation(slope.Row2.Xyz * 1.05f), 0, 1);
        Assert.False(low.Touches(high));
        Assert.True(low.Touches(high with { Centre = high.Centre - high.Up * .1f }));
    }

    [Theory]
    [InlineData(false, -1f, -1.8848f, false)]
    [InlineData(true, -1f, -1.8848f, false)]
    [InlineData(false, -1f, -2.1152f, true)]
    [InlineData(true, -1f, -2.1152f, true)]
    [InlineData(false, 1f, -1.8848f, false)]
    [InlineData(true, 1f, -1.8848f, false)]
    [InlineData(false, 1f, -2.1152f, true)]
    [InlineData(true, 1f, -2.1152f, true)]
    [InlineData(false, 0, -1.8848f, false)]
    [InlineData(true, 0, -1.8848f, false)]
    [InlineData(false, 0, -2.1152f, true)]
    [InlineData(true, 0, -2.1152f, true)]
    public void ImportedBodiesClearTheOccupiedBayInBothGears(bool repository, float access, float depth, bool east)
    {
        using var model = VehicleRenderer.LoadModel(repository
            ? Path.Combine(AppContext.BaseDirectory, "Assets", "Vehicles", "log-truck.glb")
            : VehicleRenderer.ModelPath());
        var geometry = model.Geometry;
        float facing = -MathF.PI / 2;
        Vector3 Bay(int i) => Depot.LocalBay(i) * Tile - Vector3.UnitY * geometry.Rear * geometry.RoadScale;
        var road = new Vector3(access, depth, 0) * Tile;
        Span<RigBox> fixedBoxes = stackalloc RigBox[2], moving = stackalloc RigBox[2];
        foreach (bool parking in new[] { false, true })
            for (int x = 0; x < 2; x++) {
                int n = geometry.YardBoxes(new(Bay(1 - x), facing, 0, 0, 0), fixedBoxes);
                Assert.Equal(model.Articulated ? 2 : 1, n);
                for (int i = 0; i <= 1000; i++) {
                    var pose = Depot.Yard(Bay(x), facing, road, east ? 0 : MathF.PI, Tile, i / 1000f, parking);
                    geometry.YardBoxes(pose, moving);
                    Assert.False(RigBox.Touch(moving[..n], fixedBoxes[..n]), $"x={x} parking={parking} at {i / 10.0}%");
                }
            }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public void TrailerClearsTheNextBayBeforeSwingingAcrossIt(int x, bool parking)
    {
        var g = TruckGeometry.Standard;
        var bay = Depot.LocalBay(x) * Tile - Vector3.UnitY * g.Rear * g.RoadScale;
        var gate = new Vector3(-1f, -2f, 0) * Tile + Vector3.UnitY * WorldScale.LaneOffset;
        var neighbour = Depot.LocalBay(1 - x) * Tile - Vector3.UnitY * g.Rear * g.RoadScale;
        Span<RigBox> parked = stackalloc RigBox[2], moving = stackalloc RigBox[2];
        g.YardBoxes(new(neighbour, -MathF.PI / 2, 0, 0, 0), parked);
        for (int i = 0; i <= 1000; ++i) {
            var pose = Depot.Yard(bay, -MathF.PI / 2, gate, MathF.PI, Tile, i / 1000f, parking);
            g.YardBoxes(pose, moving);
            Assert.False(RigBox.Touch(moving, parked), $"bodies touch at {i / 10.0}%");
            var trailer = moving[1];
            for (int j = 0; j <= 30; j++)
                for (int side = -1; side <= 1; side += 2) {
                    var edge = trailer.Centre + trailer.Left * (trailer.Half.Y * side) + trailer.Forward * (trailer.Half.X * (j / 15f - 1));
                    if (edge.Y > parked[0].Centre.Y - parked[0].Half.X)
                        Assert.InRange(Math.Abs(edge.X - bay.X), 0, Depot.BayWidth * Tile / 2);
                }
        }
    }

    [Fact]
    public void ParkingTakesOverTheIncomingHitchWithoutSnappingStraight()
    {
        var road = new VehicleRoadRoute([new(-10, -10, 0), new(-5, -10, 0)], [default, default]);
        var truck = new Vehicle(1, [1, 2], 1, roadRoute: road) { Spec = GameTuning.Default.Truck };
        var rig = new VehicleKinematics(truck.Spec.Geometry, new(-16, -32), -.1);
        Assert.True(rig.Advance(2, .28, 1));
        truck.SteeringDriver = new(rig);
        double joint = VehicleKinematics.Wrap(rig.Units[1].Yaw - rig.Units[0].Yaw);
        Assert.True(Math.Abs(joint) > .05);
        var At = Depot.TruckPath(truck, TruckGeometry.Standard, Depot.LocalBay(0) * Tile, -MathF.PI / 2, Tile, true);
        Assert.Equal(joint, At(0).Articulation, 5);
        Assert.InRange(Math.Abs(At(.1f).Articulation), .001, Math.Abs(joint));
        Assert.Equal(At(.28f), At(.35f));
        Assert.Equal(0, At(1).Articulation, 5);
    }

    [Fact]
    public void ReversingStopsBeforeChangingGearAndFollowsTheDepartureArcBackwards()
    {
        var bay = new Vector3(0, -2, 0);
        var road = new Vector3(-2, -7, 0);
        var stop = Depot.Yard(bay, -MathF.PI / 2, road, 0, Tile, .28f, true);
        Assert.True(stop.Position.X > road.X);
        Assert.Equal(stop, Depot.Yard(bay, -MathF.PI / 2, road, 0, Tile, .35f, true));
        bool steered = false;
        var previous = stop;
        for (int i = 1; i <= 100; i++) {
            var pose = Depot.Yard(bay, -MathF.PI / 2, road, 0, Tile, .36f + .64f * i / 100, true);
            var delta = pose.Position - previous.Position;
            Assert.True(delta.Length < .21f);
            Assert.True(Vector3.Dot(delta, new Vector3(MathF.Cos(pose.Yaw), MathF.Sin(pose.Yaw), 0)) <= .001f);
            Assert.True(Math.Abs(VehicleKinematics.Wrap(pose.Yaw - previous.Yaw)) < .1);
            steered |= Math.Abs(pose.Articulation) > .1f;
            previous = pose;
        }
        Assert.True(steered);
        Assert.True((previous.Position - bay).Length < .001f);
        Assert.Equal(0, previous.Articulation, 4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ForwarderStaysClearOfParkedMachinesAtTheRoadsideGate(bool returning)
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        Assert.True(map.TryGetBuildingFootprint(67, Depot.Side, out var area, out var centre));
        var home = new Depot { Footprint = area, Position = centre, TileId = 67 };
        int[] path = returning ? [34, 50, 66, 67] : [67, 66, 50, 34];
        double gate = home.MachineGate(path, returning);
        Assert.True(ForestMachineRenderer.TrySample(map, path, gate, out var entry, out var tangent));
        var bay = home.ParkingBay(map, 1);
        var body = new BodyBounds(new(-6.1f, -1.8f, 0), new(6.1f, 1.8f, 4));
        RigBox At(Vector3 point, float yaw) => body.Place(Matrix4.CreateRotationZ(yaw) * Matrix4.CreateTranslation(point), 0, WorldScale.MetresToWorld);
        var left = At(home.ParkingBay(map, 0), -MathF.PI / 2);
        var right = At(home.ParkingBay(map, 2), -MathF.PI / 2);
        for (int step = 0; step <= 500; step++) {
            var move = Depot.Yard(bay, -MathF.PI / 2, new(entry.X, entry.Y, bay.Z),
                MathF.Atan2(tangent.Y, tangent.X), Tile, step / 500f, returning, truck: false);
            var box = At(move.Position, move.Yaw);
            Assert.False(box.Touches(left) || box.Touches(right), $"machine clipped a neighbour at {step / 5f}%");
        }
    }

    [Fact]
    public void EveryBayHasItsOwnExitAndRoomBeforeTheShed()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        var depot = new Depot { Position = Vector3.Zero };
        var places = Enumerable.Range(0, Depot.Places).Select(i => depot.ParkingBay(map, i)).ToArray();
        for (int i = 0; i < places.Length; i++) {
            float halfLength = 8.3f * WorldScale.MetresToWorld;
            Assert.True(Math.Abs(places[i].X) + Depot.BayWidth * Tile / 2 <= 1.5f * Tile);
            Assert.InRange(places[i].Y + halfLength, -1.5f * Tile, .64f * Tile);
            Assert.True(places[i].Y - halfLength >= -1.5f * Tile);
            for (int j = 0; j < i; j++)
                Assert.True(Math.Abs(places[i].X - places[j].X) >= 5 * WorldScale.MetresToWorld, $"Bays {i} and {j} overlap");
        }
    }

    [Theory]
    [InlineData("harvester")]
    [InlineData("forwarder")]
    [InlineData("skidder")]
    public void ParkedMachineFitsItsPaintedBay(string kind)
    {
        var model = MachineModelFile.Load(kind, ForesTycoon.Rules.PresentationProfile.Default);
        if (model == null) return; // Optional content.
        var pose = model.CreatePose();
        pose.Evaluate(null, 0);
        var axis = Matrix4.CreateRotationX(MathF.PI / 2) * Matrix4.CreateScale(ForestMachineRenderer.MetreScale);
        var (min, max) = ImportedSceneAsset.Bounds(model, pose, axis);
        var bay = new Vector3(17, 13, 3);
        var frame = ForestMachineRenderer.ParkedFrame(min, max, bay);
        var (lo, hi) = ImportedSceneAsset.Bounds(model, pose, axis * frame);
        Assert.True(((hi - lo) - (max - min)).Length < .001f, "Parking must preserve the working dimensions");
        Assert.InRange(Math.Abs(lo.Z - bay.Z), 0, .001f);
        foreach (var corner in new[] { lo, hi }) {
            Assert.True(Math.Abs(corner.X - bay.X) < Depot.BayDepth / 2 * Tile);
            Assert.True(Math.Abs(corner.Y - bay.Y) < Depot.BayWidth / 2 * Tile);
        }
    }

    private static (float Length, float Height) Truck()
    {
        using var truck = GlbTruckModel.Load(Path.Combine(AppContext.BaseDirectory, "Assets", "Vehicles", "log-truck.glb"));
        var vertices = truck.Parts.SelectMany(p => p.Vertices).ToArray();
        float scale = truck.Geometry.RoadScale;
        return ((vertices.Max(v => v.Position.X) - vertices.Min(v => v.Position.X)) * scale, vertices.Max(v => v.Position.Z) * scale);
    }

    [Fact]
    public void SawmillFillsButNeverLeavesItsTwoByTwoFootprint()
    {
        using var mill = new ImportedSceneAsset(ContentFiles.Find("Assets/Buildings/sawmill.glb"),
            DioramaScale.SawmillWidth(Tile, Tile), footprint: DioramaScale.SawmillFootprint(Tile, Tile));
        var (min, max) = ImportedSceneAsset.Bounds(mill.Model, mill.Pose, mill.Normalization);
        Assert.All(new[] { min.X, min.Y }, value => Assert.True(value >= -Tile - 0.01f));
        Assert.All(new[] { max.X, max.Y }, value => Assert.True(value <= Tile + 0.01f));
        Assert.True(max.X - min.X >= 27.9f * WorldScale.MetresToWorld, "The sawmill should span 28 m.");
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void TruckIsClearlySmallerThanTheSawmillAndLargerThanTheElk()
    {
        var (truckLength, truckHeight) = Truck();
        using var mill = new ImportedSceneAsset(ContentFiles.Find("Assets/Buildings/sawmill.glb"),
            DioramaScale.SawmillWidth(Tile, Tile), footprint: DioramaScale.SawmillFootprint(Tile, Tile));
        var (millMin, millMax) = ImportedSceneAsset.Bounds(mill.Model, mill.Pose, mill.Normalization);
        Assert.True(truckLength < 2.1f * Tile, $"truck {truckLength:F2}"); // the traffic rules keep two tiles per truck
        Assert.True(truckHeight * 1.8f < millMax.Z - millMin.Z, $"truck {truckHeight:F2} vs mill {millMax.Z - millMin.Z:F2}");

        var elk = AnimatedGlbModel.Load(Path.Combine(AppContext.BaseDirectory, "Assets", "Wildlife", "elk.glb"));
        var pose = elk.CreatePose(); pose.Evaluate("Stand_Eating_01", 0);
        var (elkMin, elkMax) = ImportedSceneAsset.Bounds(elk, pose, WildlifeRenderer.Axis * Matrix4.CreateScale(DioramaScale.Elk));
        Assert.True(elkMax.Z - elkMin.Z < truckHeight * 1.3f, $"elk {elkMax.Z - elkMin.Z:F2} vs truck {truckHeight:F2}");
        Assert.True(Math.Max(elkMax.X - elkMin.X, elkMax.Y - elkMin.Y) < truckLength * 0.5f);
    }

    [Fact]
    public void TruckGatesExcludeTheLevelCrossing()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        map.BuildRoadTilePath(34, 98);
        map.BuildRailBed([64,65,66]);
        var depot = new Depot { Footprint = [51,52,53,67,68,69,83,84,85] };
        map.TryGetTileCenter(68, out depot.Position);
        Assert.DoesNotContain(66, depot.TruckDocks(map));
        Assert.Equal(new[]{50,82}, depot.TruckDocks(map));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    public void WholeRigFitsAnOffsetDriveway(bool parking, int slot)
    {
        var g = TruckGeometry.Standard;
        Vector3 Bay(int i) => Depot.LocalBay(i) * Tile - Vector3.UnitY * g.Rear * g.RoadScale;
        var road = new Vector3(WorldScale.LaneOffset, -2*Tile, 0);
        const float facing = -MathF.PI / 2;
        Span<RigBox> parked = stackalloc RigBox[2], moving = stackalloc RigBox[2];
        g.YardBoxes(new(Bay(slot ^ 1), facing, 0, 0, 0), parked);
        int samples = 0;
        for (int i = 0; i <= 500; i++) {
            var pose = Depot.Yard(Bay(slot), facing, road, facing, Tile, i / 500f, parking);
            g.YardBoxes(pose, moving);
            Assert.False(RigBox.Touch(parked, moving), $"Adjacent bay at {i}");
            foreach (var b in moving)
                for (int side = -1; side <= 1; side += 2)
                    for (int j = -20; j <= 20; j++) {
                        var point = b.Centre + b.Left * (side * b.Half.Y) + b.Forward * (j / 20f * b.Half.X);
                        if (Math.Abs(point.Y + 1.5f * Tile) > .025f) continue;
                        samples++;
                        Assert.InRange(Math.Abs(point.X), 0, Tile / 2); // Inside the connection cell.
                    }
        }
        Assert.True(samples > 5);
    }
}
