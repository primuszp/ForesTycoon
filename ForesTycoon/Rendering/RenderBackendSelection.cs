using System;
using ForesTycoon.Platform.OpenGl;

namespace ForesTycoon
{
    /// <summary>One coherent graphics implementation, installed before constructing any render resources.</summary>
    internal sealed record RenderBackendBundle(IGraphicsBackend Graphics,
        Func<AnimatedGlbModel, IModelRenderBackend> Models,
        IEffectRenderBackendFactory Effects, ISceneRenderBackendFactory Scene, IRenderWindowPlatform Window);

    internal static class RenderBackendSelection
    {
        internal static IRenderWindowPlatform Window =>
            RenderDevice.GetState<IRenderWindowPlatform>(static () => new OpenGlWindowPlatform());

        internal static void UseOpenGl() => Configure(OpenGl.OpenGlRenderBackendBundle.Create());
        internal static WindowBackend CreateWindowBackend()
        {
            var bundle = OpenGl.OpenGlRenderBackendBundle.Create();
            return new(bundle.Graphics, bundle.Window, () => Configure(bundle));
        }

        internal static void Configure(RenderBackendBundle bundle)
        {
            ArgumentNullException.ThrowIfNull(bundle);
            ArgumentNullException.ThrowIfNull(bundle.Graphics);
            ArgumentNullException.ThrowIfNull(bundle.Models);
            ArgumentNullException.ThrowIfNull(bundle.Effects);
            ArgumentNullException.ThrowIfNull(bundle.Scene);
            ArgumentNullException.ThrowIfNull(bundle.Window);
            // Core configuration validates the lifecycle before changing any other factory.
            RenderDevice.Configure(bundle.Graphics);
            ModelRenderBackends.Create = bundle.Models;
            EffectRenderBackends.Current = bundle.Effects;
            SceneRenderBackends.Current = bundle.Scene;
            RenderDevice.Environment.SetState(bundle.Window);
        }
    }
}
