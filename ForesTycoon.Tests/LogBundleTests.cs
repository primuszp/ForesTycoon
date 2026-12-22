using System.Text.Json;
namespace ForesTycoon.Tests;

public sealed class LogBundleTests
{
    [Theory]
    [InlineData(0f, 1, 1f)]
    [InlineData(.76f, 1, .76f)]
    [InlineData(.4f, 3, .4f)]
    [InlineData(.2f, 7, .2f)]
    public void TrunksAreDrawnAsThickAsTheFelledTrees(float ratio, int count, float size)
    {
        Assert.Equal(size, LogBundle.Size(ratio, out int actual), 3);
        Assert.Equal(count, actual);
        // Trunks of one bundle neither overlap nor leave the place of a nominal log.
        for (int i = 0; i < count; i++) {
            Assert.True(LogBundle.Offset(count, i).Length + size <= 1.01f);
            for (int j = 0; j < i; j++) Assert.True((LogBundle.Offset(count, i) - LogBundle.Offset(count, j)).Length >= 2 * size - .001f);
        }
    }

    [Fact]
    public void ALogPopsUpWithASmallOvershootAndEndsAtItsOwnSize()
    {
        Assert.Equal(0, LogBundle.Pop(0), 3);
        Assert.Equal(1, LogBundle.Pop(1), 3);
        Assert.InRange(Enumerable.Range(0, 100).Max(i => LogBundle.Pop(i / 100f)), 1.05f, 1.2f);
    }

    [Fact]
    public void MixedLotsKeepTheirMeanDiameterThroughTransfersAndSaves()
    {
        var thick = new TimberGrades(new(2, 200, 2 * .5), default, default); var thin = new TimberGrades(default, new(2, 60, 2 * .1), default);
        var load = (thick + thin).Share(1, 4);
        Assert.Equal(.3f, load.Total.MeanDiameter, 3);
        Assert.Equal(.3f, JsonSerializer.Deserialize<TimberGrades>(JsonSerializer.Serialize(load)).Total.MeanDiameter, 3);
        Assert.Equal(0, new TimberLot(3, 100).MeanDiameter);
        Assert.DoesNotContain("Girth", JsonSerializer.Serialize(new TimberLot(3, 100)));
    }

    [Fact]
    public void ThickTreesChooseThickLoggedPilesWithinTheirGround()
    {
        string Shape(float d, int seed) => ForestMachineRenderer.PileShapes[ForestMachineRenderer.PileShape(d, seed, out _)].File;
        Assert.All(Enumerable.Range(0, 20), seed => Assert.Contains(Shape(.55f, seed), new[] { "logs_006.glb", "logs_007.glb", "logs_008.glb" }));
        Assert.All(Enumerable.Range(0, 20), seed => Assert.DoesNotContain(Shape(.25f, seed), new[] { "logs_006.glb", "logs_007.glb" }));
        for (float d = .08f; d < 1; d += .05f) {
            int shape = ForestMachineRenderer.PileShape(d, 3, out float across);
            Assert.True(across * ForestMachineRenderer.PileShapes[shape].Width <= 3.11f);
        }
    }
}
