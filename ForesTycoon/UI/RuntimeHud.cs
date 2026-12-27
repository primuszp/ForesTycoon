using System;
using System.Collections.Generic;
using System.Drawing;

namespace ForesTycoon;

// The dock shares its row with the clock. The tools above it can use the clock's width.
internal readonly record struct RuntimeHud(float DockCentre, float DockWidth, float ToolsCentre, float ToolsWidth)
{
    // Reserve room for the objective or a scrollable journal above the tool strip.
    internal static float ToolsHeight(float dockTop, float statusBottom) =>
        Math.Max(170, dockTop - 8 - statusBottom - 236);

    internal static RectangleF PlanArea(float width, float height, float statusBottom) =>
        new(44, statusBottom + 28, Math.Max(1, width - 448), Math.Max(1, height - statusBottom - 348));

    internal static RuntimeHud Layout(float width, float tempoRight, float mapLeft)
    {
        const float edge = 16;
        float right = Math.Max(edge + 1, Math.Min(width - edge, mapLeft - 12));
        float left = Math.Min(tempoRight + 12, right - 1);
        float centre = (left + right) / 2;
        float tools = Math.Min(1060, right - edge);
        return new(centre, Math.Min(860, right - left), Math.Min(centre, right - tools / 2), tools);
    }

    internal static string TrafficStatus(Vehicle vehicle)
    {
        if (vehicle.TrafficWait > 0 && vehicle.TrafficReason != null) return vehicle.TrafficReason;
        if (vehicle.Correction != null) return vehicle.CurrentSpeed > 0 ? "Visszatér a nyomvonalra" : "Szabad helyre vár a manőverhez";
        if (vehicle.SteeringBlockedReason != null) return "Nem fér el a kanyarban";
        return (vehicle.Passing ?? vehicle.Aside) != null ? "Álló járművet kerül" : null;
    }

    internal static MissionProgress? Objective(List<MissionProgress> annual, List<MissionProgress> missions)
    {
        foreach (var m in annual) if (m.State == MissionState.Active) return m;
        foreach (var m in missions) if (m.State == MissionState.Active) return m;
        return null;
    }
}
