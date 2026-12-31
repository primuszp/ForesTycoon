using System;
using System.Collections.Generic;
using ForesTycoon.Ecology;

namespace ForesTycoon;

// Each fraction keeps its original species value. Unclassified legacy wood is the
// difference between the historical total and the three measured fractions.
/// <param name="Girth">Volume times trunk diameter (m), so mixed lots keep their mean diameter. Zero for wood of unknown trees.</param>
internal readonly record struct TimberLot(double Volume, double Value,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] double Girth = 0)
{
    /// <summary>Mean diameter of the trees the wood came from, metres; 0 when unknown.</summary>
    [System.Text.Json.Serialization.JsonIgnore] internal float MeanDiameter => Volume > .0001 && Girth > 0 ? (float)Math.Clamp(Girth / Volume, .05, 1.5) : 0;
    public static TimberLot operator +(TimberLot a, TimberLot b) => new(a.Volume + b.Volume, a.Value + b.Value, a.Girth + b.Girth);
    public static TimberLot operator -(TimberLot a, TimberLot b) => new(Less(a.Volume, b.Volume), Less(a.Value, b.Value), Less(a.Girth, b.Girth));
    // Many small withdrawals leave a rounding crumb below nothing, and a save holding one would not load.
    private static double Less(double a, double b) => a - b is var rest && rest < 0 && rest > -.0001 ? 0 : a - b;
    public static TimberLot operator *(TimberLot a, double f) => new(a.Volume * f, a.Value * f, a.Girth * f);
}

internal readonly record struct TimberGrades(TimberLot Sawlog, TimberLot Pulp, TimberLot Fuel)
{
    public static TimberGrades operator +(TimberGrades a, TimberGrades b) => new(a.Sawlog + b.Sawlog, a.Pulp + b.Pulp, a.Fuel + b.Fuel);
    public static TimberGrades operator -(TimberGrades a, TimberGrades b) => new(a.Sawlog - b.Sawlog, a.Pulp - b.Pulp, a.Fuel - b.Fuel);
    internal TimberLot Total => Sawlog + Pulp + Fuel;
    internal void Validate(double volume, double value)
    {
        foreach (var lot in new[] { Sawlog, Pulp, Fuel }) {
            // Saves made before the crumbs were cleared may hold one.
            CheckpointGuard.NonNegative(lot.Volume + .0001, "timber assortment volume");
            CheckpointGuard.NonNegative(lot.Value + .0001, "timber assortment value");
            CheckpointGuard.Require(double.IsFinite(lot.Girth), "timber assortment diameter");
        }
        // Vehicle quantities are floats; assortments accumulate the same transfers in doubles.
        CheckpointGuard.Require(Total.Volume <= volume + .0001 * Math.Max(1, volume) &&
            Total.Value <= value + .0001 * Math.Max(1, value), "timber assortment balance");
    }

    internal TimberGrades Select(ForestIndustry? kind) => kind switch {
        ForestIndustry.Sawmill => new(Sawlog, default, default),
        ForestIndustry.PaperMill => new(default, Pulp, default),
        ForestIndustry.PowerPlant => new(default, default, Fuel),
        _ => this
    };
    internal TimberGrades Share(double amount, double total)
    {
        double f = total <= 0 ? 0 : Math.Clamp(amount / total, 0, 1);
        return new(Sawlog * f, Pulp * f, Fuel * f);
    }
}

internal sealed partial class ForestryLogistics
{
    private TimberGrades Classify(float diameter, float volume, double price)
    {
        if (diameter <= 0 || volume <= 0) return default;
        var lot = new TimberLot(volume, volume * price, volume * diameter);
        if (diameter >= Gameplay.Evaluate("industry.sawDiameter")) return new(lot, default, default);
        if (diameter >= Gameplay.Evaluate("industry.pulpDiameter")) return new(default, lot, default);
        return new(default, default, lot);
    }

    /// <summary>Fellable standing timber of the tiles by assortment, graded as the processor would grade it today (no value).</summary>
    internal TimberGrades GradeEstimate(IEnumerable<int> tiles)
    {
        TimberGrades sum = default;
        foreach (int id in tiles)
            if (forest.IndividualTrees.TryGet(id, out var patch))
                for (int i = 0; i < patch.Count; i++) {
                    if (!forest.CanFell(patch.Trees[i])) continue;
                    var size = patch.Trees[i].At(forest.ForestYear);
                    sum += Classify(size.Diameter, ForestTree.Volume(size), 0);
                }
        return sum;
    }
}
