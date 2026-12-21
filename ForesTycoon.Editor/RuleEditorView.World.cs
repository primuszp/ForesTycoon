using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
using Vec4 = System.Numerics.Vector4;

namespace ForesTycoon.Editor;

/// <summary>The world side of the editor: opening its pages and rebuilding the test world from the map.</summary>
internal sealed partial class RuleEditorView
{
    private string appliedScenario;
    private TerrainMap appliedScenarioMap;
    private (Task<TerrainMap> Completion, string Key, long Version, string Revision) previewBuild;
    private readonly PreviewSync preview = new();
    private EditorPage? failedPage;
    private HashSet<int> stroke => ui.Map.Stroke;


    private TrialService trials => trialEditor.Service;

    internal void ShowTrialMapForTest(int map) => ui.Trial.Map = map;
    internal void ShowWorldTrial(WorldTrialResult result) { ShowPage(EditorPage.Trial); trials.Show(result); }
    /// <summary>Opens a page; on the map a layer and tile, on the soil and species pages the item at <paramref name="index"/>.</summary>
    internal void Show(EditorPage page, MapLayer? layer = null, int tile = -1, int index = 0)
    {
        ShowPage(page);
        if (layer is { } shown) ui.Map.Layer = shown;
        if (tile >= 0) ui.Map.SelectedTile = tile;
        if (page == EditorPage.Soils) ui.Soils.Selected = index;
        else if (page == EditorPage.Species) ui.Species.Selected = index;
    }
    /// <summary>A spring on the map, then some simulated time: shows where its water goes.</summary>
    internal void AddSpring(GameWorld world, int tile, double rate, double seconds)
    {
        document.Scene.PaintSprings(new[] { tile }, rate); ApplyProject(world, false); world.ExecutePendingCommands();
        for (int i = 0; i < seconds * 30; i++) world.Update(1.0 / 30);
    }
    internal void ShowSoilProfileForTest(int index) { Show(EditorPage.Soils, index: index); ui.Soils.ScrollToProfile = true; }


    /// <summary>The editor's test world is rebuilt from the map whenever the map or a type changes.</summary>
    private void ApplyScenario(GameWorld world, string what)
    {
        MarkDocumentChanged();
        try {
            document.World.Validate();
            var project = CollectProject(); project.Algorithms = null;
            RequestPreviewBuild(world, project);
            message = what + " A tesztvilág újraépítése folyamatban.";
        } catch (Exception e) when (e is System.IO.InvalidDataException or ArgumentException or InvalidOperationException) { message = e.Message; }
    }

    private void RequestPreviewBuild(GameWorld world, RuleProject project)
    {
        previewBuild = (world.RequestScenario(project.World, project), document.PreviewMapKey(), document.Version, document.Revision());
        statusFrame = -1000;
    }

    private void RefreshPreviewBuild(GameWorld world)
    {
        if (appliedScenarioMap != world.Map) { appliedScenario = null; appliedScenarioMap = null; statusFrame = -1000; }
        if (previewBuild.Completion?.IsCompleted != true) return;
        if (previewBuild.Completion.GetAwaiter().GetResult() == world.Map) {
            appliedScenario = previewBuild.Key; preview.Applied(previewBuild.Version, previewBuild.Revision);
            appliedScenarioMap = world.Map;
            message = world.SceneProblems.Count == 0 ? "A tesztvilág felépült."
                : $"A tesztvilág felépült, {world.SceneProblems.Count} építési hibával. {world.SceneProblems[0]}";
        } else {
            message = world.GenerationError ?? "A tesztvilág építése megszakadt.";
        }
        previewBuild = default;
        statusFrame = -1000;
    }

    /// <summary>Every finished edit reaches the running test world; only the map itself waits for the banner's rebuild.</summary>
    private void SyncPreview(GameWorld world)
    {
        NoteStepPage();
        if (previewBuild.Completion != null || world.BoundaryPending || !preview.Due(document.Version, document.Revision)) return;
        // A step is named once: a later apply of the same content (after a rebuild or a failed build) keeps the message as it is.
        object step = history.CurrentStep;
        string before = message, summary = step != null && step != announcedStep ? history.UndoSummary : "";
        if (Try(() => ApplyProject(world, false)) && assetError == null) {
            message = string.IsNullOrEmpty(summary) ? before : summary + " · a tesztvilágban él";
            announcedStep = step;
        }
    }
    private object announcedStep;
    // The page each undo step was made on: a change rejected later (after undo, or from another page) points back there.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, object> stepPages = new();
    private void NoteStepPage() { if (history.CurrentStep is { } step) stepPages.TryAdd(step, ui.Page); }
    private EditorPage BrokenPage() => history.CurrentStep is { } step && stepPages.TryGetValue(step, out var page) ? (EditorPage)page : ui.Page;
    private PreviewNeed PreviewState(bool idle) => preview.Need(previewBuild.Completion != null, PreviewCurrent(), idle, document.Version, document.Revision);

    private bool PreviewCurrent() => previewBuild.Completion == null && appliedScenario == document.PreviewMapKey();

    // ── Where the work stands: file, test world, game ────────────────────
    private (string Path, string Revision, string Key) sceneFile;
    private (long Version, string Key) sceneDocument;
    /// <summary>The scene file's content in the same normal form as the edited document; re-read only when the file changes.</summary>
    private string SceneFileKey()
    {
        try {
            string revision = RuleProjectFile.Revision(scenePath);
            if (revision == null) return null;
            if (sceneFile.Path != scenePath || sceneFile.Revision != revision) {
                var file = RuleProjectFile.Read(scenePath);
                if (file.Text == null) return null;
                sceneFile = (scenePath, file.Revision, SceneKey(RuleProject.FromProjectJson(file.Text)));
            }
            return sceneFile.Key;
        } catch (Exception e) when (Expected(e)) { return null; }
    }
    private bool sceneSaved;
    private int statusFrame = -1000;

    private string SceneDocumentKey()
    {
        if (sceneDocument.Key == null || sceneDocument.Version != document.Version)
            sceneDocument = (document.Version, SceneKey(CollectProject()));
        return sceneDocument.Key;
    }
    // The saved file and the edited document are compared in the form the game runs: migrated and normalised alike.
    private static string SceneKey(RuleProject project)
    {
        try { project = GameWorld.NormalizeRuleProject(project); } catch (Exception e) when (Expected(e)) { }
        return EditorDocument.RevisionOf(project);
    }

    private void SaveAll(GameWorld world) => world.AtTickBoundary(() => Try(() => SaveAllAtBoundary(world)));

    private void SaveAllAtBoundary(GameWorld world)
    {
        CompleteEdits(); document.Invalidate();
        ApplyWorkflowResult(workflow.SaveAll(CollectProject(), Runtime(world)));
        RefreshWorkshopRevision(world);
    }

    private void RefreshStatus()
    {
        // Check for external edits periodically. Only normalise changed documents.
        if (ImGui.GetFrameCount() - statusFrame > 30) {
            statusFrame = ImGui.GetFrameCount();
            sceneSaved = SceneFileKey() is string saved && saved == SceneDocumentKey();
        }
    }


    private bool scenarioBuilt;

    internal void ShowBiomes(int index = 0, int tab = 0) => biomeEditor.Show(index, tab);
    /// <summary>A rule that compares the biome number appears and the deletion warning opens; without it the warning closes.</summary>
    internal void ShowBiomeDeleteForTest(bool on)
    {
        document.Rules.RemoveAll(r => r.Id == "biom-proba");
        if (on) { document.Rules.Add(new() { Id = "biom-proba", Name = "Biompróba", Scope = "tile", Condition = "biome = 2" }); biomeEditor.OpenDeleteForTest(); }
        document.Invalidate(); ShowBiomes(2);
    }
    internal void ShowMissions(int index = 0) => missionEditor.Show(index);

    internal static WorldTrialResult RunWorldTrial(RuleProject baseline, RuleProject edited, int intensity, int seconds)
        => TrialService.Run(baseline, edited, intensity, seconds, baselineName: "Alapszabályok");
}
