using System;
using System.Linq;
namespace ForesTycoon.Editor;

/// <summary>Where each game number is edited: one page per number, so the list, "Megnyitás" and the search agree.</summary>
internal static class NumberPlaces
{
    /// <summary>The road matrix and every other non-vehicle number on Számok; vehicle and machine numbers on Járművek.</summary>
    internal static EditorPage Page(string rule, string key) =>
        !InRoadMatrix(key) && (rule.StartsWith("vehicle.", StringComparison.Ordinal) || rule.StartsWith("machine.", StringComparison.Ordinal))
            ? EditorPage.Vehicles : EditorPage.Parameters;

    internal static bool InRoadMatrix(string key) => TuningEditorView.SurfaceKeys.Contains(key);
    /// <summary>Which vehicle a Járművek number belongs to: 0 truck, 1 forwarder, 2 processor, 3 fire truck; null when every vehicle shares it.</summary>
    internal static int? VehicleKind(string rule) => rule switch {
        "vehicle.fireTruck" => 3,
        "machine.processor" or "machine.geometry.processor" => 2,
        "machine.forwarder" or "machine.geometry.forwarder" or "machine.logTransfer" => 1,
        "vehicle.modelBinding" => null,
        _ when rule.StartsWith("vehicle.", StringComparison.Ordinal) => 0,
        _ => null };

    /// <summary>The vehicle to show a Járművek number on: its own, the one its model binding names, or for a number all
    /// machines share the selected machine (else the forwarder); never the fire truck for a number it does not have.</summary>
    internal static int VehicleFor(string rule, string key, int current)
    {
        if (VehicleKind(rule) is { } own) return own;
        if (rule == "vehicle.modelBinding")
            return key.StartsWith("Forwarder", StringComparison.Ordinal) ? 1 : key.StartsWith("Processor", StringComparison.Ordinal) ? 2 : 0;
        if (rule.StartsWith("machine.", StringComparison.Ordinal)) return current is 1 or 2 ? current : 1;
        return current == 3 ? 0 : current;
    }

    /// <summary>The rule object each vehicle kind is, for "Mi hat rá?"; the fire truck has none.</summary>
    internal static readonly string[] VehicleAgents = { "truck", "forwarder", "processor", null };
}
