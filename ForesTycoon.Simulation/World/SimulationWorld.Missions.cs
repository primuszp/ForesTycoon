using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Ecology;
using static ForesTycoon.Rules.MissionGoal;

namespace ForesTycoon;

internal enum MissionState { Active, Reached, Failed }

internal readonly record struct MissionProgress(MissionGoal Goal, double Value, MissionState State, string Error = null);

internal sealed record EstateYear(long Year, int PlantedTiles, int TendedTiles, double OpeningDeliveries, double OpeningIncome = 0, double OpeningBalance = 0);

internal static class EstateGoals
{
    internal static string Unit(string metric) => metric switch {
        Plant or Tend => "ha", Access => "db", Deliver or "world.deliveredTimber" => "m³", _ => ""
    };

    internal static string Value(string metric, double value, double? target = null)
    {
        string format = metric switch {
            Plant or Tend => "0.####", Deliver or "world.deliveredTimber" => "0.0#", _ => "0.##"
        };
        string text = value.ToString(format);
        if (target is double goal && value != goal && text == goal.ToString(format))
            return (value < goal ? "<" : ">") + text;
        return text;
    }

    /// <summary>"12.5 / max. 20 ha": the goal's progress as the diary and the editor print it.</summary>
    internal static string Format(string metric, string comparison, double value, double target) =>
        $"{Value(metric, value, target)} / {(comparison == "<=" ? "max. " : "")}{Value(metric, target)} {Unit(metric)}";

    internal static float Fraction(MissionState state, string comparison, double value, double target) =>
        state == MissionState.Reached ? 1 :
        state == MissionState.Active && comparison == ">=" && target > 0 && double.IsFinite(value)
            ? (float)Math.Clamp(value / target, 0, .99) : 0;
}

/// <summary>The active scene's missions, evaluated from the current world: the game runs what the editor authored.</summary>
partial class SimulationWorld
{
    private EstateYear estateYear = new(1, 0, 0, 0);
    private int connectedCompartments;
    /// <summary>The estate year that closed on the last March 1 and the one it opened: the year-opening card reads both.</summary>
    internal (EstateYear Closed, EstateYear Opened)? YearClosing { get; private set; }

    private void StartEstateYearIfDue()
    {
        long year = new ForestWorkCalendar(forest.ForestYear).YearNumber;
        if (year == estateYear.Year) return;
        var opened = new EstateYear(year, 0, 0, DeliveredTimber, Income, Balance);
        YearClosing = estateYear.Year == year - 1 ? (estateYear, opened) : null;
        estateYear = opened;
        foreach (var mill in Logistics?.Mills ?? new()) mill.YearReceived = 0;
    }

    // Old checkpoints contain only the lifetime amount. Begin measuring at the load boundary.
    private void RestoreEstateYear(EstateYear saved)
    {
        long year = new ForestWorkCalendar(forest.ForestYear).YearNumber;
        estateYear = saved ?? new(year, 0, 0, DeliveredTimber, Income, Balance);
        CheckpointGuard.Require(estateYear.Year == year && estateYear.PlantedTiles >= 0 && estateYear.TendedTiles >= 0
            && estateYear.OpeningDeliveries >= 0 && estateYear.OpeningDeliveries <= DeliveredTimber, "estate year");
    }

    internal IReadOnlyList<MissionGoal> Missions => (IReadOnlyList<MissionGoal>)ruleProjectWorld?.Missions ?? Array.Empty<MissionGoal>();

    /// <summary>A mission's value: the rule world fields and dynamics stocks, plus delivered timber.</summary>
    internal double MissionValue(string metric) => ReadRuleValue(metric);

    private static readonly Lazy<(string Key, string Name)[]> missionMetrics = new(() => {
        var world = RuleObjects.Find("world");
        return world.Fields.Where(f => f.DeclaredBy == "world").Concat(world.Summaries)
            .Select(f => ("world." + f.Name, f.Display + (f.Unit.Length == 0 ? "" : " (" + f.Unit + ")"))).ToArray();
    });
    internal static (string Key, string Name)[] MissionMetrics => missionMetrics.Value;

    internal IEnumerable<MissionProgress> MissionStatus(IReadOnlyList<MissionGoal> goals = null)
    {
        foreach (var goal in goals ?? Missions) {
            double value; string error = null;
            try { value = MissionValue(goal.Metric); }
            catch (ArithmeticException e) { value = double.NaN; error = e.Message; }
            if (error != null) { yield return new(goal, value, MissionState.Active, error); continue; }
            double[] inputs = { value, goal.Target, goal.Comparison == "<=" ? 1 : 0, forest.ForestYear, goal.DeadlineYear };
            double reached = behaviorPolicy.Gameplay.Evaluate("mission.reached", inputs);
            double failed = behaviorPolicy.Gameplay.Evaluate("mission.failed", inputs);
            var state = (MissionState)(int)behaviorPolicy.Gameplay.Evaluate("mission.state",
                reached, failed, value, goal.Target, goal.Comparison == "<=" ? 1 : 0, forest.ForestYear, goal.DeadlineYear);
            yield return new(goal, value, state);
        }
    }
}
