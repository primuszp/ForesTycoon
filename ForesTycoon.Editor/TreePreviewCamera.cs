using System;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;

namespace ForesTycoon.Editor;

/// <summary>Orbit, pan, zoom and reset for the last drawn preview surface.</summary>
internal sealed class TreePreviewCamera(TreePreviewUiState state)
{
    internal Vec2 PanPerPixel { get; set; }
    internal void HandleInput()
    {
        bool hovered = ImGui.IsItemHovered(), active = ImGui.IsItemActive();
        var io = ImGui.GetIO();
        bool panning = active && (ImGui.IsMouseDragging(ImGuiMouseButton.Right, 0) || ImGui.IsMouseDragging(ImGuiMouseButton.Middle, 0)
            || (io.KeyShift && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0)));
        if (panning)
        {
            state.Pan += new Vec2(-io.MouseDelta.X * PanPerPixel.X, io.MouseDelta.Y * PanPerPixel.Y);
            state.Pan = Vec2.Clamp(state.Pan, new Vec2(-3), new Vec2(3));
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
        }
        else if (active && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0))
        {
            state.Yaw -= io.MouseDelta.X * .01f; state.Pitch = Math.Clamp(state.Pitch + io.MouseDelta.Y * .006f, -.15f, 1.45f);
        }
        // Smooth, proportional zoom so a trackpad and a wheel feel alike.
        if (hovered && io.MouseWheel != 0) state.Zoom = Math.Clamp(state.Zoom * MathF.Exp(io.MouseWheel * .12f), .3f, 30);
        if (hovered)
        {
            float turn = io.DeltaTime * 1.6f;
            if (ImGui.IsKeyDown(ImGuiKey.LeftArrow)) state.Yaw += turn;
            if (ImGui.IsKeyDown(ImGuiKey.RightArrow)) state.Yaw -= turn;
            if (ImGui.IsKeyDown(ImGuiKey.UpArrow)) state.Pitch = Math.Clamp(state.Pitch + turn * .6f, -.15f, 1.45f);
            if (ImGui.IsKeyDown(ImGuiKey.DownArrow)) state.Pitch = Math.Clamp(state.Pitch - turn * .6f, -.15f, 1.45f);
        }
        if (hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) { state.Yaw = .6f; state.Pitch = .28f; state.Zoom = 1; state.Pan = Vec2.Zero; }
        if (hovered && !active) ImGui.SetTooltip("Bal húzás: forgatás · jobb/középső vagy Shift+bal húzás: mozgatás · görgő: nagyítás · nyilak: forgatás · dupla kattintás: alaphelyzet");
    }

}
