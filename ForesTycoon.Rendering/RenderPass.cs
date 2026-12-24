using System;

namespace ForesTycoon.Rendering
{
    public sealed class RenderPass
    {
        public RenderPass(RenderLayer layer, string name, Action<RenderContext> draw, bool writesDepth, Predicate<RenderContext> enabled)
        {
            Layer = layer;
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Draw = draw ?? throw new ArgumentNullException(nameof(draw));
            WritesDepth = writesDepth;
            Enabled = enabled;
        }

        public RenderLayer Layer { get; }
        public string Name { get; }
        public Action<RenderContext> Draw { get; }
        public bool WritesDepth { get; }
        public Predicate<RenderContext> Enabled { get; }
    }
}
