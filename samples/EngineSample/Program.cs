using ForesTycoon.Engine;
using ForesTycoon.Platform;
using ForesTycoon.Platform.OpenGl;
using ForesTycoon.Rendering;
using ForesTycoon.Rendering.OpenGl;
using ImGuiNET;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;

// Opens a window, moves a shape with the fixed-step clock and draws a panel over it.
// --smoke-test draws 60 frames in a hidden window and checks a pixel.
bool smoke = args.Contains("--smoke-test");
using var window = new SampleWindow(smoke);
window.Run();
if (smoke && !window.SawShape) { Console.Error.WriteLine("The shape was not drawn."); return 1; }
return 0;

internal sealed class SampleWindow(bool smoke) : PlatformWindow(GameWindowSettings.Default, Host.CreateSettings("Motorminta", new(800, 600), !smoke),
    new(new OpenGlGraphicsBackend(), Host, static () => { }))
{
    private static readonly OpenGlWindowPlatform Host = new();
    private readonly FixedStepClock clock = new();
    private ImGuiController? ui;
    private VertexBuffer? shape;
    private float previous, angle;
    private int frames;
    internal bool SawShape { get; private set; }
    protected override ImGuiController? UiController => ui;

    protected override void LoadScene()
    {
        ui = new ImGuiController(new OpenGlImGuiRenderer());
        shape = new VertexBuffer(PrimitiveTopology.Triangles);
        shape.SetData([new(new(-.6f, -.5f, 0), Vector3.UnitZ, 0xff3c78d8), new(new(.6f, -.5f, 0), Vector3.UnitZ, 0xff3c78d8), new(new(0, .7f, 0), Vector3.UnitZ, 0xff50b464)]);
    }

    protected override void RenderScene(FrameEventArgs e)
    {
        clock.AdvanceWork(Math.Min(e.Time, .25), step => { previous = angle; angle += (float)step; return true; });
        RenderDevice.SetViewport(FramebufferSize.X, FramebufferSize.Y);
        RenderDevice.Clear(new(.09f, .11f, .13f, 1));
        float aspect = ClientSize.X / (float)Math.Max(1, ClientSize.Y);
        RenderDevice.SetCamera(Matrix4.CreateRotationZ(MathHelper.Lerp(previous, angle, clock.InterpolationAlpha)) * Matrix4.CreateOrthographic(2.4f * aspect, 2.4f, -1, 1));
        shape!.DrawArray();
        var pixel = new byte[4];
        RenderDevice.ReadPixels(FramebufferSize.X / 2, FramebufferSize.Y / 2, 1, 1, pixel);
        SawShape = pixel[0] + pixel[1] + pixel[2] > 150;
        ui!.Update(ClientSize.X, ClientSize.Y, FramebufferSize.X, FramebufferSize.Y, new(FramebufferSize.X / (float)Math.Max(1, ClientSize.X)), (float)e.Time);
        ImGui.Begin("Motorminta"); ImGui.Text($"{clock.Tick} lépés"); ImGui.End();
        ui.Render();
        RenderDevice.CheckErrors("Sample frame");
        Host.Present(this);
        if (smoke && ++frames == 60) Close();
    }

    protected override void UnloadScene() { shape?.Dispose(); ui?.Dispose(); }
}
