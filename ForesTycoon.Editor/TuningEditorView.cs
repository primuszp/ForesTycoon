using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
using Vec4 = System.Numerics.Vector4;

namespace ForesTycoon.Editor;

/// <summary>The vehicles, game parameters, presentation and road surface pages.</summary>
internal sealed class TuningEditorView(EditorPageContext context, CurrentRulesView currentRules, PresentationSession presentation) : IDisposable
{
    private readonly PresentationEditorView presentationEditor = new(presentation, context);
    internal void StopAudition() => presentationEditor.StopAudio();
    internal void Poll() => presentationEditor.Poll();
    private bool? openRoads;
    /// <summary>Opens (or closes) the road matrix on Számok; it starts closed so the number list stays in view.</summary>
    internal void ShowRoads(bool open = true) => openRoads = open;
    public void Dispose() => presentationEditor.Dispose();
    private bool Try(Action action) => context.Try(action);
    private string message { set => context.SetMessage(value); }

    internal void VehiclesTab(GameWorld world)
    {
        EditorStyle.BeginPanel("vehicles", Vec2.Zero);
        int kind = currentRules.Vehicles.Kind;
        currentRules.Vehicles.DrawVehicleWorkspace(world, rule => NumberPlaces.Page(rule, "") == EditorPage.Vehicles
            && !rule.Contains("geometry", StringComparison.Ordinal) && rule != "vehicle.modelBinding"
            && (NumberPlaces.VehicleKind(rule) is { } own ? own == kind     // shared rules: the machines' to both machines
                : kind != VehicleGeometryView.FireTruckKind && (kind == 0) == rule.StartsWith("vehicle.", StringComparison.Ordinal)));
        EditorStyle.EndPanel();
    }

    internal void ParametersTab(GameWorld world)
    {
        EditorStyle.BeginPanel("parameters", Vec2.Zero);
        if (openRoads is { } open) { ImGui.SetNextItemOpen(open); openRoads = null; }
        if (ImGui.CollapsingHeader("Utak és burkolatok · burkolatmátrix")) RoadMatrix();
        currentRules.DrawTuning(world, rule => NumberPlaces.Page(rule, "") == EditorPage.Parameters);
        EditorStyle.EndPanel();
    }

    internal void PresentationTab(GameWorld world)
    {
        EditorStyle.BeginPanel("presentation", Vec2.Zero);
        presentationEditor.Draw(world);
        EditorStyle.EndPanel();
    }

    private static readonly (string Name, string Help)[] SurfaceNames = {
        (WorldEditorWidgets.PavingName("Asphalt"), "Burkolt út: drága, alig kopik és romlik."), (WorldEditorWidgets.PavingName("Macadam"), "Zúzottkő út: olcsóbb, esőben gyorsan romlik."),
        (WorldEditorWidgets.PavingName("Dirt"), "Épített földút: a járhatóságát a talaj és a talajvíz adja."), (WorldEditorWidgets.PavingName("Trail"), "Ideiglenes nyom a gépeknek; a forgalom vájja, idővel benő.") };
    private static readonly (string Label, string Effect, string[] Keys)[] SurfaceRows = {
        ("Építési költség (eFt/csempe)", "Gazdaság: kiadás építéskor.", new[] { "AsphaltBuild", "MacadamBuild", "DirtBuild", "TrailCost" }),
        ("Romlás szárazon (állapot/év)", "Időjárási útromlás csapadék nélkül.", new[] { "AsphaltWeather", "MacadamWeather", "DirtWeather", null }),
        ("Romlás esőben (állapot/év/eső)", "Időjárási útromlás az eső erősségével.", new[] { "AsphaltRainWeather", "MacadamRainWeather", "DirtRainWeather", null }),
        ("Gördülési ellenállás (Crr)", "Jármű: menetellenállás és fogyasztás. A földút és a nyom közös értéke.", new[] { "RollingAsphalt", "RollingGravel", "RollingDirt", "RollingDirt" }),
        ("Javítás az építési ár arányában", "Gazdaság: útjavítás költsége teljes kárnál (minden épített útnál közös).", new[] { "RoadRepairShare", "RoadRepairShare", "RoadRepairShare", null }),
        ("Faanyag-elérési távolság (m)", "Vízszintes puffer: az elérhető lábonálló faanyag becslése, átfedésnél egyszer számolva.", new[] { "AsphaltBufferMetres", "MacadamBufferMetres", "DirtBufferMetres", "TrailBufferMetres" }),
        ("Benövési idő (erdőév)", "A használatlan nyom ennyi idő alatt nő be.", new[] { null, null, null, "SkidTrailOvergrowYears" }) };

    internal static IEnumerable<string> SurfaceKeys => SurfaceRows.SelectMany(r => r.Keys).Where(k => k != null);

    /// <summary>The road theme of Számok: one row per quantity, one column per surface; a key shared by columns is edited once.</summary>
    private void RoadMatrix()
    {
        ImGui.TextWrapped("Az utak és nyomok számai. A tesztvilágra azonnal hatnak, a futó játékra az „Alkalmazás a játékban” után.");
        var usage = currentRules.Usage?.Invoke();
        var wear = usage?.Field("road.condition")?.Writers.FirstOrDefault(w => w.Kind == ForesTycoon.Editor.Core.UserKind.Engine);
        if (wear != null && EditorStyle.QuietButton("Útkopás szabálya ›", "Az a szabály, amely ezekből a számokból az utak állapotát számolja.")) currentRules.OpenUser?.Invoke(wear.Key);
        bool changed = false;
        if (ImGui.BeginTable("surface-table", 6, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV)) {
            ImGui.TableSetupColumn("Paraméter", ImGuiTableColumnFlags.WidthFixed, 230);
            foreach (var (name, _) in SurfaceNames) ImGui.TableSetupColumn(name, ImGuiTableColumnFlags.WidthFixed, 160);
            ImGui.TableSetupColumn("Hol hat");
            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0); EditorStyle.Text(HudTheme.Muted, "");
            for (int i = 0; i < SurfaceNames.Length; i++) {
                ImGui.TableSetColumnIndex(i + 1); EditorStyle.Title(SurfaceNames[i].Name);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(SurfaceNames[i].Help);
            }
            foreach (var (label, effect, keys) in SurfaceRows) {
                ImGui.TableNextRow(); ImGui.TableSetColumnIndex(0); ImGui.AlignTextToFramePadding(); ImGui.TextUnformatted(label);
                for (int i = 0; i < keys.Length; i++) {
                    ImGui.TableSetColumnIndex(i + 1);
                    int first = keys[i] == null ? -1 : Array.IndexOf(keys, keys[i]);
                    if (keys[i] == null) { ImGui.AlignTextToFramePadding(); ImGui.TextDisabled("—"); }
                    else if (first < i) { ImGui.AlignTextToFramePadding(); EditorStyle.Text(HudTheme.Muted, "= " + SurfaceNames[first].Name); }
                    else if (currentRules.TuningField(keys[i], label + i)) changed = true;
                }
                ImGui.TableSetColumnIndex(5);
                if (keys.Any(k => k != null && currentRules.TuningChanged(k))) {
                    if (EditorStyle.QuietButton("alap##" + label, "A sor értékei vissza az alapértékre.")) {
                        foreach (string k in keys.Where(k => k != null).Distinct()) currentRules.ResetTuning(k);
                        changed = true;
                    }
                    ImGui.SameLine();
                }
                ImGui.PushTextWrapPos(); EditorStyle.Text(HudTheme.Muted, effect); ImGui.PopTextWrapPos();
            }
            ImGui.EndTable();
        }
        if (changed) message = "Burkolat módosítva.";
    }

}
