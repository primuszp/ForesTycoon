#nullable enable
using System;
using ForesTycoon.Rules;

namespace ForesTycoon.Editor.Core;

internal enum TuningInputKind { Toggle, Choice, Count, Number }

/// <summary>What one number field may store and how it is drawn. A null default draws no "changed" mark; a zero speed drags by the range.</summary>
internal readonly record struct NumberSpec(double Min, double Max, double? Default, TuningInputKind Kind, string Format, string[] Choices, double Speed = 0);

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
    internal static NumberSpec Spec(RuleParameter p) => new(p.Min, p.Max, p.Default, Kind(p), "%.6g", Choices(p.Key));
    internal static double Accept(RuleParameter p, double value) => Accept(Spec(p), value);
    internal static double Accept(NumberSpec spec, double value)
    {
        // The slider works in single precision; returning to the default must not leave a rounding difference.
        if (spec.Default is double exact && value == (float)exact) return exact;
        if (spec.Kind != TuningInputKind.Number) value = Math.Round(value);
        // A fixed "%.Nf" field saves what it shows, not the slider's single-precision noise.
        else if (spec.Format.Length == 4 && spec.Format[0] == '%' && spec.Format[1] == '.' && spec.Format[3] == 'f' && char.IsDigit(spec.Format[2]))
            value = Math.Round(value, spec.Format[2] - '0');
        return Math.Clamp(value, spec.Min, spec.Max);
    }
}
