using ForesTycoon.Rendering;
using ForesTycoon.Rendering.OpenGl;
using ForesTycoon.Platform.OpenGl;

namespace ForesTycoon.OpenGl
{
    internal sealed class OpenGlSceneBackendFactory : ISceneRenderBackendFactory
    {
        public ISurfaceRenderBackend CreateSurface(GraphicsSettings settings, WeatherVisualState weather, EnvironmentSystem environment, Terrain terrain)
            => new OpenGlSurfaceVisualRenderer(settings, weather, environment, terrain);
        public IForestMaterialBackend CreateForestMaterial() => new OpenGlForestMaterial();
        public IForestFrameTiming CreateForestFrameTiming() => new OpenGlForestFrameTiming();
        public IForestCoverageBuffer CreateForestCoverageBuffer() => new OpenGlForestCoverageBuffer();
        public IForestMeshBackend CreateForestMesh() => new OpenGlForestMesh();
        public IForestStateBuffer CreateForestState() => new OpenGlForestStateBuffer();
        public IForestWeatherBackend CreateForestWeather() => new OpenGlForestWeatherRenderer();
        public IParticleBackend CreateParticles() => new OpenGlParticleRenderer();
        public IUiRenderBackend CreateUi() => new OpenGlImGuiRenderer(GameIconAtlas.Sheet, Portraits.Sheet);
    }
}
