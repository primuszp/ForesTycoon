namespace ForesTycoon;

internal interface IWorldCommand
{
    WorldCommandRecord ToRecord(ulong tick);
}
