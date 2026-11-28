using System;
using System.IO;
using ForesTycoon.Rules;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;

namespace ForesTycoon.Editor;

/// <summary>The scene document: one file holds the map, missions and rules. The header's Jelenet menu opens and saves it.</summary>
internal sealed partial class RuleEditorView
{
    private string scenePath { get => workflow.ScenePath; set => workflow.ScenePath = value; }
    private string scenePathEdit;
    private (System.Threading.Tasks.Task<TerrainMap> Completion, string Path) savedPreview;

    private bool EditingGameScene => WorldLoader.OpeningScenePath() is string game && Path.GetFullPath(scenePath) == Path.GetFullPath(game);

    /// <summary>The Jelenet button and its menu; Ctrl+O opens it.</summary>
    private void SceneMenu(GameWorld world)
    {
        if (ImGui.Button("Jelenet…") || ImGui.GetIO().KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.O)) { scenePathEdit = scenePath; ImGui.OpenPopup("scene-menu"); }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Megnyitás, mentés, mentés másként · Ctrl+O");
        if (!ImGui.BeginPopup("scene-menu")) return;
        ImGui.BeginDisabled(savingScene || publishing);
        string gameScene = WorldLoader.OpeningScenePath();
        EditorStyle.Section("Aktív jelenet");
        ImGui.TextUnformatted(Path.GetFullPath(scenePath));
        if (EditingGameScene) EditorStyle.Text(HudTheme.Good, "Ez a játék indulójelenete: mentés után a játék ezt futtatja.");
        bool unsaved = !statusCache.SceneSaved;
        if (unsaved) EditorStyle.Text(HudTheme.AmberAccent, "Mentetlen módosítás: megnyitás előtt mentsd, különben elvész.");
        ImGui.Spacing();
        if (ImGui.Button("Mentés · Ctrl+S", new Vec2(220, 0))) { Try(() => SaveAll(world)); ImGui.CloseCurrentPopup(); }

        EditorStyle.Section("Másik fájl");
        ImGui.SetNextItemWidth(520);
        ImGui.InputText("##scene-path", ref scenePathEdit, 1024);
        if (ImGui.Button("Megnyitás", new Vec2(140, 0))) { Try(() => OpenScene(world, scenePathEdit)); ImGui.CloseCurrentPopup(); }
        ImGui.SameLine();
        if (ImGui.Button("Mentés másként", new Vec2(140, 0))) {
            Try(() => SaveScene(world, scenePathEdit));
            ImGui.CloseCurrentPopup();
        }

        EditorStyle.Section("Játékmentés a tesztvilágban");
        ImGui.SetNextItemWidth(520);
        ImGui.InputText("##save-path", ref worldPath, 1024);
        ImGui.BeginDisabled(world.GenerationPending || savedPreview.Completion != null);
        if (ImGui.Button("Mentett birtok megnyitása")) {
            Try(() => OpenSavedPreview(world, worldPath));
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndDisabled();

        EditorStyle.Section("Kiindulás");
        if (ImGui.Button("Új generált pálya", new Vec2(220, 0))) {
            Try(() => BeginNewScene(world, GameWorld.DefaultScenario()));
            ImGui.CloseCurrentPopup();
        }
        if (gameScene != null && ImGui.Button("A játék nyitójelenete", new Vec2(220, 0))) { Try(() => OpenScene(world, gameScene)); ImGui.CloseCurrentPopup(); }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(gameScene);
        if (ImGui.Button("Az eredeti nyitójelenet másolata", new Vec2(220, 0))) {
            Try(() => BeginNewScene(world, WorldLoader.OpeningProject().World));
            ImGui.CloseCurrentPopup();
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("A beépített generátor kezdővilága, ahogy a szerkesztés előtt volt.");
        ImGui.EndDisabled(); ImGui.EndPopup();
    }

    internal void OpenSavedPreview(GameWorld world, string path)
    {
        string file = Path.GetFullPath(path);
        savedPreview = (world.RequestLoad(file, SaveRuntimePolicy.MigrateForeign), file);
        message = "A mentett birtok betöltése folyamatban.";
    }

    private void RefreshSavedPreview(GameWorld world)
    {
        if (savedPreview.Completion?.IsCompleted != true) return;
        if (savedPreview.Completion.GetAwaiter().GetResult() == world.Map) {
            UseWorldFile(world, savedPreview.Path);
            message = $"Mentett tesztvilág megnyitva a(z) {world.SimulationTick}. lépésnél.";
        } else message = world.GenerationError ?? "A mentés betöltése megszakadt.";
        savedPreview = default;
        statusFrame = -1000;
    }

    private void BeginNewScene(GameWorld world, WorldScenario scenario)
    {
        CompleteEdits();
        var project = CollectProject();
        project.World = scenario;
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ForesTycoon", "scenes");
        string destination = Path.Combine(directory, $"palya-{Guid.NewGuid():N}.project.json");
        LoadProject(world, project);
        projectPath = scenePath = destination;
        scenarioBuilt = true;
        ApplyScenario(world, "Új jelenet. A Jelenet menüben választhatsz mentési helyet.");
    }

    private void SaveScene(GameWorld world, string destination = null, RuleProject snapshot = null)
    {
        CompleteEdits();
        ApplyWorkflowResult(workflow.BeginSceneSave(snapshot ?? CollectProject(), Runtime(world), destination));
    }

    private void OpenScene(GameWorld world, string path)
    {
        CompleteEdits();
        var operation = workflow.OpenScene(path, Runtime(world), project => {
            LoadProject(world, project);
            RequestPreviewBuild(world, EditorDocument.ForSandbox(project));
        });
        scenarioBuilt = true;
        ApplyWorkflowResult(operation);
    }
}
