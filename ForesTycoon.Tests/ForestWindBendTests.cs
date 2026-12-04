using OpenTK.Mathematics;
namespace ForesTycoon.Tests;

public class ForestWindBendTests
{
    [Fact]
    public void CalmAirDoesNotBend() => Assert.Equal(Vector2.Zero, ForestWindBend.Lean(Vector2.Zero));

    [Fact]
    public void StormLeansFarMoreThanBreeze()
    {
        float breeze = ForestWindBend.Lean(new Vector2(5, 0)).Length, storm = ForestWindBend.Lean(new Vector2(25, 0)).Length;
        Assert.True(storm > breeze * 8, $"{breeze} {storm}");
        Assert.True(storm <= ForestWindBend.MaxLean + 1e-6f);
    }

    [Fact]
    public void LeanFollowsTheWind() => Assert.True(ForestWindBend.Lean(new Vector2(0, -20)).Y < 0);
}
