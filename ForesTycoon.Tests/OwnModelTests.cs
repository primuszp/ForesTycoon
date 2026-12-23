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
        foreach (string file in Directory.GetFiles(Path.GetDirectoryName(ModelParts.PathOf("x"))!, "*.glb")) data.Add(Path.GetFileNameWithoutExtension(file));
        return data;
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
    [InlineData("Licensed/locomotive_002.glb", .0517f)]
    [InlineData("Licensed/train_platform_003.glb", .0517f)]
    public void WheelsRollOnTheRailUnderBogiesThatFollowTheCurve(string file, float scale)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Assets", file);
        if (!File.Exists(path)) return; // the bought models are not in the repository
        var shape = Matrix4.CreateRotationX(MathF.PI / 2) * Matrix4.CreateScale(scale);
        using var car = new RailCar(path, shape);
        Assert.Equal(4, car.Gears.Count(g => g.Rolls));
        Assert.Equal(2, car.Gears.Count(g => !g.Rolls && g.Bogie >= 0));

        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        using var terrain = new Terrain(map, deferGeometry: true);
        var track = new RailwayTrack(terrain, [136, 152, 153]);
        var pose = track.Train(1).Wagon;
        Assert.True(Vector3.Dot(pose.Front.Row0.Xyz.Normalized(), pose.Rear.Row0.Xyz.Normalized()) < .999f, "the bogies turn apart on the curve");
        Assert.True(Vector3.Dot(pose.Front.Row0.Xyz.Normalized(), pose.Body.Row0.Xyz.Normalized()) < .9999f, "a bogie turns under its body");
        float tile = terrain.TileWidth, step = .006f * tile;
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
