using OpenTK.Mathematics;

namespace ForesTycoon.Tests;

[Collection("SpeciesBook")]
public class WorldPresentationFrameTests
{
    [Fact]
    public void RestoredWorldPublishesCuesBeforeItsFirstTickAndReplacesThePriorMap()
    {
        string path = Path.Combine(AppContext.BaseDirectory, OakHaulScenario.ScenePath);
        using var world = WorldLoader.CreateStart(path, enableRendering: false);
        for (int i = 0; i < 300 && world.MachineSoundSnapshot.Count == 0; i++) world.Update(1d / 30);
        var cue = world.MachineSoundSnapshot.First();
        var frame = new WorldPresentationFrame();
        var camera = new IsometricCamera();
        var view = new RenderContext(10, 1f / 60, 10, 0, world.SimulationTick, .5f, false, false, 0,
            camera.Tilt, camera.Yaw, -20, -20, 20, 20);
        frame.Capture(world, view, camera.CreateViewMatrix(), false);
        var rendered = cue.Position + Vector3.UnitX;
        frame.Place(cue.Id, rendered);
        Assert.Equal(cue with { Position = rendered }, frame.Emitters.Single(e => e.Id == cue.Id));
        var map = frame.Map;
        using var save = new MemoryStream();
        world.Save(save); save.Position = 0;
        world.Load(save);
        frame.Capture(world, view, camera.CreateViewMatrix(), true);
        Assert.NotSame(map, frame.Map);
        Assert.Same(world.Map, frame.Map);
        Assert.Equal(world.MachineSoundSnapshot, frame.Emitters);
        Assert.NotEqual(rendered, frame.Emitters.Single(e => e.Id == cue.Id).Position);
        frame.Place(cue.Id, rendered);
        Assert.Equal(cue.Event, frame.Emitters.Single(e => e.Id == cue.Id).Event);
        Assert.True(frame.Ambience.Paused);
        Assert.Equal(frame.Environment.YearFraction, frame.Ambience.YearFraction);
        Assert.Equal(world.SimulationTick, frame.View.SimulationTick);
    }
}
