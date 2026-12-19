namespace ForesTycoon.Tests;

public class WorldCommandQueueTests
{
    [Fact]
    public void SlicedQueuePreservesInputOrderAndArguments()
    {
        var queue = new WorldCommandQueue();
        var events = new List<WorldCommandRecord>();
        queue.Enqueue(new EditElevationCommand(7, 1, 2, 3));
        queue.Enqueue(new RoadPathCommand(11, 15, false));
        queue.Enqueue(new RoadPathCommand(15, 11, true));
        queue.Enqueue(new PlantForestCommand(21, ForestSpecies.Birch));
        queue.Enqueue(new HarvestForestCommand(22));

        IEnumerable<int> Execute(IWorldCommand command) { events.Add(command.ToRecord(0)); yield return 1; }
        int executed = 0;
        do { executed += queue.Continue(Execute, 1); } while (queue.WorkPending);

        Assert.Equal(5, executed);
        Assert.Equal(new WorldCommandRecord[] {
            new(0, WorldCommandKind.EditElevation, 7, 1, 2, 3, false),
            new(0, WorldCommandKind.RoadPath, 11, 15, (int)RoadPaving.Asphalt, (int)RoadBend.Natural, false),
            new(0, WorldCommandKind.RoadPath, 15, 11, (int)RoadPaving.Asphalt, (int)RoadBend.Natural, true),
            new(0, WorldCommandKind.PlantForest, 21, (int)ForestSpecies.Birch, 0, 0, false),
            new(0, WorldCommandKind.HarvestForest, 22, 0, 0, 0, false)
        }, events);
        Assert.Equal(0, queue.Count);
    }
}
