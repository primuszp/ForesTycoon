using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace ForesTycoon;

/// <summary>Builds initial world state for the game and editor; presentation is attached last.</summary>
internal static partial class WorldLoader
{
    // Keep the established generator and its exact built-in soil values for the opening scene.
    internal static GameWorld CreateOpening(bool enableRendering = true)
    {
        return new(TerrainSettings.Default, enableRendering: enableRendering);
    }

    internal const string ForestYearFile = "erdoev.project.json";
    internal static string ForestYearPath() => System.IO.Path.Combine(
        System.IO.Path.GetDirectoryName(OpeningScenePath()) ?? "Content/Scenes", ForestYearFile);

    internal const string OpeningSceneFile = "Content/Scenes/opening.project.json";

    internal static string ResolveSceneProjectPath(string path)
    {
        if (path == null || System.IO.Path.IsPathRooted(path)) return path;
        if (System.IO.File.Exists(path)) return System.IO.Path.GetFullPath(path);
        string shipped = System.IO.Path.GetFullPath(path, AppContext.BaseDirectory);
        return System.IO.File.Exists(shipped) ? shipped : System.IO.Path.GetFullPath(path);
    }

    /// <summary>
    /// The opening scene document the game starts from: the project's source copy when running from a checkout (so editor
    /// saves are played without a rebuild), otherwise the copy shipped next to the executable; null if neither exists.
    /// </summary>
    internal static string OpeningScenePath()
    {
        // Only a build output (…/bin/…) plays the checkout's source copy; a packaged game stands alone wherever it is unpacked.
        bool build = Array.IndexOf(AppContext.BaseDirectory.Split('\\', '/'), "bin") >= 0;
        for (var dir = build ? new System.IO.DirectoryInfo(AppContext.BaseDirectory) : null; dir != null; dir = dir.Parent) {
            string source = System.IO.Path.Combine(dir.FullName, "ForesTycoon", OpeningSceneFile);
            if (System.IO.File.Exists(source)) return source;
        }
        string shipped = System.IO.Path.Combine(AppContext.BaseDirectory, OpeningSceneFile);
        return System.IO.File.Exists(shipped) ? shipped : null;
    }

    /// <summary>The game's start: the authored opening scene, or the generated opening when no scene document exists.</summary>
    internal static GameWorld CreateStart(string sceneProject = null, bool enableRendering = true)
    {
        sceneProject ??= OpeningScenePath();
        return sceneProject == null ? CreateOpening(enableRendering)
            : CreateProject(RuleProject.FromJson(System.IO.File.ReadAllText(sceneProject)), enableRendering);
    }

    internal static IEnumerable<int> CreateStartWork(WorkResult<GameWorld> result, string sceneProject = null, bool enableRendering = true, Action<string> reportStage = null)
    {
        sceneProject ??= OpeningScenePath();
        reportStage?.Invoke("Jelenet beolvasása");
        RuleProject project = null;
        if (sceneProject != null) {
            string path = sceneProject;
            var reading = Task.Run(() => RuleProject.FromJson(System.IO.File.ReadAllText(path)));
            while (SimulationWork.TaskPending(reading)) yield return SimulationWork.Wait();
            project = reading.GetAwaiter().GetResult();
        }
        // Fixed 16x16 bootstrap only. Every operation that scales with the requested map uses the work pipeline.
        var world = new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false);
        bool transferred = false;
        try {
            if (enableRendering) world.AttachRendering();
            if (project?.World != null) world.RequestScenario(project.World, project);
            else world.RequestRegenerate(TerrainSettings.Default);
            while (world.GenerationPending) { world.ContinueGeneration(16); reportStage?.Invoke(world.GenerationStage); yield return 16; }
            if (world.GenerationError != null) throw new System.IO.InvalidDataException(world.GenerationError);
            if (project != null && project.World == null) {
                world.QueueRuleProject(project);
                do { world.ContinueCommands(16); yield return 16; } while (world.CommandPending);
            }
            result.Value = world; transferred = true;
        } finally { if (!transferred) world.Dispose(); }
    }

    internal static IEnumerable<int> CreateSavedWork(WorkResult<GameWorld> result, string path,
        bool enableRendering, Action<string> reportStage = null)
    {
        var world = new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false);
        bool transferred = false;
        try {
            var loaded = world.RequestLoad(path);
            while (world.GenerationPending) {
                world.ContinueGeneration(16);
                reportStage?.Invoke(world.GenerationStage);
                yield return 16;
            }
            if (loaded.GetAwaiter().GetResult() != world.Map)
                throw new System.IO.InvalidDataException(world.GenerationError ?? "A betöltés megszakadt.");
            if (enableRendering)
                foreach (int unit in world.PrepareScenePresentation()) yield return unit;
            result.Value = world;
            transferred = true;
        } finally { if (!transferred) world.Dispose(); }
    }

    internal static GameWorld CreateProject(RuleProject project, bool enableRendering = false)
    {
        var world = SimulationLoader.CreateProject(project, settings => new GameWorld(settings, enableRendering: false));
        try
        {
            if (enableRendering) world.AttachRendering();
            return world;
        }
        catch { world.Dispose(); throw; }
    }
    internal static WorldScenario CaptureScenario(SimulationWorld world) => SimulationLoader.CaptureScenario(world);
    internal static RuleProject OpeningProject() => SimulationLoader.OpeningProject();
    internal static WorldSaveData ReadInitialState(WorldScenario scene) => SimulationLoader.ReadInitialState(scene);
}
