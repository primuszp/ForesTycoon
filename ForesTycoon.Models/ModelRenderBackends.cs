using System;

namespace ForesTycoon.Models
{
    public static class ModelRenderBackends
    {
        public static Func<AnimatedGlbModel, IModelRenderBackend> Create
        {
            get => RenderDevice.GetState<Func<AnimatedGlbModel, IModelRenderBackend>>(static () => model => new OpenGl.OpenGlModelRenderer(model));
            set => RenderDevice.Environment.SetState(value);
        }
    }
}
