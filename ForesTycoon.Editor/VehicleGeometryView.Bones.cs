using System;
using System.IO;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;

namespace ForesTycoon.Editor;

/// <summary>Which bone of the chosen model plays each moving part, and what moves it. Paired by name; a person only fixes what the names miss.</summary>
internal sealed partial class VehicleGeometryView
{
    private string[] boneFiles, bones;
    private string bonesFile, presentationRevision;
    private PresentationProfile presentation;

    private PresentationProfile EditedPresentation()
    {
        string revision = context.Revision();
        if (presentation == null || revision != presentationRevision) {
            presentation = context.Draft() is { } draft ? new(draft.Presentation) : PresentationProfile.Default; presentationRevision = revision;
        }
        return presentation;
    }

    private void DrawBindingBones()
    {
        if (Kind is not (1 or 2)) return;
        string machine = MachineModelFile.Key(Kind == 1 ? ForestMachineKind.Forwarder : ForestMachineKind.Harvester);
        var binding = EditedPresentation().MachineModels[machine];
        void Edit(Func<MachineModelBinding, MachineModelBinding> change) {
            int kind = Kind;
            if (context.EditPresentation(p => p.MachineModels[machine] = change(p.MachineModels[machine]))) geometrySurveyed[kind] = false;
        }
        EditorStyle.Section("Modell és mozgó részei");
        boneFiles ??= MachineModelFile.Candidates();
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##machine-model", Path.GetFileName(binding.File))) {
            foreach (string file in boneFiles)
                if (ImGui.Selectable(file, file == binding.File) && file != binding.File) Edit(_ => new() { File = file });
            ImGui.EndCombo();
        }
        if (bonesFile != binding.File) {
            bonesFile = binding.File;
            try { bones = File.Exists(MachineModelFile.FullPath(binding.File)) ? MachineModelFile.Bones(binding.File) : null; }
            catch (Exception e) when (e is IOException or InvalidDataException or System.Text.Json.JsonException) { bones = null; }
        }
        if (bones == null) { EditorStyle.Text(HudTheme.AmberAccent, "Ez a modell nincs telepítve ezen a gépen."); return; }
        var parts = MachineModels.Parts[machine]; int[] paired = MachineModels.Pair(machine, binding, bones);
        if (ImGui.BeginTable("machine-bones", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX)) {
            foreach (var (label, share) in new[] { ("Rész", 1.25f), ("Csont a modellben", 1.15f), ("Ez mozgatja", .95f) }) ImGui.TableSetupColumn(label, ImGuiTableColumnFlags.WidthStretch, share);
            ImGui.TableHeadersRow();
            for (int i = 0; i < parts.Count; i++) {
                var part = parts[i]; bool chosen = binding.Bones.ContainsKey(part.Bone), shared = paired[i] >= 0 && paired.Count(b => b == paired[i]) > 1;
                ImGui.TableNextRow(); ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding();
                EditorStyle.Text(paired[i] < 0 || shared ? HudTheme.Bad : HudTheme.Parchment, part.Name);
                if (shared && ImGui.IsItemHovered()) ImGui.SetTooltip("Ugyanezt a csontot egy másik rész is használja.");
                ImGui.TableNextColumn(); ImGui.SetNextItemWidth(-1);
                string shown = paired[i] >= 0 ? bones[paired[i]] + (chosen ? "" : " · auto") : "hiányzik: válassz csontot";
                if (ImGui.BeginCombo("##bone-" + part.Bone, shown)) {
                    if (ImGui.Selectable("Név alapján", !chosen) && chosen)
                        Edit(b => b with { Bones = b.Bones.Where(p => p.Key != part.Bone).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal) });
                    foreach (string bone in bones.Where(n => n.Length > 0).Distinct())
                        if (ImGui.Selectable(bone, paired[i] >= 0 && bones[paired[i]] == bone))
                            Edit(b => b with { Bones = b.Bones.Where(p => p.Key != part.Bone && p.Value != bone).Append(new(part.Bone, bone)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal) });
                    ImGui.EndCombo();
                }
                ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); EditorStyle.Text(HudTheme.Muted, part.MovedBy);
            }
            ImGui.EndTable();
        }
        int missing = paired.Count(b => b < 0);
        if (missing > 0) EditorStyle.Text(HudTheme.AmberAccent, $"{missing} rész csont nélkül maradt: a játék ezeket egyszerű gémmel pótolja, vagy nem mozgatja.");
        if (EditorStyle.QuietButton("Megnézem mozgás közben", "A mozgáspróba megnyitása ezzel a modellel.")) geometryTab = GeometryMotionTab;
    }
}
