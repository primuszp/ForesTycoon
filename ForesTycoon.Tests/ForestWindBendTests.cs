using OpenTK.Mathematics;
namespace ForesTycoon.Tests;

public class ForestWindBendTests
{
    [Fact]
    public void CalmAirDoesNotBend() => Assert.Equal(Vector2.Zero, ForestWindBend.Lean(Vector2.Zero));

    [Fact]
    public void StormLeansFarMoreThanBreeze()
    {
        // weather.Wind is the visual wind: a storm reaches about 7, a breeze about 1.5.
        float breeze = ForestWindBend.Lean(new Vector2(1.5f, 0)).Length, storm = ForestWindBend.Lean(new Vector2(7, 0)).Length;
        Assert.True(storm >= .05f * 7 / 9, $"storm lean {storm} below the previous linear sway");
        Assert.True(storm > breeze * 8, $"{breeze} {storm}");
        Assert.True(storm <= ForestWindBend.MaxLean + 1e-6f);
    }

    [Fact]
    public void LeanFollowsTheWind() => Assert.True(ForestWindBend.Lean(new Vector2(0, -20)).Y < 0);
}
