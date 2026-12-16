using OpenTK.Mathematics;
using System.Drawing;

namespace ForesTycoon.Tests;

/// <summary>The models the game builds from code are closed: no camera angle looks into them.</summary>
[Collection("Primitive geometry capture")]
public sealed class SolidModelTests
{
    private static readonly Color Paint = Color.FromArgb(120, 90, 60);

    // Closed means every edge of every real triangle is shared by an even number of triangles.
    private static void AssertClosed(Action draw)
    {
        var mesh = DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads, draw);
        Assert.NotEmpty(mesh);
        static (int, int, int) Key(Vector3 p) => ((int)MathF.Round(p.X * 1e4f), (int)MathF.Round(p.Y * 1e4f), (int)MathF.Round(p.Z * 1e4f));
        var edges = new Dictionary<((int, int, int), (int, int, int)), int>();
        for (int i = 0; i + 2 < mesh.Length; i += 3) {
            var a = mesh[i].Position; var b = mesh[i + 1].Position; var c = mesh[i + 2].Position;
            if (Vector3.Cross(b - a, c - a).Length < 1e-9f) continue;
            foreach (var (p, q) in new[] { (a, b), (b, c), (c, a) }) {
                var (kp, kq) = (Key(p), Key(q));
                var edge = kp.CompareTo(kq) < 0 ? (kp, kq) : (kq, kp);
                edges[edge] = edges.GetValueOrDefault(edge) + 1;
            }
        }
        Assert.All(edges, e => Assert.True(e.Value % 2 == 0, $"open edge {e.Key.Item1} – {e.Key.Item2}"));
    }

    [Fact]
    public void BoxesRoofsCylindersAndWheelsAreClosed()
    {
        var frame = Matrix4.CreateRotationZ(.4f) * Matrix4.CreateTranslation(3, -2, 1);
        AssertClosed(() => VehicleCargoGeometry.Box(frame, new(-.3f, -.1f, .2f), new(.4f, .2f, .5f), Paint));
        AssertClosed(() => VehicleCargoGeometry.Gable(frame, new(-.3f, -.1f, .5f), new(.4f, .2f, .7f), Paint));
        AssertClosed(() => VehicleCargoGeometry.Cylinder(frame, new(0, 0, .1f), .05f, .2f, Paint));
        // A railway wheel lies on its side: both of its faces must be there.
        AssertClosed(() => VehicleCargoGeometry.Cylinder(Matrix4.CreateRotationX(MathF.PI / 2) * frame, Vector3.Zero, .052f, .053f, Paint));
        AssertClosed(() => ForestMachineRenderer.RoundLogLike(frame, new(0, -.1f, .3f), new(0, .1f, .3f), .3f, Paint));
        AssertClosed(() => ForestMachineRenderer.RoundLog(frame, new(-.5f, 0, .2f), new(.5f, 0, .2f), .03f, 4));
    }
}
