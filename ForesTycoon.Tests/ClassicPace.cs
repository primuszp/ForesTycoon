using System.Collections.Generic;

namespace ForesTycoon.Tests;

/// <summary>The machine pace the mechanics tests were written for: an 8-second log cycle, a fourfold vehicle clock, felling all year.
/// They pin it, so they keep testing the mechanics instead of the game's current pace.</summary>
internal static class ClassicPace
{
    internal static readonly Dictionary<string, double> Overrides = new() {
        ["VehicleTimeScale"] = 4, ["TimberPriceFactor"] = 1, ["FellingRate"] = 1.2f, ["ProcessorUnloadRate"] = 2, ["SeasonalForestry"] = 0,
        ["ForwarderLoadRate"] = ForwarderLoading.LogVolume / 8, ["ForwarderUnloadRate"] = ForwarderLoading.LogVolume / 8,
    };
    internal static GameTuning Tuning => GameTuning.FromOverrides(Overrides);
    internal static T Apply<T>(T world) where T : SimulationWorld { world.QueueTuning(Overrides); world.ExecutePendingCommands(); return world; }
}
