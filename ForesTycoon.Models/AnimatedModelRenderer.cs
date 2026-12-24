using System;
using OpenTK.Mathematics;

namespace ForesTycoon.Models
{
    /// <summary>Prepares model submissions; the selected backend owns all GPU work.</summary>
    public sealed class AnimatedModelRenderer : IDisposable
    {
        private readonly IModelRenderBackend backend;
        private readonly ModelDrawOrder drawOrder;
        private bool disposed;
        /// <summary>A building or a machine: its plain colours are drawn as wood, metal, paint and glass.</summary>
        public bool Crafted { get; init; }

        // Ownership of an injected backend transfers to this renderer.
        public AnimatedModelRenderer(AnimatedGlbModel model, IModelRenderBackend backend = null)
        {
            ArgumentNullException.ThrowIfNull(model);
            drawOrder = new ModelDrawOrder(model);
            this.backend = backend ?? ModelRenderBackends.Create(model);
        }

        public IModelRenderBatch BeginBatch()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return backend.BeginBatch();
        }

        // Adapter for the current scene's camera and shading state. New backends can
        // use the explicit-frame overload without depending on the global RenderDevice.
        public void Draw(AnimatedGlbModel.Pose pose, Matrix4 transform, IShadingSettings settings,
            float outlineWorldWidth = 0, bool sourceMaterial = false, IModelRenderBatch sharedState = null)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var visuals = RenderDevice.Visuals;
            bool shadow = visuals?.ShadowPass == true;
            var scene = new ModelSceneParameters(shadow ? visuals.ShadowCamera : RenderDevice.ViewProjection,
                visuals?.ShadowCamera ?? Matrix4.Identity, visuals?.Atmosphere ?? Vector4.Zero,
                settings.SunAzimuth, settings.SunElevation, settings.Enhanced && settings.Lighting,
                !shadow && visuals?.ShadowsReady == true, shadow, sourceMaterial, visuals?.WeatherMotion ?? Vector4.Zero, Crafted && settings.Textures);
            var frame = new ModelRenderFrame(scene, settings.Enhanced && settings.Textures,
                !shadow && settings.Enhanced && settings.ModelOutlines ? outlineWorldWidth : 0);
            Draw(pose, transform, frame, sharedState);
        }

        public void Draw(AnimatedGlbModel.Pose pose, Matrix4 transform, in ModelRenderFrame frame,
            IModelRenderBatch batch = null)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentNullException.ThrowIfNull(pose);
            ReadOnlySpan<int> order = drawOrder.Prepare(pose, transform, frame.Scene.Camera, frame.Scene.Shadow);
            backend.Draw(pose, transform, frame, order, batch);
        }

        public void Dispose()
        {
            if (disposed) return;
            backend.Dispose();
            disposed = true;
        }
    }
}
