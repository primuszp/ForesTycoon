using System;
using ForesTycoon.Rules;
using Vec4 = System.Numerics.Vector4;

namespace ForesTycoon.Editor;

/// <summary>A mission goal in words, and the state the list shows.</summary>
internal static class MissionSentence
{
    /// <summary>"Leszállított faanyag (m³)" → name and unit; a range such as (0–1) is not a unit.</summary>
    internal static (string Name, string Unit) Split(string metric)
    {
        int open = metric.LastIndexOf(" (", StringComparison.Ordinal);
        if (open < 0 || !metric.EndsWith(')')) return (metric, "");
        string unit = metric[(open + 2)..^1];
        return (metric[..open], unit == "0–1" ? "" : unit);
    }

    internal static string Text(MissionGoal goal, string metric)
    {
        var (name, unit) = Split(!string.IsNullOrWhiteSpace(metric) ? metric : !string.IsNullOrWhiteSpace(goal.Metric) ? goal.Metric : "mérőszám");
        name = char.ToLower(name[0]) + name[1..];
        string deadline = goal.DeadlineYear <= 0 ? ", határidő nélkül."
            : goal.DeadlineYear == Math.Truncate(goal.DeadlineYear) ? $" {YearArticle(goal.DeadlineYear)} {goal.DeadlineYear:0}. erdőév végéig."
            : $", {goal.DeadlineYear:0.##} erdőév elteltéig.";
        return $"{(RuleSentence.Article(name) == "az" ? "Az" : "A")} {name} legyen {(goal.Comparison == "<=" ? "legfeljebb" : "legalább")} {goal.Target:0.####}{(unit.Length > 0 ? " " + unit : "")}{deadline}";
    }

    // egy, öt, ötven…, ötszáz…, ezer take "az".
    private static string YearArticle(double year) => year is 1 or 5 or 1000 or (>= 50 and < 60) or (>= 500 and < 600) ? "az" : "a";

    internal static (string Text, Vec4 Colour) State(MissionProgress progress)
    {
        bool valid = progress.Error == null;
        try { progress.Goal.Validate(); } catch (System.IO.InvalidDataException) { valid = false; }
        return !valid ? ("nem mérhető", HudTheme.AmberAccent) : progress.State switch {
            MissionState.Reached => ("kész", HudTheme.Good),
            MissionState.Failed => ("lejárt", HudTheme.Bad),
            _ => ("folyamatban", HudTheme.Muted)
        };
    }
}
