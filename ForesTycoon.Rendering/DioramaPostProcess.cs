using System;
using OpenTK.Mathematics;
namespace ForesTycoon.Rendering
{
    public sealed class DioramaPostProcess : IDisposable
    {
        private readonly IPostProcessBackend backend;
        private readonly bool multisampleScene;
        public DioramaPostProcess(IPostProcessBackend backend = null, bool multisampleScene = false)
        {
            this.backend = backend ?? RenderDevice.Backend.CreatePostProcess();
            this.multisampleScene = multisampleScene;
        }
        public bool Active => backend.Active;
        public ISceneDepthSource DepthSource => Active ? backend.DepthSource : null;
        public bool Begin(IPostProcessSettings settings, int width, int height) => backend.Begin(settings, width, height, multisampleScene);
        public void DrawBackdrop(IPostProcessSettings settings, Vector3 color) => backend.DrawBackdrop(settings, color);
        public void End(IPostProcessSettings settings, float pixelsPerWorldUnit, float dpiScale, float time)
            => backend.End(settings, pixelsPerWorldUnit, dpiScale, time);
        public void Abort() => backend.Abort();
        public void Dispose() => backend.Dispose();
    }
}
