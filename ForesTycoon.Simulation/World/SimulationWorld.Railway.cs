using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace ForesTycoon;

internal sealed record RailBuildCommand(RailPlan Plan) : IWorldCommand
{
    public void Execute(IWorldCommandTarget world) => world.ExecuteRailBuild(Plan);
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.RailBuild, Plan.From, Plan.To,
        0, 0, false, JsonSerializer.Serialize(Plan));
}

internal sealed record RailServiceCommand(int From, bool Running) : IWorldCommand
{
    public void Execute(IWorldCommandTarget world) => world.ExecuteRailService(From, Running);
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.RailService, From, 0, 0, 0, Running);
}

partial class SimulationWorld
{
    internal void QueueRailBuild(RailPlan plan) => Enqueue(new RailBuildCommand(plan with { Tiles = plan.Tiles.ToArray() }));
    internal void QueueRailService(int from, bool running) => Enqueue(new RailServiceCommand(from, running));
    void IWorldCommandTarget.ExecuteRailBuild(RailPlan plan) => ExecuteCommandSynchronously(new RailBuildCommand(plan));
    void IWorldCommandTarget.ExecuteRailService(int from, bool running) => ExecuteCommandSynchronously(new RailServiceCommand(from, running));

    private IEnumerable<int> BuildRailwayWork(RailPlan approved)
    {
        var updated = new WorkResult<RailPlan>();
        foreach (int unit in Logistics.PlanRailwayWork(approved.From, approved.To, updated)) yield return unit;
        var current = updated.Value;
        if (current.Problem != null || approved.Problem != null || current.Cost != approved.Cost ||
            approved.Tiles == null || !current.Tiles.SequenceEqual(approved.Tiles)) {
            Logistics.Status = current.Problem ?? "A nyomvonal vagy az ár megváltozott. Tervezd újra a kisvasutat.";
            yield break;
        }
        if (!CanPay(current.Cost)) { Logistics.Status = Economy.NoFunds; yield break; }
        Logistics.AddRailway(current);
        Expenses += current.Cost;
    }
}
