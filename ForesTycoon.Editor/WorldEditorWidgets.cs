using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
using Vec4 = System.Numerics.Vector4;

namespace ForesTycoon.Editor;

internal static class WorldEditorWidgets
{
    internal static bool SoilSwatch(SoilTypeDefinition type, bool active, string id) => ColourSwatch(type.Name, Colour(type.Color), active, id);
    internal static bool ColourSwatch(string name, Vec4 colour, bool active, string id)
    {
        Vec2 p = ImGui.GetCursorScreenPos();
        bool clicked = ImGui.Selectable("##" + id, active, ImGuiSelectableFlags.None, new Vec2(0, 26));
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(p + new Vec2(4, 4), p + new Vec2(22, 22), EditorStyle.U(colour), 3);
        draw.AddText(p + new Vec2(30, 5), EditorStyle.TextBright, name);
        return clicked;
    }
    internal static Vec4 SpeciesColour(string id)
    {
        if (!Enum.TryParse(id, out ForesTycoon.Ecology.ForestSpecies s) || s == ForesTycoon.Ecology.ForestSpecies.None) return new(.4f, .4f, .4f, 1);
        var c = ForesTycoon.Ecology.ForestSpeciesTraits.For(s).Crown;
        return new(c.R / 255f, c.G / 255f, c.B / 255f, 1);
    }

    internal static Vec4 TrafficColour(double value) => Mix(new(0.92f, 0.52f, 0.18f, 1), new(0.22f, 0.42f, 0.78f, 1), (float)Math.Clamp(value, 0, 1));
    internal static Vec4 Mix(Vec4 a, Vec4 b, float t) { t = Math.Clamp(t, 0, 1); return a + (b - a) * t; }
    internal static Vec4 Colour(string hex)
    {
        if (RgbHex.TryParse(hex, out uint rgb))
            return new((rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f, 1);
        return new(.5f, .5f, .5f, 1);
    }
    /// <summary>A colour swatch that opens a picker; <paramref name="set"/> gets the new colour as #RRGGBB.</summary>
    internal static bool ColourField(string id, string hex, Action<string> set)
    {
        var c = Colour(hex); var rgb = new System.Numerics.Vector3(c.X, c.Y, c.Z);
        if (!ImGui.ColorEdit3(id, ref rgb, ImGuiColorEditFlags.NoInputs)) return false;
        set(Hex(new Vec4(rgb, 1))); return true;
    }
    internal static string PavingName(string surface) => surface switch { "Asphalt" => "Aszfalt", "Macadam" => "Makadám", "Dirt" => "Földút", _ => "Közelítőnyom" };
    /// <summary>
    /// A field that may hold an own value over a built-in one: tinted while own, followed by a reset. Returns true when an
    /// edit finished or the value was reset.
    /// </summary>
    internal static bool Overridable(bool own, string resetId, string resetHelp, Func<bool> field, Action reset)
    {
        ImGui.PushStyleColor(ImGuiCol.FrameBg, own ? EditorStyle.Fade(HudTheme.AmberAccent, .14f) : ImGui.GetStyle().Colors[(int)ImGuiCol.FrameBg]);
        bool finished = field();
        ImGui.PopStyleColor();
        if (!own) return finished;
        ImGui.SameLine(0, 4);
        if (!EditorStyle.QuietButton(resetId, resetHelp)) return finished;
        reset(); return true;
    }
    /// <summary>A colour ramp from <paramref name="low"/> to <paramref name="high"/>.</summary>
    internal static void GradientLegend(string low, string high, Vec4 from, Vec4 to)
    {
        var draw = ImGui.GetWindowDrawList();
        ImGui.TextUnformatted(low); ImGui.SameLine();
        Vec2 at = ImGui.GetCursorScreenPos() + new Vec2(0, 3);
        draw.AddRectFilledMultiColor(at, at + new Vec2(200, 14), EditorStyle.U(from), EditorStyle.U(to), EditorStyle.U(to), EditorStyle.U(from));
        ImGui.Dummy(new Vec2(204, 20)); ImGui.SameLine(); ImGui.TextUnformatted(high);
    }
    internal static string Hex(Vec4 c) => $"#{(int)(c.X * 255):X2}{(int)(c.Y * 255):X2}{(int)(c.Z * 255):X2}";

    /// <summary>A three-column parameter table: name, value, where it acts. Returns true when an edit was finished.</summary>
    internal static bool ParameterTable(string id, Action<Action<string, string, Action>> rows)
    {
        bool changed = false;
        if (!ImGui.BeginTable(id, 3, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.RowBg)) return false;
        ImGui.TableSetupColumn("Paraméter", ImGuiTableColumnFlags.WidthFixed, 230);
        ImGui.TableSetupColumn("Érték", ImGuiTableColumnFlags.WidthFixed, 240);
        ImGui.TableSetupColumn("Hol hat");
        rows((label, effect, field) => {
            ImGui.TableNextRow(); ImGui.TableSetColumnIndex(0); ImGui.AlignTextToFramePadding(); ImGui.TextUnformatted(label);
            ImGui.TableSetColumnIndex(1); ImGui.SetNextItemWidth(-1); field();
            if (ImGui.IsItemDeactivatedAfterEdit()) changed = true;
            ImGui.TableSetColumnIndex(2); ImGui.PushTextWrapPos(); EditorStyle.Text(HudTheme.Muted, effect); ImGui.PopTextWrapPos();
        });
        ImGui.EndTable();
        return changed;
    }
    /// <summary>The rules that read a type's data, each opening where it is edited; closes every type page.</summary>
    internal static void TypeUsersFooter(EditorPageContext context, params string[] prefixes)
    {
        if (context.TypeUsers == null) return;
        EditorStyle.Section("Mi használja");
        var users = context.TypeUsers(prefixes);
        if (users.Count == 0) { EditorStyle.Text(HudTheme.Muted, "Egy szabály sem olvassa az adatait."); return; }
        float right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        for (int i = 0; i < users.Count; i++)
        {
            string label = RuleCatalogPresentation.UserLabel(users[i]) + " ›";
            if (i > 0)
            {
                ImGui.SameLine(0, 6);
                if (ImGui.GetCursorScreenPos().X + ImGui.CalcTextSize(label).X + ImGui.GetStyle().FramePadding.X * 2 > right) ImGui.NewLine();
            }
            if (ImGui.SmallButton(label + "##user" + users[i].Key)) context.OpenUser(users[i].Key);
        }
    }
    internal static void Number(string id, Func<double> get, Action<double> set, double step, string format, double min = 0, double max = 1e9)
    {
        // One step of the old +/- buttons is five pixels of drag.
        EditorFields.Number(id, get(), new(min, max, null, TuningInputKind.Number, format, [], step / 5), set);
    }
    internal static void Unit(string id, Func<double> get, Action<double> set)
    {
        EditorFields.Number(id, get(), new(0, 1, null, TuningInputKind.Number, "%.2f", [], .005), v => set(Math.Round(v, 3)));
    }

    internal static bool Matches(string filter, params string[] texts) => filter.Length == 0 || texts.Any(t => t.Contains(filter, StringComparison.OrdinalIgnoreCase));
    /// <summary>Colour swatches with labels in a row that wraps to the next line when the panel is full.</summary>
    internal static void Legend(IEnumerable<(Vec4 Colour, string Label)> items)
    {
        var draw = ImGui.GetWindowDrawList();
        float right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        bool first = true;
        foreach (var (colour, label) in items) {
            float width = 22 + ImGui.CalcTextSize(label).X;
            if (!first) {
                ImGui.SameLine(0, 18);
                if (ImGui.GetCursorScreenPos().X + width > right) ImGui.NewLine();
            }
            first = false;
            Vec2 p = ImGui.GetCursorScreenPos();
            draw.AddRectFilled(p + new Vec2(0, 3), p + new Vec2(14, 17), EditorStyle.U(colour), 2);
            ImGui.Dummy(new Vec2(18, 20)); ImGui.SameLine(0, 4);
            ImGui.TextUnformatted(label);
        }
    }

    internal static void MapLegendTraffic() => GradientLegend("nehezen járható (0)", "jól járható (1) · szürke: burkolt út", TrafficColour(0), TrafficColour(1));

}
