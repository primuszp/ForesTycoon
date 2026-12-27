using System;
using System.Collections.Generic;
using OpenTK.Mathematics;
namespace ForesTycoon
{
    internal sealed class SurfaceVisualRenderer : IDisposable, ISurfaceVisuals
    {
        private readonly ISurfaceRenderBackend backend;
        internal SurfaceVisualRenderer(GraphicsSettings settings, WeatherVisualState weather,
            EnvironmentSystem environment = null, Terrain terrain = null, ISurfaceRenderBackend backend = null)
            => this.backend = backend ?? SceneRenderBackends.Current.CreateSurface(settings, weather, environment, terrain);
        public SurfaceKind Kind { get => backend.Kind; set => backend.Kind = value; }
        public bool ShadowPass => backend.ShadowPass;
        public bool ShadowCasterVisible(Vector3 center, float radius) => backend.ShadowCasterVisible(center, radius);
        public Matrix4 ShadowCamera => backend.ShadowCamera;
        public Vector4 Atmosphere => backend.Atmosphere;
        public Vector4 WeatherMotion => backend.WeatherMotion;
        internal float DroughtOverride { get => backend.DroughtOverride; set => backend.DroughtOverride = value; }
        public bool ShadowsReady => backend.ShadowsReady;
        public bool Active => backend.Active;
        internal IEnumerable<int> PrepareWork() => backend.PrepareWork();
        internal void BeginFrame(float waterTime = 0) => backend.BeginFrame(waterTime);
        internal void RenderShadows(Terrain terrain, Action<float> draw) => backend.RenderShadows(terrain, draw);
        public void Use(float outlineWidth = 0) => backend.Use(outlineWidth);
        public void Dispose() => backend.Dispose();
    }
}
