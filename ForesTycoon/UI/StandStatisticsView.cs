using System;
using System.Collections.Generic;
using System.Linq;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
using Vec4 = System.Numerics.Vector4;

namespace ForesTycoon;

/// <summary>
/// The stand sheet of a compartment: the last survey, growth curves (surveys drawn solid, the forecast dashed,
/// the thinned branch dotted) and the forester's recommendation with its work button.
/// </summary>
internal static class StandStatisticsView
{
    private enum Measure { Height, Diameter, Volume, Stems, Health }
    private static Measure shown = Measure.Height;
    private static int forecastYears = 30;
    private static readonly string[] Labels = ["Magasság", "Átmérő", "Fatömeg", "Tőszám", "Egészség"];
    private static readonly string[] Units = ["m", "cm", "m³/ha", "db/ha", "%"];

    private static float Value(StandSurvey s, Measure m) => m switch {
        Measure.Height => s.MeanHeight, Measure.Diameter => s.MeanDiameterCm, Measure.Volume => s.VolumePerHa,
        Measure.Stems => s.StemsPerHa, _ => s.Health * 100
    };

    private static float Value(StandForecastPoint p, Measure m) => m switch {
        Measure.Height => p.MeanHeight, Measure.Diameter => p.MeanDiameterCm, Measure.Volume => p.VolumePerHa,
        Measure.Stems => p.StemsPerHa, _ => float.NaN
    };

    internal static void Draw(SimulationWorld world, ForestCompartment parcel, int selected, bool unreachable)
    {
        var l = world.Logistics;
        var history = l.SurveysOf(parcel.Number);
        var last = history.Count > 0 ? history[^1] : null;
        ImGui.SeparatorText("Állományadatok");
        if (last != null) {
            string species = last.MainSpecies == Ecology.ForestSpecies.None ? "–" : ForestSpeciesTraits.For(last.MainSpecies).Name;
            double age = world.Forest.ForestYear - last.Year;
            ImGui.TextWrapped($"Felmérés {(age < 1 ? "idei" : $"{age:0} éves")} · fő fafaj {species} · kor {last.MeanAge:0} év");
            ImGui.TextWrapped($"Magasság {last.MeanHeight:0.0} m · átmérő {last.MeanDiameterCm:0.0} cm · fatömeg {last.VolumePerHa:0} m³/ha · körlap {last.BasalAreaPerHa:0.0} m²/ha");
            ImGui.TextWrapped($"Tőszám {last.StemsPerHa:0} db/ha · egészség {last.Health:P0} · sérült {last.DamagedShare:P0} · sűrűség {StandForecast.RelativeDensity(last):P0}");
        } else ImGui.TextDisabled("Még nincs felmérés.");
        bool pending = l.HasPendingSurvey(parcel.Number);
        ImGui.BeginDisabled(pending || unreachable);
        if (ImGui.SmallButton(pending ? "Felmérés folyamatban…" : "Felmérés kérése")) world.QueueSurvey(selected);
        ImGui.EndDisabled();
        if (l.SupervisionActive && !pending && ImGui.IsItemHovered()) ImGui.SetTooltip("Az erdész kimegy a részletre és felméri az állományt.");

        if (last != null) {
            for (int i = 0; i < Labels.Length; i++) {
                if (i > 0) ImGui.SameLine();
                if (ImGui.RadioButton(Labels[i], (int)shown == i)) shown = (Measure)i;
            }
            ImGui.SetNextItemWidth(160);
            ImGui.SliderInt("Előrejelzés (év)", ref forecastYears, 5, 80);
            DrawChart(history, StandForecast.Forecast(last, forecastYears), StandForecast.Forecast(last, forecastYears, thinned: true));
        }

        bool fenced = l.FencedCompartments.Contains(parcel.Number);
        bool worn = fenced && l.FenceDamage(parcel.Number) > .3;
        bool planted = parcel.Tiles.Any(t => world.Forest.TryGetPlantation(t, out _));
        var advice = StandForecast.Recommend(last, fenced, worn, planted);
        var colour = advice.Urgency switch { >= 3 => new Vec4(.95f, .45f, .38f, 1), 2 => HudTheme.AmberAccent, 1 => HudTheme.Muted, _ => new Vec4(.55f, .85f, .5f, 1) };
        ImGui.SeparatorText("Az erdész javaslata");
        ImGui.TextColored(colour, advice.Title);
        ImGui.TextWrapped(advice.Reason);
        if (advice.Work is { } work) {
            ImGui.BeginDisabled(unreachable);
            if (HudTheme.PrimaryButton($"{advice.Title} megrendelése###advice")) {
                int option = work switch {
                    CompartmentWork.Plant => (int)(last?.MainSpecies is { } s && s != Ecology.ForestSpecies.None ? s : Ecology.ForestSpecies.Oak),
                    CompartmentWork.Thin => (int)(StandForecast.ThinShare * 100),
                    _ => 0
                };
                world.QueueCompartmentOrder(selected, work, option);
            }
            ImGui.EndDisabled();
            if (unreachable) ImGui.TextDisabled("Előbb kösd be a részletet az úthálózatba, az erdészet hatótávján belül.");
        }
    }

    private static void DrawChart(IReadOnlyList<StandSurvey> history, List<StandForecastPoint> forecast, List<StandForecastPoint> thinned)
    {
        var m = shown;
        bool forecastable = m != Measure.Health;
        double x0 = history[0].Year, x1 = forecastable && forecast.Count > 0 ? forecast[^1].Year : history[^1].Year;
        if (x1 - x0 < 1) x1 = x0 + 1;
        float y1 = 0;
        foreach (var s in history) y1 = Math.Max(y1, Value(s, m));
        if (forecastable) foreach (var p in forecast.Concat(thinned)) y1 = Math.Max(y1, Value(p, m));
        y1 = m == Measure.Health ? 100 : Math.Max(1, y1 * 1.1f);

        var draw = ImGui.GetWindowDrawList();
        float width = Math.Max(200, ImGui.GetContentRegionAvail().X), height = 150;
        Vec2 origin = ImGui.GetCursorScreenPos(), pad = new(36, 8);
        Vec2 plot0 = origin + new Vec2(pad.X, pad.Y), plot1 = origin + new Vec2(width - 6, height - 18);
        draw.AddRectFilled(origin, origin + new Vec2(width, height), ImGui.GetColorU32(new Vec4(0, 0, 0, .25f)), 4);
        Vec2 At(double x, float y) => new(plot0.X + (float)((x - x0) / (x1 - x0)) * (plot1.X - plot0.X), plot1.Y - y / y1 * (plot1.Y - plot0.Y));
        uint grid = ImGui.GetColorU32(new Vec4(1, 1, 1, .12f)), text = ImGui.GetColorU32(HudTheme.Muted);
        for (int i = 0; i <= 4; i++) {
            float y = y1 * i / 4;
            draw.AddLine(At(x0, y), At(x1, y), grid);
            draw.AddText(new Vec2(origin.X + 2, At(x0, y).Y - 7), text, y >= 100 ? $"{y:0}" : $"{y:0.#}");
        }
        double now = history[^1].Year;
        draw.AddLine(At(now, 0), At(now, y1), ImGui.GetColorU32(new Vec4(1, 1, 1, .35f)));
        draw.AddText(new Vec2(plot0.X, plot1.Y + 2), text, $"{x0:0}");
        draw.AddText(new Vec2(plot1.X - 30, plot1.Y + 2), text, $"{x1:0}");
        draw.AddText(new Vec2(plot0.X + 4, plot0.Y), text, $"{Labels[(int)m]} ({Units[(int)m]})");

        uint past = ImGui.GetColorU32(new Vec4(.55f, .85f, .5f, 1));
        for (int i = 1; i < history.Count; i++)
            draw.AddLine(At(history[i - 1].Year, Value(history[i - 1], m)), At(history[i].Year, Value(history[i], m)), past, 2);
        foreach (var s in history) draw.AddCircleFilled(At(s.Year, Value(s, m)), 3, past);
        if (forecastable) {
            Dashed(draw, forecast, m, At, ImGui.GetColorU32(HudTheme.AmberAccent), 7, 5);
            Dashed(draw, thinned, m, At, ImGui.GetColorU32(new Vec4(.45f, .75f, 1, 1)), 2, 4);
        }
        ImGui.Dummy(new Vec2(width, height));
        if (forecastable) {
            ImGui.TextColored(new Vec4(.55f, .85f, .5f, 1), "● felmérések"); ImGui.SameLine();
            ImGui.TextColored(HudTheme.AmberAccent, "– – előrejelzés"); ImGui.SameLine();
            ImGui.TextColored(new Vec4(.45f, .75f, 1, 1), "··· gyérítéssel");
            if (forecast.Count > 0 && thinned.Count > 0)
                ImGui.TextDisabled($"{forecast[^1].Year:0}-ban {Labels[(int)m].ToLowerInvariant()}: {Value(forecast[^1], m):0.#} · gyérítéssel {Value(thinned[^1], m):0.#} {Units[(int)m]}");
        }
    }

    private static void Dashed(ImDrawListPtr draw, List<StandForecastPoint> points, Measure m, Func<double, float, Vec2> at, uint colour, float dash, float gap)
    {
        float carry = 0; bool on = true;
        for (int i = 1; i < points.Count; i++) {
            Vec2 a = at(points[i - 1].Year, Value(points[i - 1], m)), b = at(points[i].Year, Value(points[i], m));
            float length = Vec2.Distance(a, b), t = 0;
            while (t < length) {
                float step = Math.Min((on ? dash : gap) - carry, length - t);
                if (on) draw.AddLine(Vec2.Lerp(a, b, t / length), Vec2.Lerp(a, b, (t + step) / length), colour, 2);
                t += step; carry += step;
                if (carry >= (on ? dash : gap) - 1e-3f) { carry = 0; on = !on; }
            }
        }
    }
}
