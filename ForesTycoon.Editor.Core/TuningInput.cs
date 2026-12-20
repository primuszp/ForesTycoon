#nullable enable
using System;
using ForesTycoon.Rules;

namespace ForesTycoon.Editor.Core;

internal enum TuningInputKind { Toggle, Choice, Count, Number }

/// <summary>Which field edits a game number, and which values that field may store.</summary>
internal static class TuningInput
{
    internal static TuningInputKind Kind(RuleParameter p) => Choices(p.Key).Length > 0 ? TuningInputKind.Choice
        : p.Unit switch { "0/1" => TuningInputKind.Toggle, "db" => TuningInputKind.Count, _ => TuningInputKind.Number };
    internal static string[] Choices(string key) => key switch {
        "TruckTrailerLayout" => ["Szóló tehergépkocsi", "Nyerges / középtengelyes pótkocsi", "Vonórudas, forgózsámolyos pótkocsi"],
        "ProcessorSteeringModel" => ["Kerékkormányzás", "Alvázcsuklós kormányzás"],
        _ => []
    };
    internal static double Accept(RuleParameter p, double value)
    {
        // The slider works in single precision; returning to the default must not leave a rounding difference.
        if (value == (float)p.Default) return p.Default;
        if (Kind(p) != TuningInputKind.Number) value = Math.Round(value);
        return Math.Clamp(value, p.Min, p.Max);
    }
}
