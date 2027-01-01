namespace ForesTycoon;

/// <summary>Opens an element of the development tree, named by its place in <see cref="DevelopmentTree.Nodes"/>.</summary>
sealed record OpenDevelopmentCommand(int Node) : IWorldCommand
{
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.OpenDevelopment, Node, 0, 0, 0, false);
}
