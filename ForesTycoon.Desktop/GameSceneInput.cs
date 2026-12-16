using System;
using OpenTK.Windowing.GraphicsLibraryFramework;

namespace ForesTycoon;

/// <summary>Owns scene gestures between pointer down and up. Coordinates are logical window pixels.</summary>
internal sealed class GameSceneInput(IsometricCamera camera, Action<int, int> hover, Action<int, int> beginPivot,
    Action clearPivot, Action clearHover, Action<float, int, int> rotate)
{
    internal MouseButton? Button { get; private set; }
    internal bool Captured { get; private set; }
    private int lastX, lastY, pressX, pressY;
    private double panX, panY;

    internal void Reset(WorldInteractionController interaction)
    {
        Button = null;
        Captured = false;
        interaction?.CancelGesture();
        clearPivot();
    }

    internal void Down(WorldInteractionController interaction, MouseButton button, int x, int y, int height, bool captured)
    {
        if (button == MouseButton.Left) Captured = captured;
        if (captured || Button != null) return;
        Button = button;
        lastX = x; lastY = y;
        pressX = x; pressY = y;
        hover(x, y);
        if (button == MouseButton.Right) {
            clearPivot();
            panX = camera.ScreenX + x / camera.Zoom;
            panY = camera.ScreenY + (height - y) / camera.Zoom;
        }
        if (button == MouseButton.Left) {
            if (interaction.ActiveTool == TerrainEditTool.Inspect) beginPivot(x, y);
            interaction.BeginPrimaryGesture();
        }
    }

    internal void Move(WorldInteractionController interaction, int x, int y, int height, bool captured)
    {
        int dx = x - lastX;
        lastX = x; lastY = y;
        if (captured || Captured) { clearHover(); return; }
        hover(x, y);
        interaction.UpdateGesture();
        if (Button == MouseButton.Left && interaction.ActiveTool == TerrainEditTool.Inspect)
            rotate(camera.TargetYaw + .5f * dx, x, y);
        if (Button == MouseButton.Right) {
            camera.ScreenX = panX - x / camera.Zoom;
            camera.ScreenY = panY - (height - y) / camera.Zoom;
        }
    }

    internal void Up(WorldInteractionController interaction, MouseButton button, int x, int y, bool nodeHovered, bool captured)
    {
        if (button == MouseButton.Left) Captured = false;
        if (Button != button) return;
        Button = null;
        // A right click that did not pan ends a chain of road strokes, as in city builders.
        if (button == MouseButton.Right && Math.Abs(x - pressX) + Math.Abs(y - pressY) <= 4) interaction?.EndChain();
        if (button != MouseButton.Left) return;
        if (interaction.ActiveTool == TerrainEditTool.Compartment) {
            // A stroke started on terrain owns its release, including a release over the HUD.
            if (!captured) { hover(x, y); interaction.UpdateGesture(); }
            interaction.EndPrimaryGesture(nodeHovered);
            return;
        }
        if (captured) { interaction.CancelGesture(); return; }
        if (interaction.ActiveTool == TerrainEditTool.TimberHaul || interaction.IsRoadDragging || interaction.IsForestryDragging) hover(x, y);
        if (!interaction.EndPrimaryGesture(nodeHovered)) rotate(SnapYaw(), x, y);
    }

    private float SnapYaw() => (float)(Math.Round((camera.TargetYaw - 45) / 90.0) * 90 + 45);
    internal void Wheel(float offset) { if (offset != 0) camera.ZoomBy(offset > 0 ? 1.25f : .8f); }

    internal bool CameraKey(Keys key)
    {
        switch (key) {
            case Keys.Left: rotate(SnapYaw() - 90, lastX, lastY); break;
            case Keys.Right: rotate(SnapYaw() + 90, lastX, lastY); break;
            case Keys.Up: camera.StepTilt(-1); break;
            case Keys.Down: camera.StepTilt(1); break;
            default: return false;
        }
        return true;
    }
}
