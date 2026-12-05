using System;
using System.Collections.Generic;

namespace ForesTycoon.Ecology
{
    // Edits made by natural disturbances (storm, fire, insects). Each publishes a forest revision, so the
    // presentation and the next checkpoint see it; the rates of the touched area are refreshed by the caller.
    sealed partial class ForestSystem
    {
        internal int LivingTreesOn(int tile) => IndividualTrees.TryGet(tile, out var patch) ? patch.Count : 0;

        internal ForestTree LivingTree(int tile, int index)
        {
            IndividualTrees.TryGet(tile, out var patch);
            return SettleIndividual(patch.Trees[index], ForestYear);
        }

        /// <summary>Kills the living trees that <paramref name="select"/> picks; they stay as dead wood.</summary>
        internal int KillTrees(int tile, Func<ForestTree, bool> select, bool windthrown, bool snowBroken = false, bool burned = false)
        {
            if (!IndividualTrees.TryGet(tile, out var patch)) return 0;
            double year = ForestYear;
            int killed = 0;
            for (int i = patch.Count - 1; i >= 0; i--) {
                var tree = SettleIndividual(patch.Trees[i], year);
                if (!select(tree)) continue;
                (patch.DeadTrees ??= new()).Add(new(tree with { AnnualGrowth = default, Health = 0 }, year) { Windthrown = windthrown || snowBroken, SnowBroken = snowBroken, Burned = burned });
                IndividualTrees.RemoveLiving(patch, i);
                killed++;
            }
            if (killed > 0) PublishDisturbance(tile, year);
            return killed;
        }

        /// <summary>Insect defoliation: the crowns lose health and the trees gather stress years.</summary>
        internal void Defoliate(int tile, float healthLoss, float stressYears)
        {
            if (!IndividualTrees.TryGet(tile, out var patch) || patch.Count == 0 || healthLoss <= 0 && stressYears <= 0) return;
            double year = ForestYear;
            for (int i = 0; i < patch.Count; i++) {
                var tree = SettleIndividual(patch.Trees[i], year);
                patch.Trees[i] = tree with { Health = Math.Clamp(tree.Health - healthLoss, 0, 1), StressYears = tree.StressYears + stressYears };
            }
            patch.Revision++;
            PublishDisturbance(tile, year);
        }

        internal IEnumerable<int> CompleteDisturbanceWork()
        {
            foreach (int unit in RefreshChangedResourceRatesWork(ForestYear, currentConditions: true)) yield return unit;
            foreach (int unit in RecalculateStatisticsWork()) yield return unit;
        }

        private void PublishDisturbance(int tile, double year)
        {
            MarkResourceArea(tile);
            stands[tile] = IndividualStand(tile, year);
            Revision++; EditRevision++;
        }
    }
}
