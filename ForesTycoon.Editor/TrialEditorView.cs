using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
using Vec4 = System.Numerics.Vector4;

namespace ForesTycoon.Editor;

/// <summary>The rain trial: rain on the test world and what its rules change against a chosen base.</summary>
internal sealed class TrialEditorView(EditorPageContext context, MapEditorView map)
{
    internal TrialService Service { get; } = new();
    private TrialService trials => Service;
    private EditorSceneCommands scene => context.Scene;
    private ref int trialIntensity => ref context.Ui.Trial.Intensity;
    private ref int trialSeconds => ref context.Ui.Trial.Seconds;
    private bool Try(Action action) => context.Try(action);
    private static readonly string[] BaseNames = { "Alapszabályok", "Mentett változat" };

    internal void Draw(GameWorld world)
    {
        EditorStyle.BeginPanel("trial-settings", new Vec2(300, 0));
        EditorStyle.Section("Esős próba");
        ref var chosen = ref context.Ui.Trial.Base;
        string saved = context.SavedPath?.Invoke();
        bool hasSaved = File.Exists(saved);
        if (!hasSaved) chosen = TrialBase.DefaultRules;
        ImGui.TextUnformatted("Mihez hasonlítsuk?");
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##trial-base", BaseNames[(int)chosen]))
        {
            if (ImGui.Selectable(BaseNames[0], chosen == TrialBase.DefaultRules)) chosen = TrialBase.DefaultRules;
            if (ImGui.Selectable(BaseNames[1] + (hasSaved ? "" : " · még nincs mentve"), chosen == TrialBase.Saved, hasSaved ? ImGuiSelectableFlags.None : ImGuiSelectableFlags.Disabled)) chosen = TrialBase.Saved;
            ImGui.EndCombo();
        }
        ImGui.PushTextWrapPos(0);
        EditorStyle.Text(HudTheme.Muted, chosen == TrialBase.Saved ? $"A lemezen lévő {Path.GetFileName(saved)} fut a saját pályájával és szabályaival, mellette a mostani."
            : "Ugyanez a pálya fut a játék alapszabályaival, mellette a tieiddel. A talajok, fafajok és biomok mindkettőben a tieid.");
        ImGui.PopTextWrapPos();
        ImGui.Spacing();
        ImGui.SetNextItemWidth(-90); ImGui.SliderInt("Eső", ref trialIntensity, 0, 40);
        if (scene.World.Springs.Count > 0) ImGui.TextWrapped($"A pálya {scene.World.Springs.Count} forrása is folyik. 0 eső: csak a források.");
        ImGui.SetNextItemWidth(-90); ImGui.SliderInt("Időtartam (s)", ref trialSeconds, 10, 180);
        ImGui.TextWrapped($"{trialSeconds} játékmásodperc, kb. {trialSeconds / EcologyTime.DefaultGameSecondsPerYear * 12:0.#} erdőhónap.");
        bool busy = trials.IsBusy;
        if (EditorStyle.PrimaryButton(busy ? "Fut…" : "Próba indítása", !busy)) Start();
        if (trials.Error != null) { ImGui.PushTextWrapPos(0); EditorStyle.Text(HudTheme.Bad, "A próba hibát jelzett: " + trials.Error); ImGui.PopTextWrapPos(); }
        ImGui.EndChild(); ImGui.SameLine();

        EditorStyle.BeginPanel("trial-result", new Vec2(0, 0));
        if (trials.Result is { } result) Result(world, result);
        else ImGui.TextWrapped(trials.IsStopping ? "Az előző projekt próbája leáll…" : busy ? "A próba fut…"
            : "Indítsd el a próbát: itt jelenik meg, miben tér el a te változatod az alaptól az eső végén.");
        ImGui.EndChild();
    }

    private void Start() => Try(() => {
        var project = context.Capture();
        var chosen = context.Ui.Trial.Base;
        trials.Start(chosen == TrialBase.Saved ? SavedProject(context.SavedPath()) : DefaultRules(project), project,
            trialIntensity, trialSeconds, context.Revision(),
            chosen == TrialBase.Saved ? $"Mentett változat ({Path.GetFileName(context.SavedPath())}, ahogy a próba indításakor volt)" : BaseNames[0]);
    });
    private static RuleProject DefaultRules(RuleProject project) { var rules = GameWorld.DefaultRuleProject(); rules.World = project.World; return rules; }

    /// <summary>Read apart from the project workflow, which would take this for a reopening and accept outside changes to the file.</summary>
    internal static RuleProject SavedProject(string path)
    {
        string text = RuleProjectFile.Read(path).Text ?? throw new FileNotFoundException("A mentett fájl nem található.", path);
        var project = EditorProjectLoader.Prepare(RuleProject.FromProjectJson(text));
        return project.World != null ? project : throw new InvalidDataException("A mentett fájl nem tartalmaz pályát.");
    }

    private void Result(GameWorld world, WorldTrialResult result)
    {
        if (trials.IsStale(context.Revision()))
        {
            ImGui.PushStyleColor(ImGuiCol.ChildBg, EditorStyle.Fade(HudTheme.AmberAccent, .14f));
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vec2(10, 4));
            ImGui.BeginChild("trial-stale", new Vec2(0, ImGui.GetFrameHeight() + 8), ImGuiChildFlags.AlwaysUseWindowPadding, ImGuiWindowFlags.NoScrollbar);
            ImGui.PopStyleVar(); ImGui.PopStyleColor();
            ImGui.AlignTextToFramePadding(); EditorStyle.Text(HudTheme.AmberAccent, "Korábbi változat: azóta módosítottad a projektet.");
            ImGui.SameLine(Math.Max(ImGui.GetCursorPosX(), ImGui.GetWindowWidth() - ImGui.GetStyle().WindowPadding.X - EditorStyle.ButtonWidth("Próba újra")));
            if (ImGui.Button("Próba újra")) Start();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("A bal oldali beállításokkal fut.");
            ImGui.EndChild();
        }
        EditorStyle.Section("Eredmény");
        EditorStyle.Text(HudTheme.Muted, $"Alap: {result.BaselineName} · eső {result.Intensity} · {result.Seconds} s · a próba végén");
        if (ImGui.BeginTable("trial-metrics", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.BordersInnerV))
        {
            ImGui.TableSetupColumn("Mérőszám", ImGuiTableColumnFlags.WidthStretch, 2.4f);
            foreach (string title in new[] { "Alap", "Tiéd", "Különbség" }) ImGui.TableSetupColumn(title, ImGuiTableColumnFlags.WidthStretch, 1);
            ImGui.TableHeadersRow();
            foreach (var metric in result.Metrics)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.TextUnformatted(metric.Name);
                ImGui.TableNextColumn(); ImGui.TextUnformatted(metric.Show(metric.Baseline));
                ImGui.TableNextColumn(); ImGui.TextUnformatted(metric.Show(metric.Edited));
                ImGui.TableNextColumn(); EditorStyle.Text(metric.Verdict > 0 ? HudTheme.Good : metric.Verdict < 0 ? HudTheme.Bad : HudTheme.Muted, metric.ShowDifference());
            }
            ImGui.EndTable();
        }
        ImGui.Spacing();
        EditorStyle.Text(HudTheme.Muted, "Nehezen járható: 0,5 alatti járhatóság. Elöntött: 50 mm-nél több felszíni víz.");
        ImGui.Spacing();
        var (columns, rows) = world.TileGrid;
        if (!result.Fits(columns, rows))
        {
            ImGui.TextWrapped("A térképek nem rajzolhatók ki: a próba pályája más méretű, mint a tesztvilág. "
                + (context.WorldCurrent() ? "Futtasd újra a próbát." : "Építsd újra a tesztvilágot."));
            return;
        }
        EditorStyle.Tabs("trial-map", new[] { "Járhatóság", "Felszíni víz" }, ref context.Ui.Trial.Map);
        bool water = context.Ui.Trial.Map == 1;
        float width = (ImGui.GetContentRegionAvail().X - 20) / 3;
        var size = new Vec2(width, Math.Min(width * result.Rows / Math.Max(1, result.Columns), Math.Max(120, ImGui.GetContentRegionAvail().Y - 110)));
        void Panel(string title, Func<int, Vec4> colour, string id)
        {
            ImGui.BeginGroup(); EditorStyle.Text(HudTheme.Parchment, title);
            map.DrawTiles(world, id, colour, false, size); ImGui.EndGroup();
        }
        Func<int, Vec4> Side(TrialSide side) => water ? t => WaterColour(side, t) : t => side.Unpaved[t] ? TrafficColour(side.Traffic[t]) : Paved;
        Panel("Alap", Side(result.Baseline), "trial-base"); ImGui.SameLine(0, 10);
        Panel("Tiéd", Side(result.Edited), "trial-edit"); ImGui.SameLine(0, 10);
        Panel("Különbség", t => DifferenceColour(Gain(result, t, water)), "trial-difference");
        if (water) Legend(new[] { (Dry, "száraz"), (Flooded, "100 mm vagy több"), (Lake, "tó, folyó") }); else MapLegendTraffic();
        Legend(new[] { (Better, "nálad jobb"), (Worse, "nálad rosszabb"), (Same, "nincs érdemi eltérés"), (OneSided, water ? "csak az egyikben tó vagy folyó" : "csak az egyikben burkolt") });
    }

    private static readonly Vec4 Paved = new(.45f, .45f, .45f, 1), Same = new(.30f, .31f, .30f, 1), Better = new(.30f, .75f, .35f, 1), Worse = new(.85f, .28f, .22f, 1),
        OneSided = new(.62f, .45f, .80f, 1), Lake = new(.10f, .20f, .50f, 1), Dry = new(.30f, .27f, .20f, 1), Flooded = new(.30f, .62f, .95f, 1);
    private static Vec4 WaterColour(TrialSide side, int t) => side.Lake[t] ? Lake
        : Mix(Dry, Flooded, (float)Math.Sqrt(Math.Clamp((side.Water[t] - .5) / 100, 0, 1)));

    /// <summary>How much better the edited side is on a tile, -1 to 1; less water counts as better. NaN where only one side has a road or open water.</summary>
    internal static double Gain(WorldTrialResult result, int t, bool water)
    {
        var (a, b) = (result.Baseline, result.Edited);
        if (water ? a.Lake[t] != b.Lake[t] : a.Unpaved[t] != b.Unpaved[t]) return double.NaN;
        if (water) return a.Lake[t] || Math.Abs(b.Water[t] - a.Water[t]) < 1 ? 0 : Math.Clamp((a.Water[t] - b.Water[t]) / 50, -1, 1);
        return !a.Unpaved[t] || Math.Abs(b.Traffic[t] - a.Traffic[t]) < .01 ? 0 : Math.Clamp((b.Traffic[t] - a.Traffic[t]) / .5, -1, 1);
    }
    // A real difference starts well away from grey, so a small one is still seen.
    private static Vec4 DifferenceColour(double gain) => double.IsNaN(gain) ? OneSided : gain == 0 ? Same : Mix(Same, gain > 0 ? Better : Worse, .35f + .65f * (float)Math.Abs(gain));
}
