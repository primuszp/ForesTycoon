using System;
using System.IO;
using System.Linq;
using ForesTycoon.Rules;

namespace ForesTycoon.Editor;

internal sealed partial class RuleEditorView
{
    private RuleProject pendingProject;
    private string pendingScenePath;
    internal string InitialScenePath => pendingProject?.World?.InitialState != null ? pendingScenePath : null;
    private bool projectInitialized, useLiveObjects = true;
    private string projectPath { get => workflow.ProjectPath; set => workflow.ProjectPath = value; }
    private string worldPath = SaveGamePath.Default;
    private RuleWorldCatalog liveObjects;
    private string liveStatus = "";
    private DateTime nextObjectRead;
    private string objectSourcePath;
    private readonly DynamicsEditorView dynamicsEditor;
    private readonly ProjectWorkflow workflow;
    private bool publishing => workflow.IsPublishing;
    private bool savingScene => workflow.IsSavingScene;
    private static IProjectWorkflowRuntime Runtime(GameWorld world) => new SimulationProjectWorkflowRuntime(world);

    private void EnsureProject(GameWorld world)
    {
        if (!projectInitialized)
        {
            projectInitialized = true;
            if (pendingProject != null)
            {
                try {
                    LoadProject(world, pendingProject);
                    if (pendingScenePath != null) scenePath = pendingScenePath;
                    projectLoadError = null;
                }
                catch (Exception e) when (Expected(e)) { pendingProject = null; projectLoadError = e.Message; }
                finally { pendingScenePath = null; }
            }
            if (pendingProject == null)
            {
                var initial = world.RuleProjectDocument;
                if (document.Behaviors.Draft.Graphs.Count > 0 || document.Behaviors.Draft.Controllers.Count > 0)
                    initial.Behaviors = document.Behaviors.Capture();
                string loadError = projectLoadError;
                if (loadError != null) UseNewScenePath();
                LoadProject(world, initial);
                projectLoadError = loadError;
            }
            behaviors.ApplyProject = () => ApplyProject(world, false);
            behaviors.StoreGraphTemplate = graph => { ruleWorkspace.StoreTemplate(graph); message = "A gráf másolata a szabálytárban van; új kötés még nem jött létre."; };
            behaviors.StoreControllerTemplate = controller => { ruleWorkspace.StoreTemplate(controller); message = "A munkaciklus másolata a szabálytárban van."; };
            currentRules.RuleTarget = rule =>
            {
                var rules = document.Rules;
                int index = rules.FindIndex(r => r.Id == rule.Id || r.Template == rule.Id);
                if (index >= 0) return () => ShowRuleBook(index);
                var graph = behaviors.Graphs.FirstOrDefault(g => !g.Hook.StartsWith("tuning.", StringComparison.Ordinal)
                    && WorldBehaviorPolicy.Hooks.Any(h => h.Id == g.Hook && h.Kind == g.Kind && RuleWorkshopModel.HookBelongsTo(h, rule)));
                return graph == null ? null : () => ShowCommonRule("behavior:" + graph.Id);
            };
        }
        behaviors.Configure(WorldBehaviorPolicy.Hooks, dynamicsEditor.NamedValues(), key => PreviewValue(world, key));
        behaviors.ObjectSource = kind => {
            string agent = LogisticsRules.Agent(kind);
            var live = useLiveObjects ? liveObjects?.Objects.Where(o => o.Kind == agent).Select(o => (o.Id, o.Label)).ToList() : null;
            return live?.Count > 0 ? ("élő játék", live) : ("tesztvilág", world.BehaviorTargets(kind));
        };
        if (objectSourcePath != projectPath || DateTime.UtcNow >= nextObjectRead)
        {
            objectSourcePath = projectPath;
            nextObjectRead = DateTime.UtcNow.AddSeconds(1);
            try
            {
                if (RuleWorldCatalog.TryRead(projectPath) is { } catalog)
                {
                    liveObjects = catalog; liveStatus = $"{catalog.Source}: {catalog.Objects.Count} objektum · tick {catalog.Tick}";
                    if (DateTime.TryParse(catalog.PublishedUtc, out var published) && DateTime.UtcNow - published.ToUniversalTime() > TimeSpan.FromSeconds(15)) liveStatus += " · korábbi pillanatkép; frissítés kérhető";
                    if (catalog.Error != null) liveStatus += " · " + catalog.Error;
                }
                else { liveObjects = null; liveStatus = "Nincs élő játék-katalógus. A tesztvilág forrása külön választható."; }
            }
            catch (Exception e) { liveObjects = null; liveStatus = e.Message; }
        }
    }
    private void LoadProject(GameWorld world, RuleProject project)
        => ActivateProject(world, EditorProjectLoader.Prepare(project));

    private void ActivateProject(GameWorld world, RuleProject project)
    {
        workflow.EnsureIdle();
        project.World ??= world.RuleProjectDocument.World ?? WorldLoader.CaptureScenario(world);
        // Legacy maps without species use the built-in catalog, resolved once when the document opens.
        if (project.World.Species.Count == 0) project.World.Species = GameWorld.DefaultScenario().Species;
        document.Load(project);
        statusFrame = -1000;
        trials.Invalidate();
        projectLoadError = null;
        pendingProject = project;
        workflow.ResetDocument(document.Revision());
        ruleWorkspace.Reset(project);
        scenarioBuilt = false; appliedScenario = null; appliedScenarioMap = null; previewBuild = default; preview.Reset(); failedPage = null;
        mapEditor.ResetMapSelection();
        if (document.World != null) ui.Map.Seed = document.World.Seed;
        dynamicsEditor.ResetSelection();
        behaviors.Configure(WorldBehaviorPolicy.Hooks, DynamicsRuntime.Keys(project.Dynamics, GameWorld.RuleWorldFields), key => PreviewValue(world, key));
        behaviors.ResetSelection();
        currentRules.Load(world.DescribeCurrentRules());
    }
    internal RuleProject CollectProject() => document.Capture();
    private double PreviewValue(GameWorld world, string key)
    {
        if (useLiveObjects)
        {
            if (liveObjects == null) return double.NaN;
            if (key.StartsWith("stock.") && liveObjects.Stocks.TryGetValue(key[6..], out double stock)) return stock;
            if (liveObjects.Fields.TryGetValue(key, out double field)) return field;
            return double.NaN;
        }
        return dynamicsEditor.Read(world, key);
    }
    private string assetError;
    private double assetsCheckedAt;

    /// <summary>A missing model or sound can be put in place outside the editor: the warning goes once the files are there.</summary>
    private void RecheckAssets()
    {
        try { PresentationEditorView.ValidateAssets(new PresentationProfile(document.Presentation)); assetError = null; }
        catch (Exception e) when (Expected(e)) { assetError = e.Message; }
    }
    private void ApplyProject(GameWorld world, bool publish)
    {
        MarkDocumentChanged();
        if (publish) CompleteEdits();
        assetError = null;
        // A missing file stops publication; the test world still runs the rules.
        try { PresentationEditorView.ValidateAssets(new PresentationProfile(document.Presentation)); }
        catch (Exception e) when (!publish && Expected(e)) { assetError = e.Message; }
        ProjectOperation operation;
        if (publish) operation = workflow.Publish(CollectProject(), Runtime(world));
        else {
            var project = CollectProject();
            // Springs and missions sit on tiles of the map they were made for: until a new map is built the running one keeps its own.
            if (!PreviewCurrent() && project.World != null && world.RuleProjectDocument?.World is { } live) {
                var running = new RuleProject { World = live }.Clone().World!;   // a copy: the running world's own objects stay its own
                project.World.Springs = running.Springs; project.World.Missions = running.Missions;
            }
            try { operation = workflow.ApplyPreview(project, Runtime(world)); }
            catch (Exception e) { PreviewRejected(e.Message); throw; }
        }
        ApplyWorkflowResult(operation);
        if (assetError != null) message = "A tesztvilág a szabályokat megkapta, de egy modell vagy hang hiányzik: " + assetError;
    }
    private void PreviewRejected(string error) { preview.Rejected(document.Version, document.Revision(), error); failedPage = BrokenPage(); }
    private void RefreshProjectOperations(GameWorld world)
    {
        if (savedPreview.MapChanged(world)) mapEditor.CancelMapGesture();
        RefreshPreviewBuild(world);
        RefreshSavedPreview(world);
        trials.Poll(); tuningEditor.Poll(); libraryEditor.Poll(); soundEditor.Poll();
        foreach (var operation in workflow.Poll()) ApplyWorkflowResult(operation);
    }
    private void ApplyWorkflowResult(ProjectOperation operation)
    {
        statusFrame = -1000;
        // A publication reports on its own snapshot; a compiled one leaves the test world as it was.
        if (operation.Kind == ProjectOperationKind.PreviewApplied) preview.Applied(document.Version, document.Revision());
        else if (operation is { Kind: ProjectOperationKind.Published, SandboxApplied: true }) preview.Applied(-1, operation.DocumentRevision!);
        else if (operation is { Kind: ProjectOperationKind.Published, PreviewError: Exception previewError }) {
            preview.Rejected(-1, operation.DocumentRevision!, previewError.Message); failedPage = BrokenPage();
        }
        message = operation.Kind switch
        {
            ProjectOperationKind.PreviewApplied => "A teljes szabályprojekt alkalmazása naplózva a tesztvilágban.",
            ProjectOperationKind.DraftSaved => "Munkapéldány mentve. A játékban futó szabályokat nem módosította. " + operation.Path,
            ProjectOperationKind.SceneSaveStarted => "A jelenet ellenőrzése és mentése folyamatban…",
            ProjectOperationKind.SceneSaved => "Jelenet és szabályok mentve: " + operation.Path
                + (operation.DraftError == null ? "" : " · A munkapéldány nem mentődött: " + operation.DraftError.Message),
            ProjectOperationKind.SceneSaveFailed => "A jelenet nem menthető: " + operation.Error?.Message,
            ProjectOperationKind.PublishStarted => "Az algoritmusgráfok ellenőrzése és fordítása folyamatban. Az érvényes projekt fordítás után kerül a játékhoz.",
            ProjectOperationKind.Published when operation.Error != null => "A projekt közzétéve. A jelenet mentése nem indítható: " + operation.Error.Message,
            ProjectOperationKind.Published when operation.PreviewError != null => "A projekt közzétéve. A tesztvilág alkalmazása nem sikerült: " + operation.PreviewError.Message,
            ProjectOperationKind.Published => "A projekt közzétéve; a futó játék átveszi. " + (operation.SceneSaveStarted ? "A jelenet mentése folyamatban." : ""),
            ProjectOperationKind.PublishCancelled => "A fordítás / közzététel megszakítva. A munkapéldány megmaradt.",
            ProjectOperationKind.PublishFailed => operation.Error?.Message ?? "A közzététel nem sikerült.",
            ProjectOperationKind.SceneOpened => "Jelenet megnyitva: " + operation.Path,
            _ => message
        };
    }
    internal void StopBackgroundOperations(GameWorld world)
    {
        CompleteEdits();
        foreach (var operation in workflow.Stop())
            if (operation.Error != null) Console.Error.WriteLine(operation.Error.Message);
        mapEditor.Observe(null);
        trials.Dispose();
        treeEditor.Dispose(); tuningEditor.Dispose(); libraryEditor.Dispose(); soundEditor.Dispose();
        currentRules.Dispose();
        if (world == null || !projectInitialized) return;
        document.Invalidate();
        RefreshWorkshopRevision(world);
        if (!workshopVersions.Unsaved) return;
        try { workflow.SaveRecovery(CollectProject()); }
        catch (Exception e) { Console.Error.WriteLine("A helyreállítási munkapéldány mentése nem sikerült: " + e.Message); }
    }
    internal void ShowDynamics()
    {
        var flow = dynamicsEditor.Flows.FirstOrDefault(); var stock = dynamicsEditor.Stocks.FirstOrDefault();
        ShowCommonRule(flow != null ? "flow:" + flow.Id : stock != null ? "stock:" + stock.Id : "library");
    }
    internal void UseWorldFile(GameWorld world, string file)
    {
        worldPath = Path.GetFullPath(file);
        useLiveObjects = false;
        EnsureProject(world);
        // The checkpoint already contains the working estate, including edits made since scenario startup.
        scenarioBuilt = true;
        appliedScenario = null;
        appliedScenarioMap = null;
        mapEditor.ResetMapSelection();
    }
}
