using System;
using ForesTycoon.Rendering.OpenGl;

namespace ForesTycoon.Models.OpenGl
{
    public sealed class OpenGlModelRenderBatch : OpenGlRenderStateScope, IModelRenderBatch
    {
        public OpenGlModelRenderBatch()
        {
            Enable(RenderCapability.DepthTest);
            Disable(RenderCapability.CullFace);
        }

        public void ThrowIfDisposed() => VerifyAccess();
    }
}
