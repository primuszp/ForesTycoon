using System;

namespace ForesTycoon.Models
{
    internal static class ModelRenderBackends
    {
        internal static Func<AnimatedGlbModel, IModelRenderBackend> Create
        {
            get => RenderDevice.GetState<Func<AnimatedGlbModel, IModelRenderBackend>>(static () => model => new OpenGl.OpenGlModelRenderer(model));
            set => RenderDevice.Environment.SetState(value);
        }
    }
}
