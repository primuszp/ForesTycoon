using ForesTycoon.Engine;
using ForesTycoon.Rendering;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    /// <summary>The camera's view of the world, built the same way for the game window and the editor's preview.</summary>
    internal static class WorldView
    {
        /// <param name="pixelCentred">The game window lines world units up with pixel centres; the editor's preview spans its whole picture.</param>
        internal static Matrix4 Projection(IsometricCamera camera, float width, float height, bool pixelCentred)
        {
            float left = (float)camera.ScreenX, bottom = (float)camera.ScreenY, zoom = camera.Zoom;
            if (!pixelCentred) return Matrix4.CreateOrthographicOffCenter(left, left + width / zoom, bottom, bottom + height / zoom, -1000, 1000);
            float wc = (width - 1) / zoom, hc = (height - 1) / zoom, pc = .5f / zoom;
            return Matrix4.CreateOrthographicOffCenter((float)(camera.ScreenX - pc), (float)(camera.ScreenX + wc + pc),
                (float)(camera.ScreenY - pc), (float)(camera.ScreenY + hc + pc), -1000, 1000);
        }

        internal static RenderContext Context(double totalSeconds, float deltaSeconds, ulong frame, FixedStepClock clock, IsometricCamera camera,
            float width, float height, float pixelsPerWorldUnit, bool showNodeMarker = false, bool showTileHighlight = false, float nodeMarkerRadius = 0) =>
            new(totalSeconds, deltaSeconds, frame, clock.PresentationTimeSeconds, clock.Tick, clock.InterpolationAlpha,
                showNodeMarker, showTileHighlight, nodeMarkerRadius, camera.Tilt, camera.Yaw,
                camera.ScreenX, camera.ScreenY, camera.ScreenX + width / camera.Zoom, camera.ScreenY + height / camera.Zoom,
                pixelsPerWorldUnit, clock.MotionInterpolationAlpha);
    }
}
