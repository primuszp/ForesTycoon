using System;
using ImGuiNET;
using OpenTK.Graphics.OpenGL;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using Vec2 = System.Numerics.Vector2;

namespace ForesTycoon.Editor;

/// <summary>Standalone authoring host. Its sandbox runs the same GameWorld adapter as the game.</summary>
internal sealed class EditorWindow : RenderGameWindow
{
    private ImGuiController ui;
    protected override ImGuiController UiController => ui;
    private GameWorld sandbox;
    private EditorWorldPreview preview;
    private StartupWorldLoad startup;
    private readonly RuleEditorView editor;
    private bool open = true;
    internal IEditorProbe Probe { get; init; }
    private readonly string worldFile;
    private readonly string initialScenePath;
    internal EditorWindow(string file, bool visible = true, string worldFile = null, bool explicitProject = false) : base(GameWindowSettings.Default, new NativeWindowSettings
    {
        Title = "ForesTycoon – Világszerkesztő",
        ClientSize = new(1600, 960),
        API = ContextAPI.OpenGL,
        APIVersion = new(3, 3),
        Profile = ContextProfile.Core,
        StartVisible = visible
    })
    { editor = new RuleEditorView(file, explicitProject); initialScenePath = editor.InitialScenePath; this.worldFile = worldFile; if (visible) FitToScreen(); }

    // A laptop screen (e.g. a 1512×982 pt MacBook) cannot hold the 1600×960 window: open inside the work area, and
    // shrink text and spacing a little so the panels and previews keep their room.
    private float uiScale = 1;
    private void FitToScreen()
    {
        if (!WindowDisplay.TryGetWorkArea(out int x, out int y, out int width, out int height)) return;
        if (width <= 40 || height <= 110) return;
        uiScale = Math.Clamp(Math.Min(width / 1800f, height / 1100f), .78f, 1);
        // Placed inside the work area below the menu bar, leaving the title bar and the Dock clear.
        ClientSize = new(Math.Min(1600, width - 40), Math.Min(960, height - 110));
        ClientLocation = new(x + (width - ClientSize.X) / 2, y + 32);
    }

    protected override void LoadScene()
    {
        VSync = VSyncMode.On;
        // The editor opens the scene the game starts from, missions and rules included.
        startup = new(initialScenePath, worldFile, SaveRuntimePolicy.MigrateForeign, rendering: false);
        float pixelsPerPoint = (float)FramebufferSize.X / Math.Max(1, ClientSize.X);
        ui = new ImGuiController(ImGuiController.Authoring.Scaled(uiScale), rasterScale: MathF.Round(pixelsPerPoint));
        EditorStyle.Apply(); if (uiScale < 1) ImGui.GetStyle().ScaleAllSizes(uiScale);
    }
    protected override void RenderScene(FrameEventArgs args)
    {
        if (sandbox == null)
        {
            if (startup.TryTake(out sandbox)) {
                if (worldFile != null) editor.UseWorldFile(sandbox, worldFile);
                Probe?.Opened(ProbeFrame(1));
            }
            else
            {
                ui.Update(ClientSize.X, ClientSize.Y, FramebufferSize.X, FramebufferSize.Y, Vec2.One, (float)Math.Max(.001, args.Time));
                ImGui.Begin("Pálya előkészítése"); ImGui.TextUnformatted("A tesztvilág szakaszosan épül fel…"); ImGui.End();
                GL.Clear(ClearBufferMask.ColorBufferBit); ui.Render(); return;
            }
        }
        sandbox.WithSpecies(() => { editor.AdvanceSandbox(sandbox, args.Time); return 0; });
        Vec2 scale = new((float)FramebufferSize.X / Math.Max(1, ClientSize.X), (float)FramebufferSize.Y / Math.Max(1, ClientSize.Y));
        ui.Update(ClientSize.X, ClientSize.Y, FramebufferSize.X, FramebufferSize.Y, scale, (float)Math.Max(0.001, args.Time));
        if (editor.ShowWorldPreview) {
            preview ??= new EditorWorldPreview();
            bool ready = sandbox.WithSpecies(() => preview.Draw(sandbox, editor.Simulation.Clock, FramebufferSize, scale.X, args.Time, IsFocused || Probe?.KeepsSound == true));
            if (ready && Probe?.Preview(ProbeFrame(scale.X)) == true) Close();
            if (!ready) ClearEditorFrame();
            editor.DrawPreviewControls(sandbox, preview, ready);
        } else {
            preview?.Dispose(); preview = null;
            ImGui.SetNextWindowPos(Vec2.Zero);
            ImGui.SetNextWindowSize(new Vec2(ClientSize.X, ClientSize.Y));
            sandbox.WithSpecies(() => { editor.Draw(sandbox, ref open, true); return 0; });
            ClearEditorFrame();
        }
        ui.Render();
        if (Probe?.Frame(ProbeFrame(scale.X)) == true) Close();
        SwapBuffers(); if (!open) Close();
    }
    private EditorProbeFrame ProbeFrame(float pixelScale) => new(sandbox, editor, preview, initialScenePath, FramebufferSize, pixelScale);
    private void ClearEditorFrame()
    {
        GL.Viewport(0, 0, FramebufferSize.X, FramebufferSize.Y);
        GL.ClearColor(.08f, .1f, .12f, 1); GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
    }
    protected override void UnloadScene()
    {
        editor?.StopBackgroundOperations(sandbox);
        startup?.Dispose(); startup = null;
        preview?.Dispose(); preview = null;
        ui?.Dispose(); sandbox?.Dispose(); ui = null; sandbox = null;
    }
}
