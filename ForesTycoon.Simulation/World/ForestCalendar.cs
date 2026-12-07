using System;

namespace ForesTycoon;

internal sealed record ForestCalendar(int Speed = 1, int FollowedTile = -1, int FollowedTree = 0)
{
    internal const double OperationalPace = 0.25;
    // Transport Tycoon steps: 1x follows the work, 48x watches the forest grow (a year in ~20 s, a season in ~5 s).
    internal const int MaximumSpeed = 48;
    internal static readonly int[] Speeds = [1, 4, 16, 48];
    internal static readonly ForestCalendar Default = new();

    /// <summary>Older saves stored any speed up to 300: keep the nearest step not above it.</summary>
    internal ForestCalendar ClampSpeed() => this with { Speed = Array.FindLast(Speeds, s => s <= Speed) is > 0 and var step ? step : 1 };

    internal ForestCalendar Validate(int tiles)
    {
        if (Speed is < 1 or > MaximumSpeed || FollowedTile < -1 || FollowedTile >= tiles ||
            FollowedTree < 0 || (FollowedTile == -1) != (FollowedTree == 0))
            throw new ArgumentOutOfRangeException(nameof(ForestCalendar));
        return this;
    }
}

internal sealed record ForestCalendarCommand(int Value, bool SelectTree = false, int Tree = 0) : IWorldCommand
{
    public void Execute(IWorldCommandTarget world) => world.ExecuteForestCalendar(this);
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.ForestCalendar, Value, Tree, 0, 0, SelectTree);
}

partial class SimulationWorld
{
    internal ForestCalendar Calendar { get; private set; } = ForestCalendar.Default;
    internal void QueueCalendarSpeed(int speed) => Enqueue(new ForestCalendarCommand(speed));
    internal void QueueFollowTree(int tile, ulong tree) => Enqueue(new ForestCalendarCommand(tile, true, checked((int)tree)));

    void IWorldCommandTarget.ExecuteForestCalendar(ForestCalendarCommand command)
    {
        var next = command.SelectTree ? Calendar with { FollowedTile = command.Value, FollowedTree = command.Tree }
            : Calendar with { Speed = command.Value };
        Calendar = next.Validate(map.Tiles.Count);
    }

    // Sample at the tick boundary. A processor working the followed stem gets the normal calendar
    // until it deposits its load. Changing the requested speed never retimes its crane or wheels.
    internal int EffectiveCalendarSpeed
    {
        get {
            if (Calendar.Speed == 1 || Calendar.FollowedTree == 0) return Calendar.Speed;
            ulong id = (ulong)Calendar.FollowedTree;
            foreach (var machine in Logistics.Machines) {
                if (machine.FollowedTreeInLoad == id && machine.Cargo > 0) return 1;
                if (machine.Kind != ForestMachineKind.Harvester || machine.Tile != Calendar.FollowedTile ||
                    machine.State != ForestMachineState.Felling || machine.HomeRequested) continue;
                if (machine.ProcessorStem?.Id == id) return 1;
                // The first extraction can take place in the same tick as target acquisition.
                // Slow down on arrival if this prescription still contains the living tree.
                if (Logistics.SiteAt(machine.Tile) is not {} site || site.MarkedTrees?.Contains(id) == false ||
                    !forest.IndividualTrees.TryGet(machine.Tile, out var patch)) continue;
                for (int i = 0; i < patch.Count; i++)
                    if (patch.Trees[i].Id == id) return 1;
            }
            return Calendar.Speed;
        }
    }
}
