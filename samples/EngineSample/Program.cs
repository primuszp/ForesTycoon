using ForesTycoon.Engine;
using ForesTycoon.Models;
using ForesTycoon.Platform;
using ForesTycoon.Platform.Audio;
using ForesTycoon.Platform.OpenGl;
using ForesTycoon.Rendering;
using ForesTycoon.Rendering.OpenGl;
using ImGuiNET;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;

// Opens a window, moves a shape with the fixed-step clock, draws a model beside it and a panel over both, and plays a sound.
// --smoke-test draws 60 frames in a hidden window and checks a pixel of the shape and of the model.
bool smoke = args.Contains("--smoke-test");
using var window = new SampleWindow(smoke);
window.Run();
if (smoke && !window.SawShape) { Console.Error.WriteLine("The shape was not drawn."); return 1; }
if (smoke && !window.SawModel) { Console.Error.WriteLine("The model was not drawn."); return 1; }
if (smoke && window.SoundProblem is { } problem) { Console.Error.WriteLine("The sound was not played: " + problem); return 1; }
return 0;

internal sealed class SampleWindow(bool smoke) : PlatformWindow(GameWindowSettings.Default, Host.CreateSettings("Motorminta", new(800, 600), !smoke),
    new(new OpenGlGraphicsBackend(), Host, static () => { }))
{
    private static readonly OpenGlWindowPlatform Host = new();
    private readonly FixedStepClock clock = new();
    private ImGuiController? ui;
    private VertexBuffer? shape;
    private AnimatedGlbModel? model;
    private AnimatedModelRenderer? modelRenderer;
    private AnimatedGlbModel.Pose? pose;
    private Matrix4 modelFit;
    private OpenAlPlayback? playback;
    private OpenAlOneShotOutput? sounds;
    private float previous, angle;
    private int frames;
    internal bool SawShape { get; private set; }
    internal bool SawModel { get; private set; }
    /// <summary>Why the sound failed although a sound card was found; null when it played or there is no card.</summary>
    internal string? SoundProblem { get; private set; }
    protected override ImGuiController? UiController => ui;

    protected override void LoadScene()
    {
        ui = new ImGuiController(new OpenGlImGuiRenderer());
        shape = new VertexBuffer(PrimitiveTopology.Triangles);
        shape.SetData([new(new(-.6f, -.5f, 0), Vector3.UnitZ, 0xff3c78d8), new(new(.6f, -.5f, 0), Vector3.UnitZ, 0xff3c78d8), new(new(0, .7f, 0), Vector3.UnitZ, 0xff50b464)]);

        model = AnimatedGlbModel.Load(Path.Combine(AppContext.BaseDirectory, "rail-engine.glb"));
        modelRenderer = new AnimatedModelRenderer(model) { Crafted = true };
        pose = model.CreatePose(); pose.Evaluate(null, 0);   // the rest pose; without it every node matrix is zero
        // Fits the unskinned model into a unit box from its vertices (16 floats each, position first).
        Vector3 low = new(float.MaxValue), high = new(float.MinValue);
        foreach (var mesh in model.Meshes)
            for (int i = 0; i < mesh.Vertices.Length; i += 16) {
                var point = Vector4.TransformRow(new Vector4(mesh.Vertices[i], mesh.Vertices[i + 1], mesh.Vertices[i + 2], 1), pose.World[mesh.Node]).Xyz;
                low = Vector3.ComponentMin(low, point); high = Vector3.ComponentMax(high, point);
            }
        modelFit = Matrix4.CreateTranslation(-(low + high) / 2) * Matrix4.CreateScale(1 / Math.Max(.001f, (high - low).Length));

        // No sound card, or no OpenAL library: the sample runs silent.
        try {
            playback = new OpenAlPlayback(keepCurrent: true); playback.Open();
            sounds = new OpenAlOneShotOutput(playback, static file => { using var stream = File.OpenRead(file); return PcmWave.Read(stream); }, Console.Error.WriteLine);
            sounds.Play(Path.Combine(AppContext.BaseDirectory, "saw.wav"), .5f, null);
        }
        catch (Exception e) when (e is InvalidOperationException or DllNotFoundException) {
            Console.WriteLine("No audio device: sound skipped.");
            sounds?.Dispose(); playback?.Dispose(); sounds = null; playback = null;
        }
    }

    protected override void RenderScene(FrameEventArgs e)
    {
        clock.AdvanceWork(Math.Min(e.Time, .25), step => { previous = angle; angle += (float)step; return true; });
        RenderDevice.SetViewport(FramebufferSize.X, FramebufferSize.Y);
        RenderDevice.Clear(new(.09f, .11f, .13f, 1));
        float aspect = ClientSize.X / (float)Math.Max(1, ClientSize.Y);
        float turn = MathHelper.Lerp(previous, angle, clock.InterpolationAlpha);
        var screen = Matrix4.CreateOrthographic(2.4f * aspect, 2.4f, -2, 2);
        // The shape on the left half, the model on the right.
        RenderDevice.SetCamera(Matrix4.CreateRotationZ(turn) * Matrix4.CreateScale(.6f) * Matrix4.CreateTranslation(-.6f * aspect, 0, 0) * screen);
        shape!.DrawArray();
        var camera = Matrix4.CreateRotationY(turn) * Matrix4.CreateRotationX(.45f) * Matrix4.CreateTranslation(.6f * aspect, 0, 0) * screen;
        modelRenderer!.Draw(pose!, modelFit, new ModelRenderFrame(new ModelSceneParameters(camera, Matrix4.Identity, Vector4.Zero, 135, 48, Lit: true, Shadowed: false, Shadow: false, SourceMaterial: false), Textures: false, OutlineWorldWidth: 0));
        sounds?.Update(); SoundProblem ??= sounds?.Problem;
        var pixel = new byte[4];
        RenderDevice.ReadPixels(FramebufferSize.X / 4, FramebufferSize.Y / 2, 1, 1, pixel);
        SawShape = pixel[0] + pixel[1] + pixel[2] > 150;
        // The model's outline is not known here: any lit pixel on a grid over the right half counts.
        SawModel = false;
        for (int x = 5; x < 10 && !SawModel; x++)
            for (int y = 1; y < 10 && !SawModel; y++) {
                RenderDevice.ReadPixels(FramebufferSize.X * x / 10, FramebufferSize.Y * y / 10, 1, 1, pixel);
                SawModel = pixel[0] + pixel[1] + pixel[2] > 150;
            }
        ui!.Update(ClientSize.X, ClientSize.Y, FramebufferSize.X, FramebufferSize.Y, new(FramebufferSize.X / (float)Math.Max(1, ClientSize.X)), (float)e.Time);
        ImGui.Begin("Motorminta"); ImGui.Text($"{clock.Tick} lépés"); ImGui.End();
        ui.Render();
        RenderDevice.CheckErrors("Sample frame");
        Host.Present(this);
        if (smoke && ++frames == 60) Close();
    }

    protected override void UnloadScene() { sounds?.Dispose(); playback?.Dispose(); modelRenderer?.Dispose(); shape?.Dispose(); ui?.Dispose(); }
}
