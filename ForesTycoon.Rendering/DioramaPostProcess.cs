using System;
using OpenTK.Mathematics;
namespace ForesTycoon.Rendering
{
    internal sealed class DioramaPostProcess : IDisposable
    {
        private readonly IPostProcessBackend backend;
        private readonly bool multisampleScene;
        internal DioramaPostProcess(IPostProcessBackend backend = null, bool multisampleScene = false)
        {
            this.backend = backend ?? RenderDevice.Backend.CreatePostProcess();
            this.multisampleScene = multisampleScene;
        }
        internal bool Active => backend.Active;
        internal ISceneDepthSource DepthSource => Active ? backend.DepthSource : null;
        internal bool Begin(IPostProcessSettings settings, int width, int height) => backend.Begin(settings, width, height, multisampleScene);
        internal void DrawBackdrop(IPostProcessSettings settings, Vector3 color) => backend.DrawBackdrop(settings, color);
        internal void End(IPostProcessSettings settings, float pixelsPerWorldUnit, float dpiScale, float time)
            => backend.End(settings, pixelsPerWorldUnit, dpiScale, time);
        internal void Abort() => backend.Abort();
        public void Dispose() => backend.Dispose();
    }
}
