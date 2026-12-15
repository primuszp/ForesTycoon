using System;
using System.Collections.Generic;
using System.Diagnostics;
using ImGuiNET;
using OpenTK.Mathematics;

namespace ForesTycoon.Editor;

/// <summary>Presents the running editor sandbox through the game's scene and sound pipeline.</summary>
internal sealed class EditorWorldPreview : IDisposable
{
    private readonly IsometricCamera camera = new();
    private readonly DioramaPostProcess diorama = new();
    private readonly WorldScenePresenter presenter = new();
    private TerrainMap map;
    private IEnumerator<int> preparation;
    private Vector2i viewport;
    private ulong frameNumber;
    private double elapsed;
    internal int ActiveVoices => presenter.Audio.ActiveVoices;
    internal bool MachineAudioAvailable => presenter.Audio.MachineAudioAvailable;
    internal WorldPresentationFrame Frame => presenter.Frame;
    internal bool Muted { get => presenter.Audio.Muted; set => presenter.Audio.Muted = value; }

    internal bool Draw(GameWorld world, FixedStepClock clock, Vector2i size, float dpi, double dt, bool focused)
    {
        if (size.X <= 0 || size.Y <= 0) { presenter.Audio.Update(null, dt, false); return false; }
        bool mapChanged = map != world.Map;
        if (mapChanged) {
            preparation?.Dispose();
            map = world.Map;
            viewport = default;
            preparation = null;
        }
        if (viewport != size) {
            viewport = size;
            world.GetWorldBounds(out var min, out var max);
            min.Z = Math.Min(min.Z, Terrain.PlinthBase);
            max.Z += 6;
            new IsometricView(camera.Tilt, camera.Yaw).ProjectBounds(min, max, out var low, out var high);
            camera.Zoom = Math.Min(.86f * size.X / Math.Max(1, high.X - low.X), .78f * size.Y / Math.Max(1, high.Y - low.Y));
            camera.TargetZoom = camera.Zoom;
            camera.ScreenX = (low.X + high.X - size.X / camera.Zoom) * .5;
            camera.ScreenY = (low.Y + high.Y - size.Y / camera.Zoom) * .5;
        }
        if (!mapChanged && preparation == null) Navigate(size, dpi, (float)dt);
        elapsed += dt;
        float left = (float)camera.ScreenX, bottom = (float)camera.ScreenY;
        float right = left + size.X / camera.Zoom, top = bottom + size.Y / camera.Zoom;
        var view = new RenderContext(elapsed, (float)dt, ++frameNumber, clock.PresentationTimeSeconds, clock.Tick,
            clock.InterpolationAlpha, false, false, 0, camera.Tilt, camera.Yaw, left, bottom, right, top,
            camera.Zoom, clock.MotionInterpolationAlpha);
        if (mapChanged)
            preparation = world.PrepareScenePresentation(view).GetEnumerator();
        if (preparation != null) {
            long started = Stopwatch.GetTimestamp();
            do {
                if (preparation.MoveNext()) continue;
                preparation.Dispose(); preparation = null;
                break;
            } while (Stopwatch.GetElapsedTime(started).TotalMilliseconds < 4);
            if (preparation != null) { presenter.Audio.Update(null, dt, false); return false; }
        }
        var orientation = camera.CreateViewMatrix();
        RenderDevice.InitializeFrameState();
        RenderDevice.SetViewport(size.X, size.Y);
        RenderDevice.SetCamera(orientation * Matrix4.CreateOrthographicOffCenter(left, right, bottom, top, -1000, 1000));
        var sky = new Vector3(44, 53, 64) / 255 * Daylight.Current.SkyTint;
        presenter.Present(world, view, orientation, new(diorama, size.X, size.Y, dpi, new Vector4(sky, 1)),
            clock.IsPaused, focused, dt);
        return true;
    }

    internal void FocusOnPickup(Vector3 point, float zoom)
    {
        ProcessorPickupProbe.SetInspectionAngle(camera);
        var p = Vector3.TransformPosition(point, camera.CreateViewMatrix());
        camera.Zoom = camera.TargetZoom = zoom;
        camera.ScreenX = p.X - viewport.X / (2.0 * zoom);
        camera.ScreenY = p.Y - viewport.Y / (2.0 * zoom);
    }

    private void Navigate(Vector2i size, float dpi, float dt)
    {
        var io = ImGui.GetIO();
        if (io.WantCaptureMouse) return;
        double anchorX = camera.ScreenX + io.MousePos.X * dpi / camera.Zoom;
        double anchorY = camera.ScreenY + (size.Y - io.MousePos.Y * dpi) / camera.Zoom;
        if (io.MouseWheel != 0) camera.ZoomBy(MathF.Pow(1.15f, io.MouseWheel));
        camera.Update(dt, anchorX, anchorY);
        if (ImGui.IsMouseDragging(ImGuiMouseButton.Middle)) {
            camera.ScreenX -= io.MouseDelta.X * dpi / camera.Zoom;
            camera.ScreenY += io.MouseDelta.Y * dpi / camera.Zoom;
        }
    }

    public void Dispose() { preparation?.Dispose(); presenter.Dispose(); diorama.Dispose(); }
}
