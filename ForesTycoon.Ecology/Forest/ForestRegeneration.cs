using System;
using System.Collections.Generic;
using ForesTycoon.Rules;

namespace ForesTycoon.Ecology;

sealed partial class ForestSystem
{
    private readonly record struct SeedSource(ForestStand Stand, int MatureCount, float BestMatureHealth,
        SeedSource[] SpeciesSources = null);
    private readonly record struct Microsite(bool Suitable, float U, float V);

    private IEnumerable<int> EvaluateMicrositeWork(int tile, double year, ForestSpecies species, WorkResult<Microsite> result)
    {
        // All species compete for the same location and germination draw on this tile this month.
        uint point = Hash(habitat.Seed, tile, month ^ (1UL << 32));
        float u = ForestTreeStore.Unit(ForestTreeStore.Random(point ^ 0x2545F491U));
        float v = ForestTreeStore.Unit(ForestTreeStore.Random(point ^ 0x19A6BD27U));
        var cell = habitat.GetForestTileGeometry(tile);
        float x = cell.X + u * cell.Width, y = cell.Y + v * cell.Height;
        foreach (int neighbour in competition.NeighbourTiles(habitat, tile).ToArray()) {
            if (!IndividualTrees.TryGet(neighbour, out var patch)) continue;
            var bounds = habitat.GetForestTileGeometry(neighbour);
            for (int i = 0; i < patch.Count; i++) {
                yield return 1;
                var tree = patch.Trees[i];
                float dx = bounds.X + tree.U * bounds.Width - x, dy = bounds.Y + tree.V * bounds.Height - y;
                if (dx * dx + dy * dy < .25f) yield break;
            }
        }
        var size = ForestTreeGrowth.Initial(species, 1f / 12, 1, Responses);
        var probe = new ForestTree(ulong.MaxValue, tile, species, u, v, point, year - 1d / 12, year, size, default, .65f);
        var loads = new WorkResult<ForestCompetitionLoads>();
        foreach (int unit in competition.EvaluateLoadsWork(habitat, probe, year, loads, Responses)) yield return unit;
        var resources = ForestCompetition.Resolve(loads.Value, (float)(Environment?.GrowthFactor(tile, species) ?? 1),
            (float)(Environment?.PeriodRadiation ?? 1), Responses);
        float cutoff = .4f - .2f * ForestSpeciesProfile.For(species).ShadeTolerance;
        result.Value = new(resources.LightResponse(species, Responses) >= cutoff && resources.Space >= cutoff, u, v);
    }

    // Probe one actual opening each month. Its position is stable across months, so a new
    // seedling occupies the opening even before its crown becomes large enough to shade it.
    private bool TryFindGap(int tile, ForestTreeStore.Patch patch, double year, out float u, out float v)
    {
        u = v = 0;
        int stumps = patch.Stumps?.Count ?? 0, gaps = stumps + (patch.DeadTrees?.Count ?? 0);
        if (gaps == 0) return false;
        int index = (int)((month + (uint)tile) % (ulong)gaps);
        var former = index < stumps ? patch.Stumps[index].Felled : patch.DeadTrees[index - stumps].Tree;
        var cell = habitat.GetForestTileGeometry(tile);
        // Establish beside the former stem. Use metric distances on rectangular tiles.
        u = Math.Clamp(former.U + (ForestTreeStore.Unit(former.Seed) - .5f) / cell.Width, 0, 1);
        v = Math.Clamp(former.V + (ForestTreeStore.Unit(ForestTreeStore.Random(former.Seed)) - .5f) / cell.Height, 0, 1);
        for (int i = 0; i < patch.Count; i++) {
            var tree = patch.Trees[i];
            float dx = (u - tree.U) * cell.Width, dy = (v - tree.V) * cell.Height;
            float radius = Math.Max(.5f, tree.At(year).CrownRadius);
            if (dx * dx + dy * dy <= radius * radius) return false;
        }
        return true;
    }

    private IEnumerable<int> RegenerateWork(SeedSource[] sources, double year)
    {
        int[] neighbors = new int[MaximumNeighbours + 1];
        var sites = new Dictionary<ForestSpecies, Microsite>();
        for (int tile = 0; tile < sources.Length; tile++)
        {
            yield return 1;
            IndividualTrees.TryGet(tile, out var patch);
            bool occupied = patch != null && patch.Count > 0;
            float gapU = 0, gapV = 0;
            if (occupied && patch.Count >= 128) continue;
            bool hasGap = occupied && TryFindGap(tile, patch, year, out gapU, out gapV);
            if (!occupied && !stands[tile].IsEmpty) continue;
            if (!habitat.CanPlantForest(tile)) continue; // nor in the lane of a trail
            int count = habitat.GetAdjacentTileIds(tile, neighbors.AsSpan(0, MaximumNeighbours));
            float biomass = 0;
            for (int n = 0; n < count; n++) { biomass += sources[neighbors[n]].Stand.Biomass; yield return 1; }
            var query = new ForestRegenerationInputs {
                NeighborBiomass = count == 0 ? 0 : biomass / count, Moisture = habitat.GetMoisture(tile),
                Fertility = habitat.GetSoilProperties(tile).Fertility, Elevation = habitat.GetNormalizedElevation(tile),
                Radiation = Environment?.PeriodRadiation ?? 1, Years = YearsPerStep,
                Random = UnitFloat(Hash(habitat.Seed, tile, month))
            };
            query = query with { Crowding = Responses.Regeneration("forest.seedCrowding", query) };
            double supply = 0, best = 0;
            ForestSpecies selected = ForestSpecies.None;
            ForestRegenerationInputs selectedQuery = default;
            // The local overstorey can also supply seeds to this tile.
            if (occupied) neighbors[count++] = tile;
            sites.Clear();
            Microsite selectedSite = default;
            for (int n = 0; n < count; n++)
            {
                yield return 1;
                var tileSource = sources[neighbors[n]];
                var groups = tileSource.SpeciesSources;
                for (int group = 0; group < (groups?.Length ?? 1); group++) {
                    var snapshot = groups == null ? tileSource : groups[group];
                    var source = snapshot.Stand;
                    if (source.IsEmpty) continue;
                    bool needsMicrosite = occupied && (!hasGap || source.Species != patch.Trees[0].Species);
                    if (needsMicrosite && ForestSpeciesTraits.For(source.Species).Shrub) continue;
                    var profile = ForestSpeciesProfile.For(source.Species);
                    var from = habitat.GetForestTileGeometry(neighbors[n]); var to = habitat.GetForestTileGeometry(tile);
                    double dx = from.X + from.Width / 2 - to.X - to.Width / 2, dy = from.Y + from.Height / 2 - to.Y - to.Height / 2;
                    var candidate = query with {
                        MatureCount = snapshot.MatureCount, BestMatureHealth = snapshot.BestMatureHealth,
                        Maturity = source.Maturity, Age = source.AgeYears, Health = source.Health, Biomass = source.Biomass,
                        ShadeTolerance = profile.ShadeTolerance, MaximumBiomass = profile.MaximumBiomass, MatureAge = profile.MatureAgeYears,
                        Distance = Math.Sqrt(dx * dx + dy * dy), Suitability = Suitability(source.Species, tile),
                        Water = Environment?.GrowthFactor(tile, source.Species) ?? 1
                    };
                    double seeds = Responses.Regeneration("forest.seedSupply", candidate);
                    if (seeds <= 0) continue;
                    Microsite site = default;
                    if (needsMicrosite) {
                        if (!sites.TryGetValue(source.Species, out site)) {
                            var result = new WorkResult<Microsite>();
                            foreach (int unit in EvaluateMicrositeWork(tile, year, source.Species, result)) yield return unit;
                            site = result.Value;
                            sites.Add(source.Species, site);
                        }
                        if (!site.Suitable) continue;
                    }
                    supply += seeds;
                    candidate = candidate with { Supply = seeds };
                    double score = Responses.Regeneration("forest.seedSelection", candidate);
                    // Stable adjacency order breaks equal scores deterministically.
                    if (score <= best) continue;
                    best = score; selected = source.Species; selectedQuery = candidate;
                    selectedSite = site;
                }
            }
            if (selected == ForestSpecies.None || supply <= 0) continue;
            selectedQuery = selectedQuery with { Supply = supply };
            yield return 1;
            if (Responses.Regeneration("forest.germination", selectedQuery) <= 0) continue;
            int initialCount = (int)Math.Round(Responses.Regeneration("forest.seedlingCount", selectedQuery));
            float health = (float)Responses.Regeneration("forest.seedlingHealth", selectedQuery);
            if (initialCount <= 0 || health <= 0) continue;
            float age = (float)Responses.Regeneration("forest.seedlingAge", selectedQuery);
            if (selectedSite.Suitable) { gapU = selectedSite.U; gapV = selectedSite.V; }
            if (occupied)
                IndividualTrees.RecruitIntoGap(patch, tile, selected, gapU, gapV, age, year, health, habitat.Seed, Responses);
            else {
                foreach (int unit in IndividualTrees.CreateWork(tile, new(selected, age, 0, health), year, habitat.Seed, authoredCount: initialCount, responses: Responses)) yield return unit;
                IndividualTrees.TryGet(tile, out patch);
                foreach (int unit in UpdateIndividualRatesWork(tile, patch, year)) yield return unit;
            }
            if (SeedlingEstablished != null) {
                int first = occupied ? patch.Count - 1 : 0;
                for (int i = first; i < patch.Count; i++) {
                    SeedlingEstablished.Invoke(month, patch.Trees[i], occupied);
                    yield return 1;
                }
            }
            MarkResourceArea(tile);
            yield return 1;
        }
    }
}
