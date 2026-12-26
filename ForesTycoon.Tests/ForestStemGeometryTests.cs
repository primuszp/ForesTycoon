using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace ForesTycoon.Tests;

[Collection("Primitive geometry capture")]
public class ForestStemGeometryTests
{
    [Theory]
    [InlineData(ForestSpecies.Spruce)]
    [InlineData(ForestSpecies.Oak)]
    internal void RollersCarryTheStandingMeshAndStripItOnlyAsItPassesTheHead(ForestSpecies species)
    {
        var size = new ForestTreeDimensions(.45f, 23, 3.8f);
        var original = new ForestTree(7, 42, species, .3f, .4f, 1337, 0, 80.5, size, default, 1);
        var spec = TreeShapeSpec.From(original, 80.5, TreeSite.Open, .7f);
        var tree = new HarvestedTree(spec, ForestLod.Near);
        var slash = new HarvestedTree.Slash();
        var log = new GroundTimber(original, ForestTree.Volume(size));
        var standing = DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads,
            () => tree.Standing(original, Vector3.Zero, 80.5));
        var top = standing.MaxBy(v => v.Position.Z).Position;
        var grip = new Vector3(tree.Centre.X, tree.Centre.Y, ProcessorStem.GripHeight);
        Assert.True(tree.Radius > 0);
        TimberHandlingPose held = default;
        var lifted = DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads,
            () => held = tree.Draw(log, Vector3.UnitZ * WorldScale.SawHeight, Vector3.UnitZ, 80.5, slash));
        Assert.InRange((held.Contact - grip).Length, 0, .00001f);
        Assert.Contains(lifted, v => (v.Position - top).Length < .00001f);
        Assert.All(lifted, v => Assert.True(v.Position.Z >= WorldScale.SawHeight - .00001f));
        var down = DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads,
            () => tree.Draw(log, Vector3.Zero, Vector3.UnitX, 80.5, slash));
        Assert.Equal(top.Z - WorldScale.SawHeight, down.Max(v => v.Position.X), .00001f);
        // Both models have a merchantable bole here. High in the crown the live
        // mesh can end in a fork, with just the branch tips left at the knives.
        var piece = DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads,
            () => tree.Draw(log with { Volume = log.Volume - 6.25f * log.VolumePerMetre }, Vector3.Zero, Vector3.UnitX, 80.5, slash));
        Assert.Equal(1.25f, -piece.Min(v => v.Position.X) / WorldScale.MetresToWorld, .0001f);
        var fed = DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads,
            () => tree.Draw(log with { Volume = log.Volume * .12f }, Vector3.Zero, Vector3.UnitX, 80.5, slash));
        Assert.True(fed.Length < down.Length);
        int fallen = slash.Count;
        Assert.True(fallen > 0);
        DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads,
            () => tree.Draw(log with { Volume = log.Volume * .12f }, Vector3.Zero, Vector3.UnitX, 80.5, slash));
        Assert.Equal(fallen, slash.Count);
        slash.Begin(91);
        Assert.Equal(0, slash.Count);
        Assert.Equal(down.Max(v => v.Position.X) - tree.Travel, fed.Max(v => v.Position.X), .00001f);
        Assert.True(fed.Min(v => v.Position.X) >= -5 * WorldScale.MetresToWorld);
    }

    [Theory]
    [InlineData(ForestSpecies.Spruce)]
    [InlineData(ForestSpecies.Birch)]
    [InlineData(ForestSpecies.Oak)]
    [InlineData(ForestSpecies.Beech)]
    internal void CutRimMatchesBoleTaperAndSharesEdgesWithTheBark(ForestSpecies species)
    {
        foreach (float scale in new[] { 0.03f, 0.2f, 1f, 1.8f })
        {
            var stand = new ForestStand(species, 20, 0.5f, 1);
            var tree = new TreeInstance(stand, 42, 2, 3, 4, scale, 0.7f, 0, 1, 1, 2);
            var model = TreeModel.For(species);
            var profile = new ForestTrunkProfile(model.TrunkHeight * scale, model.TrunkRadius * scale);
            var vertices = DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads, () => Terrain.DrawStump(tree, 0));
            var barkRim = new HashSet<Vector3>();
            var cutRim = new HashSet<Vector3>();
            for (int i = 0; i < vertices.Length; i += 3)
            {
                Vector3 face = Vector3.Cross(vertices[i + 1].Position - vertices[i].Position,
                    vertices[i + 2].Position - vertices[i].Position);
                Assert.True(float.IsFinite(face.LengthSquared));
                Assert.True(face.LengthSquared > 0);
            }
            foreach (var vertex in vertices)
            {
                Vector3 p = vertex.Position;
                if (p.Z < tree.BaseZ) continue;
                float radius = new Vector2(p.X - tree.X, p.Y - tree.Y).Length;
                if (radius < 0.000001f) continue; // Fan center.
                Assert.Equal(profile.RadiusAt(p.Z - tree.BaseZ), radius, 5);
                if ((vertex.Color >> 24) == Terrain.CutWoodCode) cutRim.Add(p);
                else barkRim.Add(p);
            }
            Assert.Equal(6, cutRim.Count);
            Assert.True(barkRim.SetEquals(cutRim));
            Assert.True(profile.RadiusAt(profile.CutHeight) < profile.BottomRadius);
        }
    }
}
