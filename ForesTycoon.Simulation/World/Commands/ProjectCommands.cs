namespace ForesTycoon;

// Freeze edits when queued. Only the replay factory needs to parse incoming JSON.
internal sealed class SetRuleProjectCommand : IWorldCommand
{
    private readonly string json;
    internal ulong? AppliedTick { get; set; }

    internal SetRuleProjectCommand(RuleProject project)
    {
        SimulationWorld.ValidateRuleProject(project);
        json = project.ToJson();
    }

    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.SetRuleProject, 0, 0, 0, 0, false, json);
}

internal sealed class SetBehaviorsCommand(BehaviorModel model) : IWorldCommand
{
    private readonly string json = new WorldBehaviorPolicy(model, prepareExecutables: false).Document.ToJson();
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.SetBehaviors, 0, 0, 0, 0, false, json);
}

internal sealed class SetTuningCommand(GameTuning tuning) : IWorldCommand
{
    private readonly string json = tuning.ToJson();
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.SetTuning, 0, 0, 0, 0, false, json);
}
