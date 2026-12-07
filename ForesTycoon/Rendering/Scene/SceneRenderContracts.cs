using System;
using System.Collections.Generic;
using ImGuiNET;
using ForesTycoon.Rendering;

namespace ForesTycoon
{
    internal interface ISurfaceRenderBackend : ISurfaceVisuals, IDisposable
    {
        IEnumerable<int> PrepareWork();
        void BeginFrame(float waterTime);
        void RenderShadows(Terrain terrain, Action<float> draw);
        /// <summary>Diagnostics: a uniform drought stress (0-1) on the ground; negative uses the environment.</summary>
        float DroughtOverride { get; set; }
    }
    internal enum CrownProjectionMode { ShadedGround, GroundContours, OverheadContours }
    internal interface IForestMaterialBackend : IDisposable
    {
        void Use(float outlineWorldWidth);
        void ProjectCrowns(OpenTK.Mathematics.Vector2 min, OpenTK.Mathematics.Vector2 max, float heightRange,
            float pixelsPerWorldUnit, ReadOnlySpan<OpenTK.Mathematics.Vector3> stems, Action drawCrowns, Action drawGround, CrownProjectionMode mode);
    }
    internal readonly record struct ForestFrameWorkload(ForestLod Lod, bool Ready, bool NearFits);
    internal interface IForestFrameTiming : IDisposable
    {
        bool Recording { get; }
        void BeginFrame(ulong frame);
        void MarkForest(bool begin);
        void EndFrame(double time, ForestFrameWorkload workload);
        bool TryRead(out ForestGpuSample sample);
        long NearBudgetBytes(long forestGpuBytes);
        void Discard();
    }
    internal interface IForestWeatherBackend : IDisposable
    {
        ForestWeatherMetrics Metrics => default;
        void BeginFrame(GraphicsSettings settings) { }
        void Draw(Terrain terrain, ForestSystem forest, WeatherVisualState weather, GraphicsSettings settings,
            RenderContext context, EnvironmentSystem environment);
    }
    /// <summary>Draws disturbance particles (flames, smoke, embers, dust) from stateless emitters.</summary>
    internal interface IParticleBackend : IDisposable
    {
        int SubmittedParticles { get; }
        void Draw(System.Collections.Generic.IReadOnlyList<ParticleSource> sources, OpenTK.Mathematics.Vector3 right,
            OpenTK.Mathematics.Vector3 up, OpenTK.Mathematics.Vector2 wind, float seconds);
    }
    internal readonly record struct ForestWeatherMetrics(int FogParticles, int LightningSegments, long CpuPayloadBytes,
        long GpuPayloadBytes, double CpuMilliseconds, bool DepthFallback);
    // DrawData and font texture IDs are ImGui's opaque API types; the controller does not interpret them.
    internal interface IUiRenderBackend : IDisposable
    {
        void Initialize(ImGuiIOPtr io);
        void Draw(ImDrawDataPtr data);
    }
    internal interface ISceneRenderBackendFactory
    {
        ISurfaceRenderBackend CreateSurface(GraphicsSettings settings, WeatherVisualState weather,
            EnvironmentSystem environment, Terrain terrain);
        IForestMaterialBackend CreateForestMaterial();
        IForestFrameTiming CreateForestFrameTiming();
        IForestCoverageBuffer CreateForestCoverageBuffer();
        IForestWeatherBackend CreateForestWeather();
        IUiRenderBackend CreateUi();
        IParticleBackend CreateParticles() => null;
    }
    internal static class SceneRenderBackends
    {
        private sealed class FactoryState { internal ISceneRenderBackendFactory Current = new OpenGl.OpenGlSceneBackendFactory(); }
        private static readonly object factoryKey = new();
        private static FactoryState State => RenderDevice.GetState(factoryKey, () => new FactoryState());
        internal static ISceneRenderBackendFactory Current { get => State.Current; set => State.Current = value ?? throw new ArgumentNullException(nameof(value)); }
    }
}
