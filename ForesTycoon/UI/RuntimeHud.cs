using System;
using System.Collections.Generic;

namespace ForesTycoon;

// The dock shares its row with the clock. The tools above it can use the clock's width.
internal readonly record struct RuntimeHud(float DockCentre, float DockWidth, float ToolsCentre, float ToolsWidth)
{
    internal static RuntimeHud Layout(float width, float tempoRight, float mapLeft)
    {
        const float edge = 16;
        float right = Math.Max(edge + 1, Math.Min(width - edge, mapLeft - 12));
        float left = Math.Min(tempoRight + 12, right - 1);
        float centre = (left + right) / 2;
        float tools = Math.Min(1060, right - edge);
        return new(centre, Math.Min(860, right - left), Math.Min(centre, right - tools / 2), tools);
    }

    internal static MissionProgress? Objective(List<MissionProgress> annual, List<MissionProgress> missions)
    {
        foreach (var m in annual) if (m.State == MissionState.Active) return m;
        foreach (var m in missions) if (m.State == MissionState.Active) return m;
        return null;
    }
}
