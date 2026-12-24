using Xunit;

namespace ForesTycoon.Tests;

public class GameVersionTests
{
    [Fact]
    public void TheVersionIsThreeNumbersWithoutTheCommit() =>
        Assert.Matches(@"^\d+\.\d+\.\d+$", GameVersion.Text);
}
