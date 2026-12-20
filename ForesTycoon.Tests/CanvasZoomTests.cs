using System.Numerics;

namespace ForesTycoon.Tests;

public sealed class CanvasZoomTests
{
    [Fact]
    public void ZoomingKeepsThePointUnderTheMouseInPlace()
    {
        Vector2 origin = new(100, 50), pan = new(20, -10), mouse = new(400, 300); float zoom = .8f;
        Vector2 world = (mouse - origin - pan) / zoom;
        var (p, z) = CanvasZoom.Wheel(mouse, origin, pan, zoom, 2, .15f, 1.8f);
        Assert.Equal(.96f, z, 5); Assert.Equal(mouse.X, (origin + p + world * z).X, 3); Assert.Equal(mouse.Y, (origin + p + world * z).Y, 3);
    }

    [Fact]
    public void ZoomStopsAtItsLimits()
    {
        Assert.Equal(1.8f, CanvasZoom.Wheel(Vector2.Zero, Vector2.Zero, Vector2.Zero, 1.7f, 5, .15f, 1.8f).Zoom);
        Assert.Equal(.3f, CanvasZoom.Wheel(Vector2.Zero, Vector2.Zero, Vector2.Zero, .31f, -5, .3f, 1.8f).Zoom);
    }
}
