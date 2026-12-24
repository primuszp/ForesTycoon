using System;

namespace ForesTycoon.OpenGl
{
    // Kept separate from the terrain material: only crown buffers use this shader.
    internal sealed partial class OpenGlForestMaterial : IForestMaterialBackend
    {
        private readonly RenderResourceOwner owner = new();
        private bool disposed;
        public void Use(float outlineWorldWidth = 0)
        {
            ObjectDisposedException.ThrowIf(disposed, this); owner.Check();
            if (RenderDevice.Visuals?.Active == true) RenderDevice.Visuals.Kind = SurfaceKind.Foliage;
            OpenGlForestPlainProgram.UseScene(outlineWorldWidth);
        }
        public void Dispose() {
            if (disposed) return;
            owner.CheckIfBound();
            disposed = true;
            DisposeCrownProjection();
        }
    }
}
