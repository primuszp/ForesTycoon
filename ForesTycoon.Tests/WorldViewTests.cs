using OpenTK.Mathematics;

namespace ForesTycoon.Tests;

// The game and the editor build the same view; each keeps the picture it had.
public class WorldViewTests
{
    private static IsometricCamera Camera(float zoom) => new() { Zoom = zoom, ScreenX = 10, ScreenY = 20 };

    [Fact]
    public void TheGameProjectionKeepsItsHalfPixelAlignment()
    {
        float zoom = 8, pc = .5f / zoom;
        Assert.Equal(Matrix4.CreateOrthographicOffCenter(10 - pc, 10 + 1279 / zoom + pc, 20 - pc, 20 + 719 / zoom + pc, -1000, 1000),
            WorldView.Projection(Camera(zoom), 1280, 720, pixelCentred: true));
    }

    [Fact]
    public void TheEditorProjectionCoversTheWholePreview() =>
        Assert.Equal(Matrix4.CreateOrthographicOffCenter(10, 10 + 800 / 4f, 20, 20 + 600 / 4f, -1000, 1000),
            WorldView.Projection(Camera(4), 800, 600, pixelCentred: false));

    [Fact]
    public void TheContextSpansTheVisibleWorld()
    {
        var camera = Camera(4);
        var context = WorldView.Context(1, .016f, 7, new FixedStepClock(), camera, 800, 600, pixelsPerWorldUnit: 6, showTileHighlight: true);
        Assert.Equal((10d, 20d, 210d, 170d), (context.ViewMinX, context.ViewMinY, context.ViewMaxX, context.ViewMaxY));
        Assert.Equal((camera.Tilt, camera.Yaw, 6f, 7ul), (context.CameraTilt, context.CameraYaw, context.PixelsPerWorldUnit, context.FrameIndex));
        Assert.True(context.ShowTileHighlight);
        Assert.False(context.ShowNodeMarker);
    }
}
