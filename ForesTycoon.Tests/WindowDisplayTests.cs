namespace ForesTycoon.Tests;

public class WindowDisplayTests
{
    [Fact]
    public void WindowConstructionRequiresAConnectedMonitor()
    {
        Assert.Equal(0, WindowDisplay.SelectMonitor([], 17));
        Assert.Equal(0, WindowDisplay.SelectMonitor([0], 0));
        Assert.Equal(23, WindowDisplay.SelectMonitor([0, 23, 31], 0));
        Assert.Equal(23, WindowDisplay.SelectMonitor([23, 31], 17));
        Assert.Equal(31, WindowDisplay.SelectMonitor([23, 31], 31));
    }
}
