using System;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
using Vec4 = System.Numerics.Vector4;

namespace ForesTycoon.Editor;

/// <summary>
/// The vehicle page, in the order a designer works: lay out the axles, tie them to the model, then watch the rig drive.
/// Every field here is the same tunable the rule project saves; nothing reaches the world before it is applied.
/// </summary>
internal sealed partial class VehicleGeometryView
{
    internal const int GeometryLayoutTab = 0, GeometryBindingTab = 1, GeometryTrialTab = 2, GeometryMotionTab = 3, GeometryOperatingTab = 4;
    private static readonly string[] GeometryKinds = { "Tehergépkocsi", "Forwarder", "Harvester / processzor", "Tűzoltóautó", "Kisvasút", "Erdészautó", "Vonszoló", "Dózer", "Billencs" };
    internal const int FireTruckKind = MotionTrial.FireEngine, TrainKind = MotionTrial.Train;
    private static readonly string[] GeometryTabs = { "1 · Tengelyelrendezés", "2 · Modellkötés", "3 · Pályapróba", "4 · Mozgáspróba", "Üzemi adatok" };
    // Fixed chassis have no editable axle layout. Their numbers stay on their original pages.
    private static bool HasTab(int kind, int tab) => kind < FireTruckKind || tab == GeometryMotionTab ||
        kind <= TrainKind && tab == GeometryOperatingTab;
    private static int DefaultTab(int kind) => kind > TrainKind ? GeometryMotionTab : GeometryOperatingTab;
    private ref int geometryPreviewKind => ref context.Ui.Kind;
    internal int Kind => context.Ui.Kind;
    private ref int geometryTab => ref context.Ui.Tab;
    private static readonly Vec4[] GeometryColours = {
        new(.42f,.76f,1,1), new(1,.72f,.28f,1), new(.62f,.88f,.47f,1), new(.85f,.58f,.95f,1),
        new(1,.5f,.44f,1), new(.45f,.9f,.85f,1), new(.91f,.83f,.58f,1), new(.72f,.75f,1,1) };

    internal void SelectGeometryTabForTest(int kind, int tab) { geometryPreviewKind = kind; geometryTab = tab; if (kind < geometrySurveys.Length) { geometrySurveys[kind] = null; geometrySurveyed[kind] = false; } }

    internal void DrawVehicleGeometryPreview(GameWorld world) => DrawVehicleWorkspace(world, rule => NumberPlaces.ShowsOnVehicle(rule, Kind));

    internal void DrawVehicleWorkspace(GameWorld world, Func<string, bool> operatingRules)
    {
        context.EnsureCatalog(world);
        if (!HasTab(Kind, geometryTab)) geometryTab = DefaultTab(Kind);
        DrawGeometryHeader();
        if (!HasTab(Kind, geometryTab)) geometryTab = DefaultTab(Kind);   // whatever changed the kind this frame
        WorkCycleLinks();
        if (geometryTab == GeometryOperatingTab) { context.DrawTuning(world, operatingRules); return; }
        if (geometryTab == GeometryMotionTab) { DrawMotionTrial(world); return; }
        var tuning = GeometryTuning(out string problem);
        RigProfile profile = null;
        if (tuning != null) try { profile = GeometryProfile(tuning); profile.Validate(); }
            catch (ArgumentException ex) { problem = ex.Message; profile = null; }
        if (geometryTab == GeometryLayoutTab) DrawGeometryLayout(profile, problem);
        else if (profile == null) { ImGui.PushTextWrapPos(); EditorStyle.Text(HudTheme.Bad, problem); ImGui.PopTextWrapPos(); }
        else if (geometryTab == GeometryBindingTab) DrawGeometryBinding(profile, tuning);
        else DrawGeometryTrial(profile);
    }

    /// <summary>A kind without the open tab shows its operating data; coming back to a full vehicle reopens the tab you were on.</summary>
    internal void SelectKind(int kind)
    {
        if (!HasTab(kind, geometryTab)) { context.Ui.TabBeforeFireTruck ??= geometryTab; geometryTab = DefaultTab(kind); }
        else if (kind < FireTruckKind && Kind >= FireTruckKind && context.Ui.TabBeforeFireTruck is { } before) { geometryTab = before; context.Ui.TabBeforeFireTruck = null; }
        geometryPreviewKind = kind;
    }

    private void DrawGeometryHeader()
    {
        for (int i = 0; i < GeometryKinds.Length; i++) {
            if (i > 0) {
                ImGui.SameLine(0, 4);
                if (ImGui.GetContentRegionAvail().X < ImGui.CalcTextSize(GeometryKinds[i]).X + 30) ImGui.NewLine();
            }
            bool active = i == geometryPreviewKind;
            if (active) ImGui.PushStyleColor(ImGuiCol.Button, EditorStyle.Fade(HudTheme.AmberAccent, .3f));
            if (ImGui.Button(GeometryKinds[i] + "##kind")) SelectKind(i);
            if (active) ImGui.PopStyleColor();
        }
        ImGui.SameLine(0, 18); ImGui.AlignTextToFramePadding(); ImGui.TextDisabled("(?)");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("A modellkötés azonnal látszik. Az új tengelyelrendezést a jármű\na következő szolgálatba álláskor kapja meg; a mozgó szerelvény nem alakul át menet közben.");
        int[] tabs = Enumerable.Range(0, GeometryTabs.Length).Where(tab => HasTab(Kind, tab)).ToArray();
        int shown = Math.Max(0, Array.IndexOf(tabs, geometryTab));
        EditorStyle.Tabs("geometry-tab" + tabs.Length, tabs.Select(tab => GeometryTabs[tab]).ToArray(), ref shown);
        geometryTab = tabs[shown];
    }

    /// <summary>The vehicle's work cycle and the graphs bound to it, each opening where it is edited.</summary>
    private void WorkCycleLinks()
    {
        if (geometryPreviewKind >= NumberPlaces.VehicleAgents.Length || NumberPlaces.VehicleAgents[geometryPreviewKind] is not { } agent || context.Usage() is not { } usage) return;
        var users = usage.ForObject(agent).Where(u => u.Kind is ForesTycoon.Editor.Core.UserKind.Machine or ForesTycoon.Editor.Core.UserKind.Graph).ToList();
        if (users.Count == 0) return;
        ImGui.AlignTextToFramePadding(); EditorStyle.Text(HudTheme.Muted, "Munkaciklus és szabályok:");
        foreach (var user in users) {
            string label = RuleCatalogPresentation.UserLabel(user);
            ImGui.SameLine(0, 6);
            if (ImGui.GetContentRegionAvail().X < ImGui.CalcTextSize(label).X + ImGui.GetStyle().FramePadding.X * 2) ImGui.NewLine();
            if (ImGui.SmallButton(label + "##wc" + user.Key)) context.OpenUser(user.Key);
        }
    }

    private GameTuning GeometryTuning(out string problem)
    {
        problem = null;
        try { return GameTuning.FromOverrides(context.Tuning.Capture()); }
        catch (ArgumentException ex) { problem = ex.Message; return null; }
    }

    private RigProfile GeometryProfile(GameTuning tuning) => geometryPreviewKind == 0 ? VehicleGeometryProfiles.Truck(tuning) :
        VehicleGeometryProfiles.Machine(tuning, geometryPreviewKind == 1 ? ForestMachineKind.Forwarder : ForestMachineKind.Harvester);

    private string GeometryMachine => geometryPreviewKind == 1 ? "Forwarder" : "Processor";

    // ── Editing a tunable by its key ─────────────────────────────────────
    private bool FindGeometry(string key, out GameRuleDefinition rule, out int index)
    {
        foreach (var candidate in context.Catalog().Rules) {
            index = candidate.Parameters.FindIndex(p => p.Key == key);
            if (index >= 0) { rule = candidate; return true; }
        }
        rule = null; index = -1; return false;
    }

    internal double GetGeometry(string key) => FindGeometry(key, out var rule, out int index) ? rule.Parameters[index].Value : 0;

    internal void SetGeometry(string key, double value)
    {
        if (!FindGeometry(key, out var rule, out int index)) return;
        var p = rule.Parameters[index];
        context.SetValue(p.Key, Math.Clamp(value, p.Min, p.Max));
    }

    private void GeometryFieldLabel(string key, string label, string help, out RuleParameter parameter)
    {
        FindGeometry(key, out var rule, out int index); parameter = rule.Parameters[index];
        EditorStyle.ChangedDot(parameter.Changed);
        ImGui.AlignTextToFramePadding(); ImGui.TextUnformatted(label);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip($"{help}\nAlapérték: {parameter.Default:G6} {parameter.Unit} · tartomány: {parameter.Min:G6} – {parameter.Max:G6}");
        ResetButton(key, parameter);
    }

    private void ResetButton(string key, RuleParameter parameter)
    {
        if (!parameter.Changed) return;
        ImGui.SameLine(0, 8);
        if (EditorStyle.QuietButton("alap##" + key, $"Vissza az alapértékre: {parameter.Default:G6} {parameter.Unit}")) SetGeometry(key, parameter.Default);
    }

    private void GeometryNumber(string key, string label, string help, float speed = .02f)
    {
        GeometryFieldLabel(key, label, help, out var p);
        ImGui.SameLine(ImGui.GetContentRegionAvail().X * .62f); ImGui.SetNextItemWidth(-1);
        float value = (float)p.Value;
        if (ImGui.DragFloat("##" + key, ref value, speed, (float)p.Min, (float)p.Max, "%.2f " + p.Unit.Replace("%", "%%"), ImGuiSliderFlags.AlwaysClamp)) SetGeometry(key, Math.Round(value, 2));
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(help + "\nHúzás: hangolás · Ctrl+kattintás: beírás");
    }

    private void GeometryCount(string key, string label, string help)
    {
        GeometryFieldLabel(key, label, help, out var p);
        ImGui.SameLine(ImGui.GetContentRegionAvail().X * .62f);
        int count = (int)Math.Round(p.Value);
        for (int i = (int)p.Min; i <= (int)p.Max; i++) {
            if (i > (int)p.Min) ImGui.SameLine(0, 6);
            if (ImGui.RadioButton(i + "##" + key, count == i)) SetGeometry(key, i);
        }
    }

    private void GeometryChoice(string key, string help, params string[] options)
    {
        FindGeometry(key, out var rule, out int index);
        int current = (int)Math.Round(rule.Parameters[index].Value);
        for (int i = 0; i < options.Length; i++) {
            if (ImGui.RadioButton(options[i] + "##" + key, current == i)) SetGeometry(key, i);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(help);
        }
        ResetButton(key, rule.Parameters[index]);   // after the last choice, on its line
    }

    private static string GeometryUnitName(RigProfile profile, int unit)
    {
        int active = profile.Steering == SteeringGeometry.Articulated ? 2 : 1;
        if (unit < active) return active == 1 ? "Jármű" : unit == 0 ? "Első váz" : "Hátsó váz";
        return unit == active + profile.Trailers.Length - 1 ? "Pótkocsi" : "Forgózsámoly";
    }

    private static Vec4 GeometryGroupColour(RigProfile profile, string axleId)
    {
        var groups = profile.Axles.Select(a => VehiclePathStudy.AxleGroup(a.Id)).Distinct().ToList();
        return GeometryColours[Math.Max(0, groups.IndexOf(VehiclePathStudy.AxleGroup(axleId))) % GeometryColours.Length];
    }
}
