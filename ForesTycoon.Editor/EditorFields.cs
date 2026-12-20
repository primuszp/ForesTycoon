using System;
using ForesTycoon.Editor.Core;
using ImGuiNET;

namespace ForesTycoon.Editor;

/// <summary>The one number field of the editor: game numbers, soils, species and biomes are edited alike.</summary>
internal static class EditorFields
{
    /// <summary>Draws the field for <paramref name="spec"/>; <paramref name="set"/> gets the accepted value. Returns true when an edit is complete.</summary>
    internal static bool Number(string id, double value, NumberSpec spec, Action<double> set)
    {
        void Set(double raw) => set(TuningInput.Accept(spec, raw));
        bool changed = spec.Default is double standard && value != standard;
        if (changed) ImGui.PushStyleColor(ImGuiCol.Text, HudTheme.AmberAccent);
        bool finished = false;
        switch (spec.Kind) {
            case TuningInputKind.Toggle:
                bool on = value >= .5;
                if (finished = ImGui.Checkbox(id, ref on)) Set(on ? 1 : 0);
                break;
            case TuningInputKind.Choice:
                int choice = (int)Math.Round(value);
                if (finished = ImGui.Combo(id, ref choice, spec.Choices, spec.Choices.Length)) Set(choice);
                break;
            case TuningInputKind.Count:
                int count = (int)Math.Round(value);
                if (ImGui.DragInt(id, ref count, spec.Speed > 0 ? (float)spec.Speed : .03f, (int)spec.Min, (int)spec.Max, "%d", ImGuiSliderFlags.AlwaysClamp)) Set(count);
                finished = ImGui.IsItemDeactivatedAfterEdit();
                break;
            default:
                float current = (float)value;
                float speed = spec.Speed > 0 ? (float)spec.Speed : (float)Math.Max(Math.Abs(value) * 0.005, (spec.Max - spec.Min) * 0.0005);
                if (ImGui.DragFloat(id, ref current, speed, (float)spec.Min, (float)spec.Max, spec.Format, ImGuiSliderFlags.AlwaysClamp)) Set(current);
                finished = ImGui.IsItemDeactivatedAfterEdit();
                break;
        }
        if (changed) ImGui.PopStyleColor();
        return finished;
    }
}
