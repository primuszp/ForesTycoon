namespace ForesTycoon.Tests;

public class RenderPipelineTests
{
    [Fact]
    public void OnlyEnabledDepthWritersInvalidateTheCurrentResolve()
    {
        var trace = new List<string>();
        var pipeline = new RenderPipeline();
        bool markerEnabled = false;
        pipeline.Add(RenderLayer.Props, "forest", _ => trace.Add("forest"));
        pipeline.Add(RenderLayer.Weather, "fog", _ => trace.Add("fog"), writesDepth: false);
        pipeline.Add(RenderLayer.DebugOverlay, "marker", _ => trace.Add("marker"),
            writesDepth: true, enabled: _ => markerEnabled);
        var view = default(RenderContext) with { SceneDepth = new TracedDepth(trace) };

        pipeline.Render(view);
        Assert.Equal(new[] { "invalidate", "forest", "fog" }, trace);

        trace.Clear();
        markerEnabled = true;
        pipeline.Render(view);
        Assert.Equal(new[] { "invalidate", "forest", "fog", "invalidate", "marker" }, trace);
    }

    private sealed class TracedDepth(List<string> trace) : ISceneDepthSource
    {
        public ISceneDepthTexture Resolve(int x, int y, int width, int height) => throw new NotSupportedException();
        public void Invalidate() => trace.Add("invalidate");
    }

    [Fact]
    public void EqualLayersKeepRegistrationOrderAcrossRepeatedSorts()
    {
        var pipeline = new RenderPipeline();
        var events = new List<string>();
        var expected = new List<string> { "ground" };
        pipeline.Add(RenderLayer.TerrainBase, "ground", _ => events.Add("ground"));
        pipeline.Add(RenderLayer.Interface, "hud", _ => events.Add("hud"));
        // More than the small-list sort threshold exercises the original unstable sort.
        for (int i = 0; i < 24; i++)
        {
            string name = "forest" + i;
            expected.Add(name);
            pipeline.Add(RenderLayer.Props, name, _ => events.Add(name));
        }
        expected.Add("hud");
        pipeline.Render(default);
        Assert.Equal(expected, events);
        events.Clear();
        pipeline.Add(RenderLayer.Props, "stumps", _ => events.Add("stumps"));
        expected.Insert(expected.Count - 1, "stumps");
        pipeline.Render(default);
        Assert.Equal(expected, events);
    }

    [Fact]
    public void FailingPassStillClosesItsPerformanceProbe()
    {
        var pipeline = new RenderPipeline();
        var probes = new List<(string, bool)>();
        pipeline.Add(RenderLayer.Props, "forest", _ => throw new InvalidOperationException("failure"));
        var previous = RenderPipeline.PassProbe;
        try
        {
            RenderPipeline.PassProbe = (name, begin) => probes.Add((name, begin));
            Assert.Throws<InvalidOperationException>(() => pipeline.Render(default));
            Assert.Equal(new[] { ("forest", true), ("forest", false) }, probes);
        }
        finally
        {
            RenderPipeline.PassProbe = previous;
        }
    }
}
