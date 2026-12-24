using System;
using System.Collections.Generic;

namespace ForesTycoon.Ecology
{
    internal readonly record struct ForestPlantation(int AreaId, ForestSpecies Species, double PlantedYear, int InitialTrees, int LastCareYear = 0,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ulong? FirstTreeId = null)
    {
        internal bool Contains(ForestTree tree) => tree.Species == Species && (FirstTreeId is { } first
            ? tree.Id >= first && tree.Id - first < (ulong)InitialTrees
            : Math.Abs(tree.BirthYear - (PlantedYear - ForestSystem.PlantingAge)) < 1e-6);
    }
    internal readonly record struct PlantationStatus(ForestPlantation Plantation, int Living, int Dead, ForestResources Resources);
    sealed partial class ForestSystem
    {
        private readonly Dictionary<int, ForestPlantation> plantations = new();
        private int nextPlantationId = 1;
        internal ulong PlantationRevision { get; private set; }
        internal int PlantationTileCount => plantations.Count;
        internal int AllocatePlantationId() => nextPlantationId++;
        internal bool TryGetPlantation(int tileId, out ForestPlantation plantation) => plantations.TryGetValue(tileId, out plantation);
        internal void FinishPlantingArea(int areaId) => SimulationWork.Complete(FinishPlantingAreaWork(areaId));

        internal IEnumerable<int> FinishPlantingAreaWork(int areaId)
        {
            foreach (var entry in plantations)
                { if (entry.Value.AreaId == areaId) MarkResourceArea(entry.Key); yield return 1; }
            foreach (int unit in RefreshChangedResourceRatesWork(ForestYear, currentConditions: true)) yield return unit;
        }
        internal bool CareDue(int tile, out ForestPlantation planting) =>
            plantations.TryGetValue(tile, out planting) &&
            Gameplay.Evaluate("forest.careAllow", ForestYear - planting.PlantedYear,
                planting.LastCareYear == 1 + (int)Math.Floor(ForestYear) ? 1 : 0) >= .5;

        internal IEnumerable<int> TendPlantationWork(int[] tiles, WorkResult<int> tended, Func<int, bool> affordable = null)
        {
            double year = ForestYear;
            if (!new ForestWorkCalendar(year).Allows(Gameplay, "forest.careSeason")) yield break;
            int season = 1 + (int)Math.Floor(year);
            foreach (int tile in tiles) {
                yield return 1;
                if (!CareDue(tile, out var planting) || !IndividualTrees.TryGet(tile, out var patch)) continue;
                if (affordable?.Invoke(tended.Value) == false) break;
                bool living = false;
                for (int i = 0; i < patch.Count; i++) {
                    yield return 1;
                    var tree = patch.Trees[i];
                    if (!planting.Contains(tree)) continue;
                    living = true;
                    var settled = SettleIndividual(tree, year);
                    patch.Trees[i] = settled with { Health = (float)Gameplay.Evaluate("forest.careHealth", settled.Health),
                        StressYears = (float)Gameplay.Evaluate("forest.careStress", settled.StressYears) };
                }
                if (!living) continue;
                plantations[tile] = planting with { LastCareYear = season };
                NotifyCompetitionRuleEdit(tile);
                tended.Value++;
            }
            if (tended.Value == 0) yield break;
            foreach (int unit in CompleteRuleEditsWork(year)) yield return unit;
            PlantationRevision++;
            EditRevision++;
        }
        private void ClearPlantations() { plantations.Clear(); nextPlantationId = 1; PlantationRevision++; }
        internal bool TryGetPlantationStatus(int tileId, out PlantationStatus status)
        {
            status = default;
            if (!plantations.TryGetValue(tileId, out var plantation)) return false;
            int count = 0, dead = 0; float light = 0, water = 0, space = 0;
            if (IndividualTrees.TryGet(tileId, out var patch))
            {
                count = patch.Count; dead = patch.DeadTrees?.Count ?? 0;
                for (int i = 0; i < count; i++)
                {
                    light += patch.Trees[i].Resources.Light; water += patch.Trees[i].Resources.Water; space += patch.Trees[i].Resources.Space;
                }
            }
            status = new(plantation, count, dead, count > 0 ? new(light / count, water / count, space / count) : default);
            return true;
        }
    }
}
