#nullable enable
using System;
using System.Numerics;

namespace ForesTycoon.Editor.Core;

/// <summary>Wheel zoom of a pannable canvas: the point under the mouse stays where it is.</summary>
internal static class CanvasZoom
{
    internal static (Vector2 Pan, float Zoom) Wheel(Vector2 mouse, Vector2 origin, Vector2 pan, float zoom, float wheel, float min, float max)
    {
        float next = Math.Clamp(zoom * (1 + wheel * .1f), min, max);
        return (mouse - origin - (mouse - origin - pan) * next / zoom, next);
    }
}
