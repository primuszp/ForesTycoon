using OpenTK.Mathematics;
namespace ForesTycoon.Tests;

public sealed class LandingClearanceTests
{
    // Both sides of a road along either axis: no log of the pile, and none in the grapple, reaches over the road's shoulder.
    [Theory]
    [InlineData(34, 210, 98, 99)]
    [InlineData(34, 210, 98, 97)]
    [InlineData(34, 46, 40, 56)]
    [InlineData(34, 46, 40, 24)]
    public void NoLogReachesOverTheRoadWhileTheLandingIsWorked(int start, int end, int road, int stack)
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        map.BuildRoadTilePath(start, end, RoadPaving.Macadam);
        map.TryGetTileCenter(road, out var middle);
        map.TryGetTileCenter(stack, out var landing);
        var across = (landing.Xy - middle.Xy).Normalized();
        const float k = TimberHandlingPose.Scale, half = 2.5f * k, radius = .2f * k;
        float shoulder = .42f * map.TileWidth, boundary = (landing.Xy - middle.Xy).Length * 1.5f;
        void Clear(Vector3 centre, Vector3 axis, string what)
        {
            for (int side = -1; side <= 1; side += 2) {
                float away = Vector2.Dot((centre + axis * half * side).Xy - middle.Xy, across);
                Assert.True(away - radius > shoulder && away < boundary, $"{what}: {away} from the road's middle");
            }
        }
        var pile = TimberFrames.Stack(map, stack);
        for (int i = 0; i < 126; i++)
            Clear(Vector3.TransformPosition(ForwarderLoading.Slot(i, false) * k, pile), pile.Row0.Xyz, $"log {i}");
        foreach (int logs in new[] { 1, 21, 22, 43, 84, 126 }) {
            var m = new ForestMachine { Kind = ForestMachineKind.Forwarder, State = ForestMachineState.Loading, Path = [stack], Tuning = GameTuning.Default,
                Source = new TimberStack { Tile = stack, Volume = logs * ForwarderLoading.LogVolume, Value = 1 } };
            ForwarderLoading.Step(m, 2.57, (_, _) => throw new Exception());
            Assert.True(m.LogTransferVolume > 0);
            var work = WorkAnimationSample.Capture(m, null);
            var frames = TimberFrames.For(map, m, work);
            for (int i = 0; i <= 100; i++) {
                var pose = TimberHandlingPose.Transfer(work, 0, frames.Front, frames.Trailer, frames.Pile, i * .01f);
                Clear(pose.Contact, pose.Axis, $"swing {logs}/{i}");
            }
        }
    }
}
