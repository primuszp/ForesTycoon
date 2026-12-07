using System.Collections.Generic;

namespace ForesTycoon;

partial class SimulationWorld
{
    private double? treeRuleYear;
    internal double RuleEvaluationYear => treeRuleYear ?? forest.ForestYear;

    // All trees in a month see the same herd. Index once even when many seedlings occupy a tile.
    private readonly Dictionary<int, int> monthlyDeer = new();
    private bool readingMonthlyHerd;
    private int DeerOnTile(int tile)
    {
        if (readingMonthlyHerd) return monthlyDeer.GetValueOrDefault(tile);
        int count = 0;
        foreach (var animal in wildlife.Animals)
            if (animal is WildlifeSystem.Deer && !animal.Removed && animal.TileId == tile) count++;
        return count;
    }

    private bool growthRuleActive;
    internal IEnumerable<int> TreeGrowthWork(int tile, double year) {
        var previous = treeRuleYear; treeRuleYear = year;
        var binding = BindGrowthPatch(tile); bool wasActive = growthRuleActive; growthRuleActive = true;
        try {
            ruleEngine.Begin(this, 0, year, "growth");
            foreach (int unit in ruleEngine.ContinueWork(this)) yield return unit;
        } finally {
            binding.View.Trees = binding.Trees; binding.View.PreparedElements = binding.Elements;
            growthRuleActive = wasActive; treeRuleYear = previous;
        }
    }

    /// <summary>The ecology host suspends its month here until the same shared rule engine has finished.</summary>
    internal IEnumerable<int> TreeMonthWork(double years, double year)
    {
        var previous = treeRuleYear; treeRuleYear = year;
        try {
            monthlyDeer.Clear();
            foreach (var animal in wildlife.Animals) {
                if (animal is WildlifeSystem.Deer && !animal.Removed)
                    monthlyDeer[animal.TileId] = monthlyDeer.GetValueOrDefault(animal.TileId) + 1;
                yield return 1;
            }
            readingMonthlyHerd = true;
            ruleEngine.Begin(this, years, year, "month");
            foreach (int unit in ruleEngine.ContinueWork(this)) yield return unit;
            if (ruleEngine.NetworkChanged) {
                Logistics?.TrailsChanged();
                foreach (int unit in vehicles.RemoveInvalidRoutesWork(map.IsNetworkTile, map.AreNetworkNeighbours)) yield return unit;
            }
        }
        finally { readingMonthlyHerd = false; treeRuleYear = previous; }
    }
}
