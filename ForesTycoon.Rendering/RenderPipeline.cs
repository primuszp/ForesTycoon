using System;
using System.Collections.Generic;

namespace ForesTycoon.Rendering
{
    public sealed class RenderPipeline
    {
        private readonly List<RenderPass> passes = new List<RenderPass>();
        private sealed class ProbeState { internal Action<string, bool> Callback; }
        private static readonly object probeKey = new();
        internal static Action<string, bool> PassProbe {
            get => RenderDevice.GetState(probeKey, () => new ProbeState()).Callback;
            set => RenderDevice.GetState(probeKey, () => new ProbeState()).Callback = value;
        }

        public void Add(RenderLayer layer, string name, Action<RenderContext> draw)
            => Add(layer, name, draw, writesDepth: true);

        internal void Add(RenderLayer layer, string name, Action<RenderContext> draw, bool writesDepth, Predicate<RenderContext> enabled = null)
        {
            for (int i = 0; i < passes.Count; i++)
            {
                if (passes[i].Name == name)
                    throw new InvalidOperationException($"A render pass with the name '{name}' is already registered.");
            }

            // Insert after every pass of the same or a lower layer, so equal layers keep registration order.
            int at = passes.FindLastIndex(p => p.Layer <= layer) + 1;
            passes.Insert(at, new RenderPass(layer, name, draw, writesDepth, enabled));
        }

        public void Render(RenderContext context)
        {
            for (int i = 0; i < passes.Count; i++)
            {
                var pass = passes[i];
                if (pass.Enabled != null && !pass.Enabled(context)) continue;
                if (pass.WritesDepth) context.SceneDepth?.Invalidate();
                PassProbe?.Invoke(pass.Name, true);
                try
                {
                    pass.Draw(context);
                }
                finally
                {
                    PassProbe?.Invoke(pass.Name, false);
                }
            }
        }
    }
}
