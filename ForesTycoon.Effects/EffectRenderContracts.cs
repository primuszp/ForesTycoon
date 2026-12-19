using System;

namespace ForesTycoon.Effects
{
    internal interface IWeatherRenderBackend : IDisposable
    {
        EffectMetrics Metrics => default;
        void Draw(IWeatherSurface surface, WeatherVisualState weather, RenderContext context, IWeatherSettings settings);
    }
    internal interface ICloudRenderBackend : IDisposable
    {
        EffectMetrics Metrics => default;
        void Draw(IWeatherSurface surface, WeatherVisualState weather, IWeatherSettings settings);
        /// <summary>The same cloud field as scattered translucent wisps over the finished scene.</summary>
        void DrawOverScene(IWeatherSurface surface, WeatherVisualState weather, IWeatherSettings settings) { }
    }
    internal interface IEffectRenderBackendFactory
    {
        IWeatherRenderBackend CreateWeather();
        ICloudRenderBackend CreateClouds();
    }
    internal static class EffectRenderBackends
    {
        internal static IEffectRenderBackendFactory Current
        {
            get => RenderDevice.GetState<IEffectRenderBackendFactory>(static () => new OpenGl.OpenGlEffectBackendFactory());
            set => RenderDevice.Environment.SetState(value);
        }
    }
}
