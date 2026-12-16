using System.Reflection;
using System.Text.Json;

namespace ForesTycoon.Tests;

public class SimulationModuleTests
{
    [Fact]
    public void SimulationDependencyClosureContainsNoPresentationOrGameHost()
    {
        var visited = new HashSet<string>();
        void Visit(Assembly assembly)
        {
            if (!visited.Add(assembly.GetName().Name!)) return;
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                string name = reference.Name!;
                Assert.DoesNotContain(name, new[] { "ForesTycoon", "ForesTycoon.Desktop", "ForesTycoon.Editor", "ForesTycoon.Rendering",
                    "ForesTycoon.Effects", "ForesTycoon.Models", "ImGui.NET", "OpenTK.Graphics", "OpenTK.Windowing.Desktop", "OpenTK.Windowing.Common" });
                if (name.StartsWith("ForesTycoon.")) Visit(Assembly.Load(reference));
            }
        }
        Assert.NotEqual(typeof(GameWorld).Assembly, typeof(SimulationWorld).Assembly);
        Assert.Equal(typeof(SimulationWorld).Assembly, typeof(VehicleSystem).Assembly);
        Assert.Equal(typeof(SimulationWorld).Assembly, typeof(ForestryLogistics).Assembly);
        Assert.Equal(typeof(SimulationWorld).Assembly, typeof(WorldSaveSerializer).Assembly);
        Visit(typeof(SimulationWorld).Assembly);
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void StandaloneAndGameHostProduceIdenticalCheckpointsAndInterchangeSaves()
    {
        var settings = TerrainSettings.Default.WithNodeSize(9, 42);
        using var simulation = new SimulationWorld(settings);
        using var host = new GameWorld(settings, enableRendering: false);
        foreach (SimulationWorld world in new SimulationWorld[] { simulation, host })
        {
            world.QueueWeather(WeatherPreset.Rain, 70, 30);
            world.ExecutePendingCommands();
            for (int i = 0; i < 45; i++) world.Update(1d / 30);
        }
        Assert.Equal(State(host), State(simulation));
        using var save = new MemoryStream(); host.Save(save);
        simulation.Regenerate(TerrainSettings.Default.WithNodeSize(9, 17));
        save.Position = 0; simulation.Load(save);
        Assert.Equal(State(host), State(simulation));
        simulation.Update(.1); host.Update(.1);
        Assert.Equal(State(host), State(simulation));
        save.SetLength(0); simulation.Save(save); save.Position = 0; host.Load(save);
        Assert.Equal(State(host), State(simulation));
    }

    private static string State(SimulationWorld world) => JsonSerializer.Serialize(world.CaptureCheckpoint());
}
