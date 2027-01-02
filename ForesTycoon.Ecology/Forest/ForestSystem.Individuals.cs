using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace ForesTycoon.Ecology
{
    sealed partial class ForestSystem
    {
        internal ForestTreeStore IndividualTrees { get; } = new();
        /// <summary>The resource snapshot shared by individual-tree growth.</summary>
        private ForestCompetition competition = new();
        private readonly ForestMonthlyPreparation monthlyPreparation = new();
        internal int LastMonthlyPreparedTrees { get; private set; }
        internal bool ProfileMonthlyWork { get; set; }
        internal ForestMonthProfile LastMonthProfile { get; private set; }
        internal int LastPreparationSnapshotPatches => monthlyPreparation.LastStepSnapshotPatches;
        internal int LastPreparationResourcePatches => monthlyPreparation.LastStepResourcePatches;
        internal IEnumerable<int> FinishBackgroundWork()
        {
            foreach (int unit in competition.FinishQueriesWork()) yield return unit;
            foreach (int unit in monthlyPreparation.FinishQueriesWork()) yield return unit;
        }
        private void CompleteLocalEditRevision()
        {
            ulong before = Revision;
            Revision++; EditRevision++;
            monthlyPreparation.AcceptLocalRevision(before, Revision);
        }
        internal void PrepareNextMonthStep() => SimulationWork.Complete(PrepareNextMonthWork());
        internal IEnumerable<int> PrepareNextMonthWork() => Environment == null ? Array.Empty<int>()
            : monthlyPreparation.AdvanceWork(habitat, IndividualTrees, Revision, (month + 1) / 12.0, SecondsUntilMonth, Responses);
        private readonly HashSet<int> changedResourceTiles = new();
        private readonly HashSet<int> changedResourceSources = new();
        internal double ForestYear => month / 12.0 + accumulatedSeconds / secondsPerYear;
        internal int IndividualTreeCount => IndividualTrees.TreeCount;
        private double currentYearGrowth, lastYearGrowth;
        /// <summary>Host-owned monthly rules, resumed inside the same logical forest month. No native fallback.</summary>
        internal Func<double, double, IEnumerable<int>> MonthlyRules { get; set; }
        internal float SiteFitness(ForestSpecies species, int tile) => Suitability(species, tile);
        internal Func<int, double, IEnumerable<int>> GrowthRules { get; set; }
        private IEnumerable<int> RefreshGrowthWork(int id, ForestTreeStore.Patch patch, double year) {
            for (int i = 0; i < patch.Count; i++) {
                patch.Trees[i] = SettleIndividual(patch.Trees[i], year) with { AnnualGrowth = default };
                yield return 1;
            }
            if (GrowthRules != null) foreach (int unit in GrowthRules(id, year)) yield return unit;
            patch.Revision++;
        }
        internal void SetIndividualRate(int tile, int index, double year, Func<ForestTreeDimensions, ForestTreeDimensions> change) {
            if (!IndividualTrees.TryGet(tile, out var p)) return;
            var tree = SettleIndividual(p.Trees[index], year);
            p.Trees[index] = tree with { AnnualGrowth = change(tree.AnnualGrowth) }; p.Revision++;
        }
        internal void KillIndividual(int tile, int index, double year)
        {
            if (!IndividualTrees.TryGet(tile, out var patch) || (uint)index >= patch.Count) return;
            var tree = SettleIndividual(patch.Trees[index], year);
            if (observingMonthlyRules) ObserveDeath(tree, year);
            (patch.DeadTrees ??= new()).Add(new(tree with { AnnualGrowth = default, Health = 0 }, year));
            IndividualTrees.RemoveLiving(patch, index);
            MarkResourceArea(tile);
        }
        // An event rule can end while the forest day is suspended inside the same refresh: that one goes on and covers its tiles.
        private bool refreshingResources;
        internal IEnumerable<int> CompleteRuleEditsWork(double year) => refreshingResources ? [] : RefreshChangedResourceRatesWork(year, currentConditions: true);
        internal void NotifyCompetitionRuleEdit(int tile)
        {
            if (IndividualTrees.TryGet(tile, out var patch)) patch.Revision++;
            MarkResourceArea(tile);
        }
        internal float LastAnnualGrowthCubicMetres => (float)lastYearGrowth;
        // Diagnostic fixtures only. Normal edits go through planting/harvest operations.
        internal void NotifyIndividualVisualEdit() {
            foreach (var entry in IndividualTrees.Patches) IndividualTrees.NotifyTopologyChanged(entry.Value);
            Revision++; EditRevision++;
        }

        private void InitializeIndividuals() => SimulationWork.Complete(InitializeIndividualsWork());

        private IEnumerable<int> InitializeIndividualsWork(bool mixInitialAges = false)
        {
            ObservationReset?.Invoke();
            monthlyPreparation.Clear();
            currentYearGrowth = lastYearGrowth = 0;
            IndividualTrees.Clear();
            ClearPlantations(); competition.Clear(); changedResourceTiles.Clear(); changedResourceSources.Clear();
            for (int id = 0; id < stands.Length; id++)
                { foreach (int unit in IndividualTrees.CreateWork(id, stands[id], ForestYear, habitat.Seed, responses: Responses, mixInitialAges: mixInitialAges)) yield return unit; yield return 1; }
            for (int id = 0; id < stands.Length; id++) { stands[id] = IndividualStand(id, ForestYear); yield return 1; }
            foreach (int unit in competition.SnapshotWork(habitat, IndividualTrees, ForestYear)) yield return unit;
            foreach (var entry in IndividualTrees.Patches) foreach (int unit in UpdateIndividualRatesWork(entry.Key, entry.Value, ForestYear)) yield return unit;
            foreach (int unit in monthlyPreparation.ReserveLikeWork(competition)) yield return unit;
        }

        private ForestStand IndividualStand(int id, double year)
        {
            if (!IndividualTrees.TryGet(id, out var patch) || patch.Count == 0) return default;
            float age = 0, health = 0, volume = 0;
            for (int i = 0; i < patch.Count; i++)
            {
                var tree = patch.Trees[i];
                age += tree.Age(year); health += tree.Health; volume += ForestTree.Volume(tree.At(year));
            }
            return new(patch.Trees[0].Species, age / patch.Count, volume / 100, health / patch.Count);
        }

        internal float AvailableTimber(int id, IReadOnlySet<ulong> marked = null)
        {
            if (!IndividualTrees.TryGet(id, out var patch)) return 0;
            float volume = patch.Depot;
            for (int i = 0; i < patch.Count; i++)
                if (marked == null || marked.Contains(patch.Trees[i].Id))
                    volume += ForestTree.Volume(patch.Trees[i].At(ForestYear));
            return volume;
        }

        // A mixed tile can disperse each resident species independently, including its understorey.
        private static IEnumerable<int> CollectSpeciesSourcesWork(ForestTreeStore.Patch patch, double year, WorkResult<SeedSource[]> result)
        {
            var groups = new Dictionary<ForestSpecies, (int Count, int Mature, float Age, float Volume, float Health, float Best)>();
            for (int i = 0; i < patch.Count; i++) {
                yield return 1;
                var tree = patch.Trees[i];
                groups.TryGetValue(tree.Species, out var group);
                group.Count++;
                float age = tree.Age(year);
                group.Age += age;
                group.Volume += ForestTree.Volume(tree.At(year));
                group.Health += tree.Health;
                if (age >= ForestSpeciesProfile.For(tree.Species).MatureAgeYears) {
                    group.Mature++;
                    group.Best = Math.Max(group.Best, tree.Health);
                }
                groups[tree.Species] = group;
            }
            var sources = new SeedSource[groups.Count];
            int index = 0;
            foreach (var (species, group) in groups) {
                var stand = new ForestStand(species, group.Age / group.Count, group.Volume / 100, group.Health / group.Count);
                sources[index++] = new(stand, group.Mature, group.Best);
            }
            result.Value = sources;
        }

        private IEnumerable<int> UpdateIndividualRatesWork(int id, ForestTreeStore.Patch patch, double year, SeedSource[] seedSources = null, bool currentConditions = false)
        {
            float radiation = Environment != null ? (float)(currentConditions ? Environment.Radiation : Environment.PeriodRadiation) : 1;
            ForestSpecies siteSpecies = ForestSpecies.None;
            int matureCount = 0;
            bool mixed = false;
            float water = 0, matureAge = 0, bestMatureHealth = 0;
            for (int i = 0; i < patch.Count; i++)
            {
                yield return 1;
                ForestTree tree = patch.Trees[i];
                if (siteSpecies != tree.Species)
                {
                    mixed |= i > 0;
                    siteSpecies = tree.Species;
                    if (seedSources != null) matureAge = ForestSpeciesProfile.For(siteSpecies).MatureAgeYears;
                    water = Environment != null
                        ? (float)(currentConditions ? Environment.CurrentWaterFactor(id, tree.Species) : Environment.GrowthFactor(id, tree.Species))
                        : (float)Responses.WaterFactor(habitat.GetMoisture(id), 0, ForestSpeciesTraits.For(tree.Species).DrySensitivity);
                }
                if (seedSources != null && tree.Age(year) >= matureAge)
                {
                    matureCount++;
                    bestMatureHealth = Math.Max(bestMatureHealth, tree.Health);
                }
                ForestResources resources = default;
                ForestBoundaryGeometry geometry = default;
                bool cached = seedSources != null && !currentConditions && Environment != null
                    && monthlyPreparation.TryGet(Revision, year, id, i, tree.Id, water, radiation, out resources, out geometry, Responses);
                if (cached)
                {
                    LastMonthlyPreparedTrees++;
                    currentYearGrowth += geometry.VolumeIncrement;
                    tree = tree with { Dimensions = geometry.Dimensions, AnchorYear = year };
                }
                else
                {
                    tree = SettleIndividual(tree, year);
                    var loads = new WorkResult<ForestCompetitionLoads>();
                    foreach (int unit in competition.EvaluateLoadsWork(habitat, tree, year, loads, Responses)) yield return unit;
                    resources = ForestCompetition.Resolve(loads.Value, water, radiation, Responses);
                }
                tree = tree with { Resources = resources };
                patch.Trees[i] = tree;

            }
            if (seedSources != null) {
                SeedSource[] groups = null;
                if (mixed) {
                    var result = new WorkResult<SeedSource[]>();
                    foreach (int unit in CollectSpeciesSourcesWork(patch, year, result)) yield return unit;
                    groups = result.Value;
                }
                seedSources[id] = new(stands[id], matureCount, bestMatureHealth, groups);
            }
            else foreach (int unit in RefreshGrowthWork(id, patch, year)) yield return unit;
            patch.Revision++;
        }

        internal void RefreshEnvironmentRates() => SimulationWork.Complete(RefreshEnvironmentRatesWork());
        internal IEnumerable<int> RefreshEnvironmentRatesWork()
        {
            foreach (int unit in competition.SnapshotWork(habitat, IndividualTrees, ForestYear)) yield return unit;
            foreach (var entry in IndividualTrees.Patches)
                foreach (int unit in UpdateIndividualRatesWork(entry.Key, entry.Value, ForestYear, currentConditions: true)) yield return unit;
            Revision++;
        }

        private void MarkResourceArea(int tileId)
        {
            if (!changedResourceSources.Add(tileId)) return;
            changedResourceTiles.Add(tileId);
            Span<int> first = stackalloc int[4], second = stackalloc int[4];
            int count = habitat.GetAdjacentTileIds(tileId, first);
            for (int i = 0; i < count; i++)
            {
                changedResourceTiles.Add(first[i]);
                int neighbours = habitat.GetAdjacentTileIds(first[i], second);
                for (int j = 0; j < neighbours; j++) changedResourceTiles.Add(second[j]);
            }
        }

        private void RefreshChangedResourceRates(double year, bool currentConditions) => SimulationWork.Complete(RefreshChangedResourceRatesWork(year, currentConditions));

        private IEnumerable<int> RefreshChangedResourceRatesWork(double year, bool currentConditions)
        {
            if (changedResourceTiles.Count == 0) yield break;
            refreshingResources = true;
            try {
                ulong before = Revision;
                foreach (int unit in competition.SnapshotAffectedWork(habitat, IndividualTrees, year, changedResourceTiles)) yield return unit;
                foreach (int id in changedResourceTiles)
                    if (IndividualTrees.TryGet(id, out var patch))
                    {
                        foreach (int work in UpdateIndividualRatesWork(id, patch, year, currentConditions: currentConditions)) yield return work;
                        stands[id] = IndividualStand(id, year);
                    }
                foreach (int unit in RecalculateStatisticsWork()) yield return unit;
                Revision++;
                foreach (int unit in monthlyPreparation.InvalidateLocalWork(habitat, before, Revision, (month + 1) / 12.0, changedResourceTiles)) yield return unit;
                changedResourceTiles.Clear(); changedResourceSources.Clear();
            } finally { refreshingResources = false; }
        }
        private IEnumerable<int> StepIndividualMonthWork()
        {
            long started = ProfileMonthlyWork ? Stopwatch.GetTimestamp() : 0;
            LastMonthlyPreparedTrees = 0;
            double year = month / 12.0;
            // Close all growth intervals first. Competition reads a common immutable tile snapshot.
            foreach (var entry in IndividualTrees.Patches) {
                stands[entry.Key] = monthlyPreparation.TryGetStand(Revision, year, entry.Key, out var preparedStand)
                    ? preparedStand : IndividualStand(entry.Key, year);
                yield return 1;
            }
            long closed = ProfileMonthlyWork ? Stopwatch.GetTimestamp() : 0;
            if (!monthlyPreparation.PublishSnapshot(Revision, year, ref competition))
                foreach (int work in competition.SnapshotWork(habitat, IndividualTrees, year)) yield return work;
            // Immutable source stands prevent newborns and later mortality from changing this month's seed supply.
            var seedSources = new SeedSource[stands.Length];
            long seeded = ProfileMonthlyWork ? Stopwatch.GetTimestamp() : 0;
            foreach (var entry in IndividualTrees.Patches)
                foreach (int work in UpdateIndividualRatesWork(entry.Key, entry.Value, year, seedSources)) yield return work;
            if (MonthlyRules != null) {
                observingMonthlyRules = MonthlyTreeObserved != null;
                try { foreach (int work in MonthlyRules(YearsPerStep, year)) yield return work; }
                finally { observingMonthlyRules = false; }
            }
            if (MonthlyTreeObserved != null)
                foreach (int work in ObserveTreesWork(year)) yield return work;
            foreach (var entry in IndividualTrees.Patches)
                foreach (int unit in RefreshGrowthWork(entry.Key, entry.Value, year)) yield return unit;
            long grown = ProfileMonthlyWork ? Stopwatch.GetTimestamp() : 0;
            foreach (int work in RegenerateWork(seedSources, year)) yield return work;
            foreach (int work in RefreshChangedResourceRatesWork(year, currentConditions: false)) yield return work;
            foreach (var entry in IndividualTrees.Patches) { stands[entry.Key] = IndividualStand(entry.Key, year); yield return 1; }
            foreach (int work in RecalculateStatisticsWork()) yield return work;
            if (month % 12 == 0)
            {
                lastYearGrowth = currentYearGrowth;
                currentYearGrowth = 0;
            }
            Revision++;
            ObservationMonthClosed?.Invoke(month);
            if (ProfileMonthlyWork)
                LastMonthProfile = new(Stopwatch.GetElapsedTime(started, closed).TotalMilliseconds,
                    Stopwatch.GetElapsedTime(closed, seeded).TotalMilliseconds,
                    Stopwatch.GetElapsedTime(seeded, grown).TotalMilliseconds,
                    Stopwatch.GetElapsedTime(grown).TotalMilliseconds);
        }

        private ForestTree SettleIndividual(ForestTree tree, double year)
        {
            ForestTree settled = tree.Settle(year);
            currentYearGrowth += Math.Max(0, ForestTree.Volume(settled.Dimensions) - ForestTree.Volume(tree.Dimensions));
            return settled;
        }

        private void FellIndividual(ForestTreeStore.Patch patch, int index, float? fallAngle = null, float carryX = 0, float carryY = 0)
        {
            ForestTree tree = SettleIndividual(patch.Trees[index], ForestYear) with { AnnualGrowth = default };
            patch.AddLog(tree, fallAngle, carryX, carryY);
            (patch.Stumps ??= new List<ForestTreeStump>()).Add(new(tree, ForestYear));
            IndividualTrees.RemoveLiving(patch, index);
        }

        private float ExtractIndividualTimber(int id, float requested)
        {
            var result = new WorkResult<float>();
            SimulationWork.Complete(ExtractTimberWork(id, requested, result));
            return result.Value;
        }
        // Keep only cells touched by a cut or pickup. Terrain draws the completed harvest until the
        // world publishes its machine loads, stacks and mill stock in the same non-yielding step.
        private Dictionary<int, ForestTreeStore.Patch> harvestBefore;
        private bool stagingHarvest;
        private ulong beforeRevision, beforeEditRevision;
        internal ulong PresentedForestRevision => stagingHarvest ? beforeRevision : Revision;
        internal ulong PresentedEditRevision => stagingHarvest ? beforeEditRevision : EditRevision;
        internal void BeginHarvestPresentation()
        {
            beforeRevision = Revision; beforeEditRevision = EditRevision; stagingHarvest = true;
        }
        internal void EndHarvestPresentation() { harvestBefore?.Clear(); stagingHarvest = false; }
        internal bool TryGetPresentedPatch(int tile, out ForestTreeStore.Patch patch)
        {
            if (harvestBefore != null && harvestBefore.TryGetValue(tile, out patch)) return true;
            return IndividualTrees.TryGet(tile, out patch);
        }
        private void PreserveHarvestPatch(int tile, ForestTreeStore.Patch patch)
        {
            if (!stagingHarvest) return;
            harvestBefore ??= new();
            if (!harvestBefore.ContainsKey(tile)) harvestBefore.Add(tile, patch.Copy());
        }

        internal bool CanFell(ForestTree tree)
        {
            var size = tree.At(ForestYear);
            return Gameplay.Evaluate("forest.fellAllow", tree.Age(ForestYear), size.Height, size.Diameter, (int)tree.Species) >= .5;
        }

        /// <summary>True while the world's forest day is suspended mid-walk over the tree lists: no stem may move.</summary>
        internal Func<bool> StructureHeld { get; set; }

        // A live processor cuts one named tree, leaving all its wood in a ground log until feeding starts.
        internal IEnumerable<int> CutStemWork(int id, ulong target, IReadOnlySet<ulong> marked, float fallAngle, WorkResult<bool> cut, float carryX = 0, float carryY = 0)
        {
            if (StructureHeld?.Invoke() == true || !IndividualTrees.TryGet(id, out var patch) ||
                marked != null && !marked.Contains(target)) yield break;
            for (int i = 0; i < patch.Count; i++) {
                yield return 1;
                var tree = patch.Trees[i];
                if (tree.Id != target || !CanFell(tree)) continue;
                PreserveHarvestPatch(id, patch);
                FellIndividual(patch, i, fallAngle, carryX, carryY);
                yield return 1;
                foreach (int unit in RefreshFellingWork(id)) yield return unit;
                cut.Value = true;
                yield break;
            }
        }

        private IEnumerable<int> RefreshFellingWork(int id)
        {
            stands[id] = IndividualStand(id, ForestYear);
            MarkResourceArea(id);
            foreach (int unit in RefreshChangedResourceRatesWork(ForestYear, currentConditions: true)) yield return unit;
            CompleteLocalEditRevision();
        }

        internal IEnumerable<int> ExtractTimberWork(int id, float requested, WorkResult<float> result, IReadOnlySet<ulong> marked = null, ulong? target = null)
        {
            // The machine extracts nothing this tick and tries again on the next one.
            if (StructureHeld?.Invoke() == true) yield break;
            if (requested <= 0 || !IndividualTrees.TryGet(id, out var patch)) yield break;
            // Bulk harvest callers drain logs in felling order. A processor works one named stem per stroke.
            bool felled = false;
            float loaded = 0;
            while (loaded < requested) {
                int logIndex = patch.Logs?.FindIndex(log => !target.HasValue || log.Tree.Id == target) ?? -1;
                if (logIndex >= 0) {
                    PreserveHarvestPatch(id, patch);
                    loaded += patch.TakeLog(logIndex, requested - loaded);
                    if (target.HasValue) break;
                    continue;
                }
                if (patch.UnattributedTimber > 0 && (!target.HasValue || target == 0)) {
                    PreserveHarvestPatch(id, patch);
                    float taken = Math.Min(requested - loaded, patch.UnattributedTimber);
                    patch.UnattributedTimber -= taken;
                    loaded += taken;
                    if (target.HasValue) break;
                    continue;
                }
                int candidate = -1;
                for (int i = 0; i < patch.Count; i++) {
                    yield return 1;
                    var tree = patch.Trees[i];
                    if (target.HasValue && tree.Id != target || marked != null && !marked.Contains(tree.Id)) continue;
                    if (CanFell(tree)) { candidate = i; break; }
                }
                if (candidate < 0) break;
                PreserveHarvestPatch(id, patch);
                FellIndividual(patch, candidate);
                felled = true;
                yield return 1;
            }
            if (felled) foreach (int unit in RefreshFellingWork(id)) yield return unit;
            result.Value = loaded;
        }

        private ForestryActionResult HarvestIndividuals(int id, out ForestHarvest harvest)
        {
            harvest = default;
            if ((uint)id >= (uint)stands.Length) return ForestryActionResult.InvalidTile;
            if (!IndividualTrees.TryGet(id, out var patch) || patch.Count == 0) return ForestryActionResult.NoForest;
            ForestStand stand = IndividualStand(id, ForestYear);
            for (int i = 0; i < patch.Count; i++) {
                var tree = patch.Trees[i]; var size = tree.At(ForestYear);
                if (Gameplay.Evaluate("forest.fellAllow", tree.Age(ForestYear), size.Height, size.Diameter, (int)tree.Species) < .5) return ForestryActionResult.NoForest;
            }
            float volume = AvailableTimber(id);
            while (patch.Count > 0) FellIndividual(patch, 0);
            // Immediate harvest transfers the depot directly to its caller.
            patch.Logs?.Clear();
            patch.UnattributedTimber = 0;
            harvest = new(stand.Species, stand.AgeYears, volume);
            stands[id] = default;
            MarkResourceArea(id); RefreshChangedResourceRates(ForestYear, currentConditions: true);
            CompleteLocalEditRevision();
            return ForestryActionResult.Harvested;
        }
    }
}
