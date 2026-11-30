using System;
using System.Collections.Generic;
using ImGuiNET;
using NVec4 = System.Numerics.Vector4;

namespace ForesTycoon
{
    /// <summary>
    /// The HUD's one motion model (docs/ui-ux-design.md §8): exponential easing without overshoot, 240 ms for panels and
    /// active states, 120 ms for hover. Driven by ImGui's frame time, so it runs while the simulation is paused and never
    /// touches the deterministic world.
    /// </summary>
    internal static class UiMotion
    {
        internal const float Panel = .24f, Hover = .12f;
        private static readonly Dictionary<uint, float> values = new();

        /// <summary>Eases a named value toward <paramref name="target"/>; the first call starts at the target.</summary>
        internal static float Approach(string key, float target, float seconds = Panel)
        {
            uint id = ImGui.GetID(key);
            if (!values.TryGetValue(id, out float value)) value = target;
            float dt = Math.Clamp(ImGui.GetIO().DeltaTime, 0, .25f);
            // About 95 % of the way after `seconds`.
            value += (target - value) * (1 - MathF.Exp(-dt * 3f / Math.Max(.01f, seconds)));
            if (MathF.Abs(target - value) < .002f) value = target;
            values[id] = value;
            return value;
        }

        /// <summary>A calm 0-1 breathing wave for attention outlines.</summary>
        internal static float Pulse(float period = 1.6f) => .5f + .5f * MathF.Sin((float)(ImGui.GetTime() * MathF.Tau / period));

        /// <summary>Smoothstep progress of an animation started at <paramref name="startedAt"/> (ImGui time).</summary>
        internal static float Progress(double startedAt, float seconds)
        {
            float t = Math.Clamp((float)((ImGui.GetTime() - startedAt) / seconds), 0, 1);
            return t * t * (3 - 2 * t);
        }

        internal static NVec4 Mix(NVec4 a, NVec4 b, float t) => a + (b - a) * Math.Clamp(t, 0, 1);
    }
}
