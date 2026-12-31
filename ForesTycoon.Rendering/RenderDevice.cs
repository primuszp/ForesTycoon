using System;
using OpenTK.Mathematics;
using ForesTycoon.Rendering.OpenGl;
namespace ForesTycoon.Rendering
{
    /// <summary>Application render context. Native resources belong to the configured backend.</summary>
    public static class RenderDevice
    {
        [ThreadStatic] private static RenderEnvironment active;
        [ThreadStatic] private static RenderEnvironment defaultEnvironment;
        public static RenderEnvironment Environment => active ?? (defaultEnvironment ??= new(new OpenGlGraphicsBackend()));
        public static T GetState<T>(Func<T> create) where T : class => Environment.GetState(create);
        private static RenderTransformState transforms => Environment.Transforms;
        private static IGraphicsBackend backend { get => Environment.Backend; set => Environment.Backend = value; }
        private static bool backendLocked { get => Environment.BackendLocked; set => Environment.BackendLocked = value; }
        public static IGraphicsBackend Backend { get { Environment.VerifyAccess(); backendLocked = true; Environment.BackendReleased = false; return backend; } }
        private static bool initialized { get => Environment.Initialized; set => Environment.Initialized = value; }
        /// <summary>False when no window has been opened: layout still runs, drawing must not.</summary>
        public static bool Ready => initialized;
        public static Matrix4 ViewProjection => transforms.ViewProjection;
        public static ref readonly RenderVisibility Visibility => ref Environment.Visibility;
        public static bool ObjectVisible(Vector3 center, float radius) =>
            Visuals is { ShadowPass: true } shadows ? shadows.ShadowCasterVisible(center, radius)
                : Visibility.SphereVisible(center, radius);
        public static Matrix4 Model => transforms.Model;
        public static Vector2 LodRange { get => Environment.LodRange; set => Environment.LodRange = value; }
        public static ISurfaceVisuals Visuals { get => Environment.Visuals; set => Environment.Visuals = value; }
        public static event Action Disposing { add => Environment.Disposing += value; remove => Environment.Disposing -= value; }
        public static IDisposable Activate(RenderEnvironment environment)
        {
            var scope = new ActivationScope(active, environment);
            active = environment; return scope;
        }
        private sealed class ActivationScope : IDisposable
        {
            private readonly RenderEnvironment previous, selected;
            private bool disposed;
            public ActivationScope(RenderEnvironment previous, RenderEnvironment selected) { this.previous = previous; this.selected = selected; }
            public void Dispose()
            {
                if (disposed) return;
                if (!ReferenceEquals(active, selected)) throw new InvalidOperationException("Render environment scopes must close in reverse order.");
                active = previous; disposed = true;
            }
        }
        // Configure at startup, before any backend resources are created; live switching is unsupported.
        public static void Configure(IGraphicsBackend backend)
        {
            Environment.VerifyAccess();
            if (initialized || backendLocked) throw new InvalidOperationException("Configure the graphics backend before creating resources or initializing.");
            ArgumentNullException.ThrowIfNull(backend);
            if (!ReferenceEquals(RenderDevice.backend, backend) && !Environment.BackendReleased) RenderDevice.backend.Dispose();
            RenderDevice.backend = backend;
            Environment.BackendReleased = false;
        }
        public static void Initialize() { if (initialized) return; Backend.Initialize(); initialized = true; }
        public static void SetCamera(Matrix4 camera) { EnsureInitialized(); transforms.SetCamera(camera); }
        public static void SetViewProjection(Matrix4 camera) => transforms.SetViewProjection(camera);
        public static void UseGeometryShader() { EnsureInitialized(); Backend.UseGeometryShader(); }
        public static void UseScreenLineShader(float widthPixels, Vector4 colorOverride = default, float depthBias = OpenGl.OpenGlScreenLineProgram.DefaultDepthBias)
            => Backend.UseScreenLineShader(widthPixels, colorOverride, depthBias);
        public static void PushModel() => transforms.PushModel();
        public static void PopModel() => transforms.PopModel();
        public static void SetModel(Matrix4 model) => transforms.SetModel(model);
        public static void Translate(float x, float y, float z) => transforms.Translate(x, y, z);
        public static RenderStateScope CreateStateScope() => Backend.CreateStateScope();
        public static void InitializeFrameState() => Backend.InitializeFrameState();
        /// <summary>Height of the picture being drawn, in pixels.</summary>
        public static int ViewportHeight { get; private set; } = 1080;
        public static void SetViewport(int width, int height) { ViewportHeight = height; Backend.SetViewport(width, height); }
        public static void Clear(Vector4 color) => Backend.Clear(color);
        public static void ReadPixels(int x, int y, int width, int height, byte[] rgba) => Backend.ReadPixels(x, y, width, height, rgba);
        public static void CheckErrors(string operation) => Backend.CheckErrors(operation);
        public static void Dispose()
        {
            Environment.ReleaseResources();
        }
        private static void EnsureInitialized() { if (!initialized) throw new InvalidOperationException("RenderDevice.Initialize must be called first."); }
    }
}
