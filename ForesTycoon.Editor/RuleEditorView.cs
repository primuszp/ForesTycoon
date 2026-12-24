using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ImGuiNET;
using ForesTycoon.Rules;
using Vec2 = System.Numerics.Vector2;

namespace ForesTycoon.Editor
{
    /// <summary>
    /// Composition host for editor pages, project lifecycle, navigation and the preview world.
    /// </summary>
    internal sealed partial class RuleEditorView
    {

        private readonly EditorDocument document = new();
        private readonly EditorUiState ui = new();
        private readonly SoilEditorView soilEditor;
        private readonly SpeciesEditorView speciesEditor;
        private readonly TreeShapeEditorView treeEditor;
        private readonly MapEditorView mapEditor;
        private readonly BiomeEditorView biomeEditor;
        private readonly MissionEditorView missionEditor;
        private readonly TuningEditorView tuningEditor;
        private readonly TrialEditorView trialEditor;
        private readonly ContentLibraryView libraryEditor;
        private readonly SoundBookView soundEditor;
        private string message = "";
        private string projectLoadError;
        internal string ProjectLoadError => projectLoadError;
        private readonly CurrentRulesView currentRules;
        private readonly BehaviorEditorView behaviors;
        private readonly SandboxSession sandbox = new();
        internal SandboxSession Simulation => sandbox;
        internal bool ShowWorldPreview { get; set; }
        internal void RunSandboxAt(int speed) {
            sandbox.Speed = speed;
            if (sandbox.IsPaused) sandbox.TogglePause();
        }
        internal void AdvanceSandbox(GameWorld world, double elapsed)
        {
            RefreshProjectOperations(world);
            if (!mapEditor.AdvanceThinningPreview(world)) sandbox.Advance(world, elapsed);
        }

        internal RuleEditorView(string modelPath = null, bool explicitProject = false)
        {
            workflow = new(RuleProject.DefaultPath, WorldLoader.OpeningScenePath()
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ForesTycoon", "scenes", "opening.json"));
            var context = new EditorPageContext(document.Scene, ui, ApplyScenario, ApplyProject, Try, text => message = text,
                ShowPage, PreviewCurrent, document.Capture, document.Revision, hook => ruleWorkspace.OpenHook(hook),
                prefixes => Usage().ReadersOf(prefixes), OpenUser, () => scenePath);
            soilEditor = new(context); treeEditor = new(context); speciesEditor = new(context, treeEditor);
            mapEditor = new(context);
            biomeEditor = new(context, mapEditor); missionEditor = new(context); trialEditor = new(context, mapEditor);
            currentRules = new(document.Tuning, document.Scene.SetTuning, ui.SystemMap, ui.Vehicles, document.Library.Notes, document.Library.SetNotes) { Usage = Usage, OpenUser = OpenUser, Draft = document.Capture, Revision = document.Revision, EditPresentation = change => Try(() => new PresentationSession(document).Edit(change)), Batch = (summary, change) => document.History.Execute(summary, change), OpenNumber = name => OpenNumber(GameTuning.Specs.FirstOrDefault(s => s.Name == name)?.Id ?? name) };
            tuningEditor = new(context, currentRules, new PresentationSession(document)); libraryEditor = new(new PresentationSession(document), context); soundEditor = new(new PresentationSession(document), context);
            behaviors = new(document.Behaviors, ui.Behaviors);
            dynamicsEditor = new(document.Dynamics, ui.Dynamics, ui.FlowEquation);
            ruleWorkspace = new(new(context, RuleItems, document.RuleBook, document.Library, behaviors, dynamicsEditor, () => projectInitialized, () => projectPath, () => liveStatus,
                key => RuleDefaults.CanRestore(document, key) || RuleNumbers.TuningChanged(document, CatalogRules(key)),
                key => document.History.Execute("alapértelmezés visszaállítása", () => { RuleDefaults.Restore(document, key); RuleNumbers.ResetTuning(document, CatalogRules(key)); }),
                Numbers, (key, id, value) => RuleNumbers.Set(document, key, id, value), Usage, OpenUser));
            if (modelPath == null) return;
            string path = Path.GetFullPath(modelPath);
            // The game's opening scene keeps the separate link to the running game's rules.
            bool openingScene = !explicitProject && path == scenePath;
            if (!openingScene) projectPath = ProjectPaths.PublishedPath(path);
            try {
            pendingProject = workflow.ReadSource(path);
            if (explicitProject || openingScene) {
                pendingProject.World ??= GameWorld.DefaultScenario();
                pendingScenePath = path;
            }
            } catch (Exception e) when (Expected(e)) { projectLoadError = e.Message; }
        }

        internal void Draw(GameWorld world, ref bool open, bool standalone = false)
        {
            mapEditor.Observe(open ? world.Forest : null);
            RefreshProjectOperations(world);
            if (!open) return;
            EnsureProject(world);
            var flags = ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
            if (standalone) flags |= ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoTitleBar;
            // The shell draws its own bars edge to edge; pages get their padding from the body.
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vec2.Zero);
            bool visible = ImGui.Begin("Világszerkesztő", ref open, flags);
            ImGui.PopStyleVar();
            if (!visible) { ImGui.End(); return; }
            currentRules.EnsureCatalog(world);
            RefreshWorkshopRevision(world);
            Shell(world, standalone);
            ImGui.End();
        }

        private bool Try(Action action) { try { action(); return true; } catch (Exception e) when (Expected(e)) { message = e.Message; return false; } }
        private static bool Expected(Exception e) => EditorErrors.Expected(e);
    }
}
