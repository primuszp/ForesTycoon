using System;

namespace ForesTycoon;

internal static class StartMenu
{
    /// <summary>
    /// The menu opens only for a plain launch. A scene, world, smoke, capture, profile or probe switch starts the game as it
    /// always did; the forest detail choice is the one switch a player may add.
    /// </summary>
    internal static bool ShowsAtStart(string[] args, bool hasProbe)
    {
        if (hasProbe) return false;
        for (int i = 0; i < args.Length; i++) {
            if (args[i] != "--forest-detail") return false;
            i++;
        }
        return true;
    }
}
