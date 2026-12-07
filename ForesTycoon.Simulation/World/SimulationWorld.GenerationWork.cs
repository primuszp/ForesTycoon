using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace ForesTycoon;

partial class SimulationWorld
{
    private IEnumerator<int> generationWork;
    private object generationSpecies;
    private bool generationCommitted;
    private Exception generationFailure;
    private readonly HashSet<WorldReplacement> queuedGenerationRequests = new();
    private WorldReplacement activeGenerationRequest;
    private readonly List<IWorldCommand> generationInputs = new();
    internal bool GenerationPending => generationWork != null;
    internal bool GenerationCanCancel => GenerationPending && !generationCommitted;
    internal string GenerationStage { get; private set; } = "";
    internal string GenerationError { get; private set; }
    internal int LastForegroundWorkUnits { get; private set; }

    internal void RequestRegenerate(TerrainSettings settings, SoilLandscapeDefinition soils = null)
    {
        EnsureAvailable(allowFaulted: true);
        ArgumentNullException.ThrowIfNull(settings);
        RequestReplacement(GenerateWorldWork(settings, soils ?? SoilLandscapeDefinition.Default, null));
    }

    internal Task<TerrainMap> RequestScenario(WorldScenario scenario, RuleProject definition = null)
    {
        EnsureAvailable(allowFaulted: true);
        ArgumentNullException.ThrowIfNull(scenario);
        return RequestReplacement(PrepareScenarioWork(scenario, definition)).Completion;
    }

    private WorldReplacement RequestReplacement(IEnumerable<int> work)
    {
        var request = new WorldReplacement();
        // A failed operation cannot reach another valid boundary. Keep it isolated until a new world is published.
        if (faulted) {
            tickBoundaryActions.Clear();
            CancelQueuedGenerationRequests();
            BeginGeneration(work, request);
        } else {
            queuedGenerationRequests.Add(request);
            AtTickBoundary(() => {
                if (queuedGenerationRequests.Remove(request)) BeginGeneration(work, request);
            });
        }
        return request;
    }

    private void CancelQueuedGenerationRequests()
    {
        foreach (var request in queuedGenerationRequests) request.Complete(null);
        queuedGenerationRequests.Clear();
    }

    private IEnumerable<int> PrepareScenarioWork(WorldScenario scenario, RuleProject definition)
    {
        GenerationStage = "Jelenet ellenőrzése";
        var preparing = Task.Run(() =>
        {
            var project = definition?.Clone() ?? RuleProjectDocument;
            project.World = RuleProject.FromJson(new RuleProject { World = scenario }.ToJson()).World;
            project = NormalizeRuleProject(project); RequireAlgorithmRuntime(project.Algorithms);
            return (Project: project, Soils: SoilModel(project.World));
        });
        while (SimulationWork.TaskPending(preparing)) yield return SimulationWork.Wait();
        var prepared = preparing.GetAwaiter().GetResult();
        foreach (int unit in GenerateWorldWork(ScenarioSettings(prepared.Project.World), prepared.Soils, prepared.Project)) yield return unit;
    }

    private void BeginGeneration(IEnumerable<int> work, WorldReplacement request)
    {
        DisposeGenerationWork();
        activeGenerationRequest?.Complete(null);
        activeGenerationRequest = request;
        generationInputs.Clear(); generationCommitted = false;
        generationWork = work.GetEnumerator();
        generationSpecies = worldSpecies;
        generationFailure = null; GenerationError = null; GenerationStage = "Pálya előkészítése";
    }

    internal bool IsPreparing(WorldReplacement request) => request == activeGenerationRequest && GenerationPending;

    internal void CancelReplacement(WorldReplacement request)
    {
        if (queuedGenerationRequests.Remove(request)) request.Complete(null);
        else if (IsPreparing(request) && GenerationCanCancel) CancelGeneration();
    }

    internal void CancelGeneration()
    {
        VerifyPresentationAccess();
        if (generationCommitted && generationWork != null) return; // Only resource retirement remains after publication.
        DisposeGenerationWork(); GenerationStage = ""; generationInputs.Clear();
        activeGenerationRequest?.Complete(null); activeGenerationRequest = null;
        PublishBoundaryActions();
    }

    internal bool ContinueGeneration(int budget = 64)
        => WithSpecies(() => ContinueGenerationCore(budget));

    private bool ContinueGenerationCore(int budget)
    {
        EnsureAvailable(allowFaulted: true);
        if (budget <= 0) throw new ArgumentOutOfRangeException(nameof(budget));
        if (generationWork == null) return true;
        VerifyPresentationAccess();
        object liveSpecies = ForestSpeciesBook.CaptureContext();
        bool published = false;
        try
        {
            ForestSpeciesBook.RestoreContext(generationSpecies);
            LastForegroundWorkUnits = 0;
            while (LastForegroundWorkUnits < budget)
            {
                if (!SimulationWork.MoveNext(generationWork, budget - LastForegroundWorkUnits))
                {
                    DisposeGenerationWork();
                    GenerationStage = ""; published = true;
                    activeGenerationRequest?.Complete(generationCommitted ? map : null); activeGenerationRequest = null;
                    return true;
                }
                LastForegroundWorkUnits += Math.Max(1, generationWork.Current);
            }
            generationSpecies = ForestSpeciesBook.CaptureContext();
            return false;
        }
        catch (Exception error)
        {
            DisposeGenerationWork();
            generationFailure = error; GenerationError = error.Message; GenerationStage = ""; generationInputs.Clear();
            activeGenerationRequest?.Complete(null, error.Message); activeGenerationRequest = null;
            return true;
        }
        finally
        {
            if (!published && !generationCommitted) ForestSpeciesBook.RestoreContext(liveSpecies);
            if (generationWork == null) PublishBoundaryActions();
        }
    }

    private IEnumerable<int> GenerateWorldWork(TerrainSettings settings, SoilLandscapeDefinition soils, RuleProject project)
    {
        WorldSaveData snapshot = null;
        if (project?.World.InitialState != null)
        {
            GenerationStage = "Kiindulójelenet beolvasása";
            var reading = Task.Run(() => SimulationLoader.ReadInitialState(project.World));
            while (SimulationWork.TaskPending(reading)) yield return SimulationWork.Wait();
            snapshot = reading.GetAwaiter().GetResult();
            settings = snapshot.Terrain.ToSettings(); soils = snapshot.ReplaySoilModel;
        }
        double yearSeconds = snapshot?.ReplayForestYearSeconds ?? EcologyTime.DefaultGameSecondsPerYear;
        var climate = snapshot?.ReplayClimate ?? ClimateDefinition.Default;
        GenerationStage = "Domborzat és vízrajz";
        var terrainResult = new WorkResult<TerrainMap>();
        foreach (int unit in TerrainMap.CreateWork(settings, terrainResult)) yield return unit;
        var generated = terrainResult.Value;
        if (snapshot == null && project?.World.HeightPaint.Count > 0)
            foreach (int unit in generated.ApplyHeightTargetsWork(project.World.HeightPaint, new WorkResult<int[]>())) yield return unit;
        GenerationStage = "Talaj, erdő és környezet";
        var preparingResponses = Task.Run(() => ForesTycoon.Rules.EcologyResponseProgram.FromModel(project?.Behaviors ?? WorldBehaviorPolicy.DefaultDocument()));
        while (SimulationWork.TaskPending(preparingResponses)) yield return SimulationWork.Wait();
        var responses = preparingResponses.GetAwaiter().GetResult();
        ForestSpeciesBook.Apply(SpeciesEdits(project?.World));
        // The forest is grown with the ecosystem, before the candidate world exists: give it the scene's zones and biomes now.
        var scene = project?.World ?? BuiltinZones;
        generated.LandscapeClass = id => Landscape(scene, generated, id);
        var ecologyResult = new WorkResult<Ecosystem>();
        foreach (int unit in Ecosystem.CreateWork(terrainResult.Value, yearSeconds, soils, climate, ecologyResult, responses)) yield return unit;
        using var candidate = CreateCandidate(terrainResult.Value, yearSeconds, soils, climate, ecologyResult.Value, deferRules: true, scene: project?.World);
        GenerationStage = "Szabályok előkészítése";
        foreach (int unit in candidate.ApplyRuleProjectWork(DefaultRuleProject())) yield return unit;
        candidate.ApplyTuning(Tuning);
        if (project != null)
        {
            GenerationStage = "Jelenet szerkesztései";
            // A captured initial scene is restored before applying the editor's new paint.
            if (snapshot != null) foreach (int unit in candidate.RestoreCheckpointWork(snapshot.ReplayCheckpoint)) yield return unit;
            foreach (int unit in candidate.InitializeProjectSceneWork(project)) yield return unit;
        }
        GenerationStage = "Megjelenítés előkészítése";
        if (HasPresentation)
        {
            foreach (int unit in candidate.SceneResources.PrepareWork()) yield return unit;
        }
        foreach (var command in generationInputs) candidate.Enqueue(command);
        generationInputs.Clear();
        Adopt(candidate, preserveBoundaryActions: true); generationCommitted = true;
        GenerationStage = "Régi pálya felszabadítása";
        foreach (int unit in candidate.DisposeWork()) yield return unit;
        LastRuleSample = "Még nem történt közúti áthaladás.";
        LastLoadReplayedTicks = 0;
    }
}
