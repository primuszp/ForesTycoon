using System;
using OpenTK.Mathematics;

namespace ForesTycoon.Tests;

public class WildlifeGaitTests
{
    [Trait("Category", "Slow")]
    [Fact]
    public void LegsKeepSteppingWhileADeerTurnsInPlaceAtAnObstacle()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        var map = world.Map;
        // A deer at the edge of tile A, facing tile B, which it may not enter; its target lies in tile C beside A.
        int a = 5 * 16 + 5, b = a + 1, c = a + 16;
        Assert.True(map.TryGetWildlifeDestination(a, out var centreA));
        Assert.True(map.TryGetWildlifeDestination(b, out var centreB));
        Assert.True(map.TryGetWildlifeDestination(c, out var centreC));
        var ahead = (centreB - centreA).Xy;
        var wildlife = new WildlifeSystem { FenceBlocks = (tile, _, _) => tile == b };
        wildlife.Update(0, map, world.Forest, world.Environment);
        var deer = new WildlifeSystem.Deer {
            TileId = a, TargetTile = c, Position = centreA + new Vector3(ahead * .5f - ahead.Normalized() * .005f), Target = centreC,
            Yaw = MathF.Atan2(ahead.Y, ahead.X), MovementSpeed = WildlifeSystem.WalkingSpeed, Blend = 1, GaitResponse = 4,
            TurnRadius = WildlifeSystem.TurningRadius, BlockedTurnSpeed = 2, ArrivalRadius = .1f, StepSeconds = 1d / 30, Seed = 42 };

        float yaw = deer.Yaw; double walk = deer.WalkTime;
        wildlife.Advance(deer);

        Assert.Equal(0, deer.DistanceMoved);   // blocked: it turns where it stands
        Assert.NotEqual(yaw, deer.Yaw);
        Assert.True(deer.WalkTime > walk, "The walk cycle froze mid-stride while the deer turned in place.");
    }
}
