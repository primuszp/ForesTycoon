using System;
using System.Collections.Generic;

namespace ForesTycoon.Ecology
{
    internal readonly record struct ForestClearance(int TileId, ForestSpecies Species, float Volume, float Diameter = 0);
    sealed partial class ForestSystem
    {
        internal bool HasPhysicalObjects(int id) => IndividualTrees.TryGet(id, out var patch)
            && (patch.Count > 0 || patch.Depot > 0 || patch.Stumps?.Count > 0 || patch.DeadTrees?.Count > 0);

        /// <summary>Editor felling leaves the recovered timber on site for the normal extraction chain.</summary>
        internal IEnumerable<int> FellForEditorWork(IEnumerable<int> ids)
        {
            bool changed = false;
            foreach (int id in ids) {
                yield return 1;
                if ((uint)id >= (uint)stands.Length) throw new ArgumentOutOfRangeException(nameof(ids));
                if (!IndividualTrees.TryGet(id, out var patch) || patch.Count == 0 && patch.DeadTrees?.Count is not > 0) continue;
                changed = true;
                while (patch.Count > 0) { FellIndividual(patch, 0); yield return 1; }
                if (patch.DeadTrees != null) {
                    foreach (var dead in patch.DeadTrees) { patch.AddLog(dead.Tree); yield return 1; }
                    patch.DeadTrees.Clear();
                }
                stands[id] = default; MarkResourceArea(id);
            }
            if (!changed) yield break;
            foreach (int unit in RefreshChangedResourceRatesWork(ForestYear, currentConditions: true)) yield return unit;
            CompleteLocalEditRevision();
        }

        internal IEnumerable<int> ClearForConstructionWork(int[] ids, WorkResult<ForestClearance[]> result)
        {
            var wood = new List<ForestClearance>();
            foreach (int id in ids) {
                if ((uint)id >= (uint)stands.Length) throw new ArgumentOutOfRangeException(nameof(ids));
                yield return 1;
                if (!IndividualTrees.TryGet(id, out var patch)) continue;
                if (patch.Logs != null) foreach (var log in patch.Logs) { wood.Add(new(id, log.Tree.Species, log.Volume, log.Tree.Dimensions.Diameter)); yield return 1; }
                if (patch.UnattributedTimber > 0) wood.Add(new(id, patch.Count > 0 ? patch.Trees[0].Species
                    : patch.Stumps?.Count > 0 ? patch.Stumps[0].Felled.Species : ForestSpecies.Spruce, patch.UnattributedTimber));
                for (int i = 0; i < patch.Count; i++) {
                    var tree = patch.Trees[i]; var size = tree.At(ForestYear);
                    wood.Add(new(id, tree.Species, ForestTree.Volume(size), size.Diameter)); yield return 1;
                }
                if (patch.DeadTrees != null) foreach (var dead in patch.DeadTrees) {
                    wood.Add(new(id, dead.Tree.Species, ForestTree.Volume(dead.Tree.Dimensions), dead.Tree.Dimensions.Diameter)); yield return 1;
                }
            }
            foreach (int unit in ClearTerrainTilesWork(ids)) yield return unit;
            result.Value = wood.ToArray();
        }
        /// <summary>Cuts only the trees, standing dead ones too, that are in the way on their tile. With <paramref name="wood"/>
        /// null their logs stay where they fell.</summary>
        internal IEnumerable<int> ClearStemsWork(int[] ids, Func<int, float, float, bool> inTheWay, List<ForestClearance> wood)
        {
            bool changed = false;
            foreach (int id in ids) {
                yield return 1;
                if (!IndividualTrees.TryGet(id, out var patch)) continue;
                bool cut = false;
                for (int i = patch.Count - 1; i >= 0; i--) {
                    var tree = patch.Trees[i];
                    if (!inTheWay(id, tree.U, tree.V)) continue;
                    var size = tree.At(ForestYear);
                    if (wood == null) FellIndividual(patch, i);
                    else {
                        wood.Add(new(id, tree.Species, ForestTree.Volume(size), size.Diameter));
                        IndividualTrees.RemoveLiving(patch, i);
                    }
                    cut = true; yield return 1;
                }
                for (int i = (patch.DeadTrees?.Count ?? 0) - 1; i >= 0; i--) {
                    var dead = patch.DeadTrees[i].Tree;
                    if (!inTheWay(id, dead.U, dead.V)) continue;
                    if (wood == null) patch.AddLog(dead);
                    else wood.Add(new(id, dead.Species, ForestTree.Volume(dead.Dimensions), dead.Dimensions.Diameter));
                    patch.DeadTrees.RemoveAt(i); cut = true; yield return 1;
                }
                if (!cut) continue;
                changed = true;
                stands[id] = patch.Count == 0 ? default : IndividualStand(id, ForestYear);
                MarkResourceArea(id);
            }
            if (!changed) yield break;
            foreach (int unit in RefreshChangedResourceRatesWork(ForestYear, currentConditions: true)) yield return unit;
            CompleteLocalEditRevision();
        }

        /// <summary>Road edits only remove forest on cells that actually became unavailable.</summary>
        internal void RefreshHabitat(ReadOnlySpan<int> changedTiles)
        {
            foreach (int id in changedTiles)
                if ((uint)id >= (uint)stands.Length) throw new ArgumentOutOfRangeException(nameof(changedTiles));
            List<int> unavailable = new();
            foreach (int id in changedTiles)
                if (!habitat.CanSupportForest(id)) unavailable.Add(id);
            ClearTerrainTiles(unavailable.ToArray());
        }

        /// <summary>Terraforming destroys vegetation on changed cells without harvesting or advancing growth.</summary>
        internal void ClearTerrainTiles(ReadOnlySpan<int> changedTiles) => SimulationWork.Complete(ClearTerrainTilesWork(changedTiles.ToArray()));

        internal IEnumerable<int> ClearTerrainTilesWork(int[] changedTiles)
        {
            // Validate the entire request before modifying any state.
            foreach (int id in changedTiles)
                { if ((uint)id >= (uint)stands.Length) throw new ArgumentOutOfRangeException(nameof(changedTiles)); yield return 1; }
            List<int> removed = null;
            bool plantationChanged = false;
            foreach (int id in changedTiles)
            {
                yield return 1;
                bool hasPatch = IndividualTrees.TryGet(id, out _);
                bool hasPlantation = plantations.Remove(id);
                plantationChanged |= hasPlantation;
                if (!hasPatch && !hasPlantation) continue;
                IndividualTrees.RemoveTile(id);
                stands[id] = default;
                (removed ??= new()).Add(id);
            }
            if (removed == null) yield break;
            if (plantationChanged) PlantationRevision++;
            // Repair next month's prediction locally. Surviving trees retain their exact current
            // dimensions, anchors, health, seeds and growth rates until the next simulation boundary.
            ulong before = Revision;
            Revision++; EditRevision++;
            foreach (int unit in monthlyPreparation.InvalidateLocalWork(habitat, before, Revision, (month + 1) / 12.0, removed)) yield return unit;
            foreach (int unit in RecalculateStatisticsWork()) yield return unit;
        }
    }
}
