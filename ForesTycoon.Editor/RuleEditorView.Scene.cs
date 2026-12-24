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
    private string scenePathEdit, overwriteScene;
    private readonly WorldLoadSession savedPreview = new();

    private bool EditingGameScene => WorldLoader.OpeningScenePath() is string game && Path.GetFullPath(scenePath) == Path.GetFullPath(game);

    /// <summary>The Jelenet button and its menu; Ctrl+O opens it.</summary>
    private void SceneMenu(GameWorld world)
    {
        if (ImGui.Button("Jelenet…") || ImGui.GetIO().KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.O)) { scenePathEdit = scenePath; overwriteScene = null; ImGui.OpenPopup("scene-menu"); }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Megnyitás, mentés, mentés másként · Ctrl+O");
        if (!ImGui.BeginPopup("scene-menu")) return;
        ImGui.BeginDisabled(savingScene);
        string gameScene = WorldLoader.OpeningScenePath();
        EditorStyle.Section("Aktív jelenet");
        ImGui.TextUnformatted(Path.GetFullPath(scenePath));
        if (EditingGameScene) EditorStyle.Text(HudTheme.Good, "Ez a játék indulójelenete: mentés után a játék ezt futtatja.");
        bool unsaved = !sceneSaved;
        if (unsaved) EditorStyle.Text(HudTheme.AmberAccent, "Mentetlen módosítás: megnyitás előtt mentsd, különben elvész.");
        ImGui.Spacing();
        if (ImGui.Button("Mentés · Ctrl+S", new Vec2(220, 0))) { Try(() => SaveAll(world)); ImGui.CloseCurrentPopup(); }

        ImGui.BeginDisabled(unsaved);
        if (ImGui.Button("Erdőév · hegyaljai birtok")) {
            Try(() => OpenScene(world, WorldLoader.ForestYearPath()));
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndDisabled();
        EditorStyle.Section("Másik fájl");
        ImGui.SetNextItemWidth(520);
        ImGui.InputText("##scene-path", ref scenePathEdit, 1024);
        ImGui.BeginDisabled(unsaved);
        if (ImGui.Button("Megnyitás", new Vec2(140, 0))) { Try(() => OpenScene(world, scenePathEdit)); ImGui.CloseCurrentPopup(); }
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Mentés másként", new Vec2(140, 0))) {
            if (OverwritesOtherScene(scenePathEdit) && overwriteScene != scenePathEdit) overwriteScene = scenePathEdit;
            else { overwriteScene = null; Try(() => SaveScene(world, scenePathEdit)); ImGui.CloseCurrentPopup(); }
        }
        if (overwriteScene != null && overwriteScene == scenePathEdit)
            EditorStyle.Text(HudTheme.AmberAccent, "Ezen a helyen már van egy másik jelenet. A felülíráshoz nyomd meg újra a „Mentés másként” gombot.");

        EditorStyle.Section("Játékmentés a tesztvilágban");
        ImGui.SetNextItemWidth(520);
        ImGui.InputText("##save-path", ref worldPath, 1024);
        ImGui.BeginDisabled(world.GenerationPending || savedPreview.Pending);
        if (ImGui.Button("Mentett birtok megnyitása")) {
            Try(() => OpenSavedPreview(world, worldPath));
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndDisabled();

        EditorStyle.Section("Kiindulás");
        ImGui.BeginDisabled(unsaved);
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
        ImGui.EndDisabled();
        ImGui.EndDisabled(); ImGui.EndPopup();
    }

    internal void OpenSavedPreview(GameWorld world, string path)
    {
        if (!savedPreview.Start(world, path)) return;
        mapEditor.CancelMapGesture();
        message = "A mentett birtok betöltése folyamatban.";
    }

    private void RefreshSavedPreview(GameWorld world)
    {
        if (!savedPreview.TryFinish(world, out var load)) return;
        if (load.Applied) {
            UseWorldFile(world, load.Path);
            message = $"Mentett tesztvilág megnyitva a(z) {world.SimulationTick}. lépésnél.";
        } else message = load.Error ?? "A mentés betöltése megszakadt.";
        statusFrame = -1000;
    }

    private void UseNewScenePath()
    {
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ForesTycoon", "scenes");
        projectPath = scenePath = Path.Combine(directory, $"palya-{Guid.NewGuid():N}.project.json");
    }

    // Replacing the document also resets its undo history, so unsaved edits would be lost for good.
    private void RequireSavedScene()
    {
        statusFrame = -1000; RefreshStatus();
        if (!sceneSaved) throw new InvalidOperationException("Mentetlen módosítás: előbb mentsd a jelenetet.");
    }

    private void BeginNewScene(GameWorld world, WorldScenario scenario)
    {
        CompleteEdits(); RequireSavedScene();
        var project = CollectProject();
        project.World = scenario;
        LoadProject(world, project);
        UseNewScenePath();
        scenarioBuilt = true;
        ApplyScenario(world, "Új jelenet. A Jelenet menüben választhatsz mentési helyet.");
    }

    /// <summary>Saving here would replace a file that is not the open scene.</summary>
    internal bool OverwritesOtherScene(string path) => !string.IsNullOrWhiteSpace(path) && File.Exists(path) &&
        !string.Equals(Path.GetFullPath(path), Path.GetFullPath(scenePath), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private void SaveScene(GameWorld world, string destination = null, RuleProject snapshot = null)
    {
        CompleteEdits();
        ApplyWorkflowResult(workflow.BeginSceneSave(snapshot ?? CollectProject(), Runtime(world), destination));
    }

    private void OpenScene(GameWorld world, string path)
    {
        CompleteEdits(); RequireSavedScene();
        var operation = workflow.OpenScene(path, Runtime(world), project => {
            ActivateProject(world, project);
            RequestPreviewBuild(world, project.Clone());
        });
        scenarioBuilt = true;
        ApplyWorkflowResult(operation);
    }
}
