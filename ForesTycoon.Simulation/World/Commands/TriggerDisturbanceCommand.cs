using System;
namespace ForesTycoon
{
    internal enum DisturbanceTrigger : byte { Fire, SnowLoad, ClearEffects }

    /// <summary>Test trigger for natural disturbances; it goes through the journal so replays stay deterministic.</summary>
    internal sealed class TriggerDisturbanceCommand : IWorldCommand
    {
        private readonly DisturbanceTrigger kind;
        private readonly int tile;
        internal TriggerDisturbanceCommand(DisturbanceTrigger kind, int tile)
        {
            if (!Enum.IsDefined(kind) || tile < -1) throw new ArgumentOutOfRangeException(nameof(tile));
            this.kind = kind; this.tile = tile;
        }
        public void Execute(IWorldCommandTarget world) => world.ExecuteDisturbance(kind, tile);
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.TriggerDisturbance, (int)kind, tile, 0, 0, false);
    }
}
