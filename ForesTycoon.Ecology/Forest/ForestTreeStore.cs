using System;
using System.Buffers;
using System.Collections.Generic;

namespace ForesTycoon.Ecology
{
    /// <summary>Sparse per-tile arrays; no managed object per tree. Growth reuses occupied arrays.</summary>
    internal sealed partial class ForestTreeStore
    {
        internal const int PlantingRows = 6;
        internal const int PlantedTreesPerTile = PlantingRows * PlantingRows;
        internal sealed class Patch
        {
            internal ForestTree[] Trees;
            internal int Count;
            internal List<ForestTreeStump> Stumps;
            internal List<ForestDeadTree> DeadTrees;
            internal List<GroundTimber> Logs;
            // Only old snapshots can contain wood without a surviving source record.
            internal float UnattributedTimber;
            internal float Depot {
                get {
                    float total = UnattributedTimber;
                    if (Logs != null) foreach (var log in Logs) total += log.Volume;
                    return total;
                }
            }
            internal void AddLog(ForestTree tree, float? fallAngle = null)
            {
                float volume = ForestTree.Volume(tree.Dimensions);
                if (volume > 0) (Logs ??= new()).Add(new(tree, volume, fallAngle));
            }
            internal float TakeLog(int index, float requested)
            {
                var log = Logs[index];
                float taken = Math.Min(requested, log.Volume);
                if (taken == log.Volume) Logs.RemoveAt(index);
                else Logs[index] = log with { Volume = log.Volume - taken };
                return taken;
            }
            internal ulong Revision;
            internal ulong TopologyRevision;
            internal Patch Copy()
            {
                var copy = new Patch(Count) { Count = Count, UnattributedTimber = UnattributedTimber, Logs = Logs == null ? null : new(Logs), Revision = Revision, TopologyRevision = TopologyRevision,
                    Stumps = Stumps == null ? null : new(Stumps), DeadTrees = DeadTrees == null ? null : new(DeadTrees) };
                Array.Copy(Trees, copy.Trees, Count);
                return copy;
            }
            internal Patch(int capacity) => Trees = new ForestTree[capacity];
        }

        private readonly Dictionary<int, Patch> patches = new();
        // Retain free-slot ordering for exact iteration after a checkpoint and future insertions.
        private readonly List<int> slots = new();
        private readonly Dictionary<int, int> slotOf = new();
        private readonly Stack<int> freeSlots = new();
        internal IEnumerable<KeyValuePair<int, Patch>> Patches => patches;
        private ulong nextId = 1;
        private ulong topologyRevision;
        internal ulong Generation { get; private set; }
        internal IReadOnlyCollection<int> PatchTiles => patches.Keys;
        internal ulong StorageEpoch { get; private set; }
        internal ulong TopologyVersion => topologyRevision;
        internal int TreeCount { get; private set; }
        internal int StateSize => checked((int)nextId);
        internal bool TryGet(int tileId, out Patch patch) => patches.TryGetValue(tileId, out patch);

        internal void Clear()
        {
            StorageEpoch++;
            patches.Clear();
            slots.Clear(); slotOf.Clear(); freeSlots.Clear();
            Generation++;
            nextId = 1;
            TreeCount = 0;
        }

        internal void Create(int tileId, ForestStand stand, double year, int worldSeed, bool planted = false, int? authoredCount = null, ForesTycoon.Rules.EcologyResponseProgram responses = null)
            => SimulationWork.Complete(CreateWork(tileId, stand, year, worldSeed, planted, authoredCount, responses));

        internal IEnumerable<int> CreateWork(int tileId, ForestStand stand, double year, int worldSeed, bool planted = false, int? authoredCount = null, ForesTycoon.Rules.EcologyResponseProgram responses = null, bool mixInitialAges = false)
        {
            if (stand.IsEmpty) yield break;
            if (!patches.TryGetValue(tileId, out Patch patch))
            {
                patches.Add(tileId, patch = new Patch(16));
                int slot = freeSlots.Count > 0 ? freeSlots.Pop() : slots.Count;
                if (slot == slots.Count) slots.Add(tileId); else slots[slot] = tileId;
                slotOf.Add(tileId, slot);
            }
            if (patch.Count != 0) throw new InvalidOperationException("Tile already has living trees.");
            if (planted && patch.Trees.Length < PlantedTreesPerTile) Array.Resize(ref patch.Trees, PlantedTreesPerTile);
            int capacity = ForestTreeGrowth.Capacity(stand.Species);
            var profile = ForestSpeciesProfile.For(stand.Species);
            float stock = Math.Clamp(stand.Biomass / profile.MaximumBiomass, 0, 1);
            int count = authoredCount.HasValue ? Math.Clamp(authoredCount.Value, 1, 128) : Math.Clamp((int)MathF.Round((1 + (capacity - 1) * stand.Maturity) * (0.4f + 0.6f * stock)), 1, capacity);
            int lattice = (int)MathF.Ceiling(MathF.Sqrt(Math.Max(capacity, count)));
            if (planted) { count = PlantedTreesPerTile; lattice = PlantingRows; }
            if (patch.Trees.Length < count) Array.Resize(ref patch.Trees, count); // shrub tiles hold more than 16 stems
            int cellCount = lattice * lattice;
            bool mixedStand = mixInitialAges && !ForestSpeciesTraits.For(stand.Species).Shrub;
            int[] cells = ArrayPool<int>.Shared.Rent(cellCount);
            try
            {
                for (int i = 0; i < cellCount; i++) { cells[i] = i; yield return 1; }
                // Select scattered cells rather than filling every tile row from the same corner.
                for (int i = 1; i < cellCount; i++)
                {
                    int cell = cells[i], previous = i - 1;
                    uint rank = CellRank(cell);
                    while (previous >= 0 && CellRank(cells[previous]) > rank)
                    {
                        cells[previous + 1] = cells[previous];
                        previous--;
                    }
                    cells[previous + 1] = cell;
                    yield return 1;
                }
                for (int i = 0; i < count; i++)
                {
                    uint seed = NextSeed(worldSeed, tileId);
                    int cell = planted ? i : cells[i];
                    float u = (cell % lattice + 0.5f + (planted ? 0 : (Unit(seed) - 0.5f) * 0.7f)) / lattice;
                    float v = (cell / lattice + 0.5f + (planted ? 0 : (Unit(Random(seed)) - 0.5f) * 0.7f)) / lattice;
                    float age = planted ? stand.AgeYears : stand.AgeYears * (0.85f + Unit(Random(seed + 7)) * 0.3f);
                    // Draw cohort and age independently of position and the original stand age.
                    if (mixedStand && Unit(Random(seed + 101)) < .5f) {
                        float youngAge = profile.MatureAgeYears * (.10f + .25f * Unit(Random(seed + 103)));
                        age = Math.Min(age, youngAge);
                    }
                    AppendTree(patch, tileId, stand.Species, u, v, seed, age, year, stand.Health, planted, responses);
                    yield return 1;
                }
            }
            finally { ArrayPool<int>.Shared.Return(cells); }
            patch.Revision++;
            NotifyTopologyChanged(patch);
            uint CellRank(int cell) => Random(unchecked((uint)worldSeed ^ (uint)tileId * 977u ^ (uint)cell * 313u));
        }

        private uint NextSeed(int worldSeed, int tileId) =>
            Random(unchecked((uint)worldSeed ^ (uint)tileId * 977u ^ (uint)nextId * 131u));

        private void AppendTree(Patch patch, int tile, ForestSpecies species, float u, float v, uint seed,
            float age, double year, float health, bool planted, ForesTycoon.Rules.EcologyResponseProgram responses)
        {
            var size = ForestTreeGrowth.Initial(species, age, 1, responses, Unit(Random(seed + 17)), planted);
            patch.Trees[patch.Count++] = new ForestTree(nextId++, tile, species, u, v, seed, year - age, year, size, default, health);
            TreeCount++;
        }

        internal void RecruitIntoGap(Patch patch, int tile, ForestSpecies species, float u, float v, float age,
            double year, float health, int worldSeed, ForesTycoon.Rules.EcologyResponseProgram responses)
        {
            if (patch.Count == patch.Trees.Length) Array.Resize(ref patch.Trees, Math.Min(128, patch.Count * 2));
            uint seed = NextSeed(worldSeed, tile);
            AppendTree(patch, tile, species, u, v, seed, age * (.85f + Unit(Random(seed + 7)) * .3f),
                year, health, false, responses);
            patch.Revision++;
            NotifyTopologyChanged(patch);
        }

        internal void RemoveLiving(Patch patch, int index)
        {
            // Preserve ordering so harvest selection and floating-point sums stay deterministic.
            Array.Copy(patch.Trees, index + 1, patch.Trees, index, patch.Count - index - 1);
            patch.Trees[--patch.Count] = default;
            patch.Revision++;
            NotifyTopologyChanged(patch);
            TreeCount--;
        }

        internal void NotifyTopologyChanged(Patch patch) => patch.TopologyRevision = ++topologyRevision;

        internal void RemoveTile(int id)
        {
            if (!patches.Remove(id, out var patch)) return;
            StorageEpoch++;
            int slot = slotOf[id]; slotOf.Remove(id); slots[slot] = -1; freeSlots.Push(slot);
            TreeCount -= patch.Count;
        }

        internal static uint Random(uint value)
        {
            value ^= value >> 16; value *= 0x7FEB352Du;
            value ^= value >> 15; value *= 0x846CA68Bu;
            return value ^ (value >> 16);
        }
        internal static float Unit(uint value) => (value >> 8) * (1f / 16777216f);
    }
}
