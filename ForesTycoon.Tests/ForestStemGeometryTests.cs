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
    internal void StumpKeepsTheOriginalBarkAndSharesTheSawnRimWithTheLiftedTree(ForestSpecies species)
    {
        var original = new ForestTree(7, 42, species, .3f, .4f, 1337, 0, 80, new(.48f, 23, 3.8f), new(.01f, .3f, .1f), 1);
        var spec = TreeShapeSpec.From(original, 80, new TreeSite(GapAngle: .6f, GapStrength: .9f), .7f);
        var tree = new HarvestedTree(spec, ForestLod.Near);
        var felled = original.Settle(81);
        var log = new GroundTimber(felled, ForestTree.Volume(felled.Dimensions));
        const float saw = WorldScale.SawHeight;
        var standing = DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads,
            () => tree.Standing(original, Vector3.Zero, 81));
        var lifted = DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads,
            () => tree.Draw(log, Vector3.UnitZ * saw, Vector3.UnitZ, 81, new HarvestedTree.Slash()));
        // The reconstruction path must reproduce the processor's wood without building the crown.
        var rebuilt = DendroTreeGenerator.TrunkForCut(spec, ForestLod.Near);
        Assert.Equal(DendroTreeGenerator.GenerateSeasonal(spec, ForestLod.Near, processing: true).Trunk, rebuilt);
        var stump = tree.Stump(felled, 81);
        var bark = stump.Where(v => (v.Color >> 24) != Terrain.CutWoodCode).ToArray();
        var cap = stump.Where(v => (v.Color >> 24) == Terrain.CutWoodCode).ToArray();
        Assert.NotEmpty(cap);
        Assert.All(stump, v => Assert.True(v.Position.Z <= saw + 1e-6f));
        Assert.All(cap, v => Assert.Equal(saw, v.Position.Z, 5));
        foreach (var vertex in standing.Where(v => v.Position.Z < saw - .00001f))
            Assert.Contains(bark, b => (b.Position - vertex.Position).Length < .00001f && (b.Color | 0xff000000u) == vertex.Color);
        foreach (var vertex in lifted.Where(v => Math.Abs(v.Position.Z - saw) < .000001f && v.Position.Xy.Length > .00001f)) {
            Assert.Contains(cap, c => (c.Position - vertex.Position).Length < .00001f);
            Assert.Contains(bark, b => (b.Position - vertex.Position).Length < .00001f);
        }
        for (int i = 0; i < stump.Length; i += 3) {
            var normal = Vector3.Cross(stump[i + 1].Position - stump[i].Position, stump[i + 2].Position - stump[i].Position);
            Assert.True(normal.LengthSquared > 0);
            if ((stump[i].Color >> 24) == Terrain.CutWoodCode) Assert.True(normal.Z > 0);
        }
    }
}
