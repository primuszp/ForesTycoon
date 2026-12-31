using OpenTK.Mathematics;
using ForesTycoon.Models;

namespace ForesTycoon.Tests;

/// <summary>The models of tools/cad/build_models.py as the game places them.</summary>
[Collection("Primitive geometry capture")]
public sealed class OwnModelTests
{
    public static TheoryData<string> Models()
    {
        var data = new TheoryData<string>();
        // The people wear clothes over nothing: hems and cuffs are open edges that face the ground or the skin.
        foreach (string file in Directory.GetFiles(Path.GetDirectoryName(ModelParts.PathOf("x"))!, "*.glb").Where(f => !Path.GetFileName(f).StartsWith("man-"))) data.Add(Path.GetFileNameWithoutExtension(file));
        return data;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ServiceTyresStayRoundAndOnTheGroundAsTheLoadedBodySettles(bool fire)
    {
        const float metre = WorldScale.MetresToWorld;
        ServiceCar car = fire ? new FireTruck { Water = 8 } : new Forester();
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        Assert.True(map.TryGetTileCenter(100, out var centre));
        var axle = car.RearAxle(centre, Vector3.UnitX);
        car.Ride = new(car.Profile, axle.Axle, axle.Yaw);
        car.Ride.UpdateSuspension(map, axle, 1d / 30, car.EmptyMass, car.Mass, null, 0);
        var (body, pose) = RigVisualPose.ServiceFrames(car, centre, Vector3.UnitX, (_, _) => 0);
        Assert.Equal(centre.X, body.Row3.X, 4);
        if (fire) Assert.True(body.Row3.Z < 0);
        string name = fire ? "fire-truck" : "forester-car";
        var scale = Matrix4.CreateScale(metre);
        foreach (double travel in new[] { 0, .47, 1.2 }) {
            var mesh = DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads,
                () => RigRenderer.ServiceWheels(name, scale, car, pose, travel));
            Assert.NotEmpty(mesh);
            Assert.InRange(mesh.Min(p => p.Position.Z), -.002f, .002f);
            Assert.InRange(Math.Abs(mesh.Max(p => p.Position.Z) - 2 * car.Profile.Axles[0].Radius * metre), 0, .002);
        }
    }

    [Theory]
    [MemberData(nameof(Models))]
    public void EveryModelIsClosedSoNoCameraLooksIntoIt(string model)
    {
        var mesh = DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads, () => ModelParts.Put(Matrix4.Identity, model));
        static (int, int, int) Key(Vector3 p) => ((int)MathF.Round(p.X * 2e4f), (int)MathF.Round(p.Y * 2e4f), (int)MathF.Round(p.Z * 2e4f));
        var edges = new Dictionary<((int, int, int), (int, int, int)), int>();
        for (int i = 0; i < mesh.Length; i += 3)
            for (int k = 0; k < 3; k++)
            {
                var (p, q) = (Key(mesh[i + k].Position), Key(mesh[i + (k + 1) % 3].Position));
                if (p == q) continue;
                var edge = p.CompareTo(q) < 0 ? (p, q) : (q, p);
                edges[edge] = edges.GetValueOrDefault(edge) + 1;
            }
        Assert.NotEmpty(edges);
        Assert.All(edges, e => Assert.True(e.Value % 2 == 0, $"open edge {e.Key.Item1} – {e.Key.Item2}"));
    }

    [Theory]
    [InlineData("Models/rail-engine.glb", 1f)]
    [InlineData("Models/rail-wagon.glb", 1f)]
    [InlineData("Licensed/locomotive_002.glb", RailwayRenderer.BoughtScale)]
    [InlineData("Licensed/train_platform_003.glb", RailwayRenderer.BoughtScale)]
    public void WheelsRollOnTheRailUnderBogiesThatFollowTheCurve(string file, float scale)
    {
        string path = ContentFiles.Find("Assets/" + file);
        if (!File.Exists(path)) return; // the bought models are not in the repository
        var shape = Matrix4.CreateRotationX(MathF.PI / 2) * Matrix4.CreateScale(scale);
        using var car = new RailCar(path, shape);
        Assert.Equal(4, car.Gears.Count(g => g.Rolls));
        Assert.Equal(2, car.Gears.Count(g => !g.Rolls && g.Bogie >= 0));

        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        using var terrain = new Terrain(map, deferGeometry: true);
        var track = new RailwayTrack(terrain, [104, 120, 136, 152, 153, 154, 155]);
        float stretch = scale == 1 ? 1 : RailwayRenderer.BoughtStretch;
        // Centre the wagon on the bend for each consist length.
        var pose = track.Train(scale == 1 ? 3.3 : 3.65, stretch).Wagon;
        Assert.Equal(stretch, pose.Stretch);
        Assert.True(Vector3.Dot(pose.Front.Row0.Xyz.Normalized(), pose.Rear.Row0.Xyz.Normalized()) < .999f, "the bogies turn apart on the curve");
        Assert.True(Vector3.Dot(pose.Front.Row0.Xyz.Normalized(), pose.Body.Row0.Xyz.Normalized()) < .9999f, "a bogie turns under its body");
        float step = .006f * DioramaScale.RailUnit;
        var before = Pose(pose with { Distance = 0 });
        var after = Pose(pose with { Distance = step });
        for (int n = 0; n < car.Gears.Length; n++)
        {
            var gear = car.Gears[n];
            if (!gear.Rolls) { Assert.Equal(before[n], after[n]); continue; }
            var origin = car.Model.Nodes[n].Translation;
            // The tread's lowest point runs back under the axle exactly as fast as the car runs forward: the wheel does not slip.
            var foot = new Vector3(gear.Axle.X, 0, 0) - origin;
            var axle = gear.Axle - origin;
            var bogie = gear.Bogie == 0 ? pose.Front : pose.Rear;
            var moved = Vector3.TransformPosition(foot, after[n]) - Vector3.TransformPosition(foot, before[n]);
            Assert.InRange(Vector3.Dot(moved, bogie.Row0.Xyz.Normalized()), -step * 1.05f, -step * .95f);
            Assert.True((Vector3.TransformPosition(axle, after[n]) - Vector3.TransformPosition(axle, before[n])).Length < 1e-3f);
            Assert.Equal(bogie.Row3.Z, Vector3.TransformPosition(foot, before[n]).Z, 2);
        }

        Matrix4[] Pose(RailwayTrack.CarPose at)
        {
            var world = new Matrix4[car.Gears.Length];
            RailCar.Place(car.Model, car.Gears, shape, [.22f, -.22f], at, world);
            return world;
        }
    }
}
