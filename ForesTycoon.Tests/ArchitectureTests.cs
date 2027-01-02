using System.Reflection;

namespace ForesTycoon.Tests;

// The layering is Engine / Rules <- Ecology <- TreeModels <- game (terrain, rendering, app). Lower layers know
// nothing about higher ones and none of the three libraries touches OpenGL, windowing or UI.
public class ArchitectureTests
{
    private static readonly Assembly Engine = typeof(FixedStepClock).Assembly;
    private static readonly Assembly Ecology = typeof(Ecosystem).Assembly;
    private static readonly Assembly TreeModels = typeof(TreeScale).Assembly;
    private static readonly Assembly Renderer = typeof(RenderDevice).Assembly;
    private static readonly Assembly Models = typeof(AnimatedGlbModel).Assembly;
    private static readonly Assembly Effects = typeof(WeatherVisualState).Assembly;
    private static readonly Assembly Desktop = typeof(GameWorld).Assembly;

    private static IEnumerable<string> References(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(a => a.Name!).Where(n => !n.StartsWith("System") && n != "netstandard" && n != "mscorlib").Distinct();

    [Fact]
    public void GameAndEditorAreIndependentDesktopHosts()
    {
        var game = typeof(ForesTycoon.Program).Assembly;
        var editor = typeof(ForesTycoon.Editor.Program).Assembly;
        Assert.Equal("ForesTycoon.Desktop", Desktop.GetName().Name);
        foreach (var host in new[] { game, editor })
            Assert.Contains("ForesTycoon.Desktop", References(host));
        Assert.DoesNotContain("ForesTycoon", References(editor));
        Assert.DoesNotContain("ForesTycoon.Editor", References(game));
        Assert.DoesNotContain(References(Desktop), name => name is "ForesTycoon" or "ForesTycoon.Editor");
    }


    [Fact]
    public void EngineKnowsOnlyMathAndTheBaseLibrary() =>
        Assert.Equal(new[] { "OpenTK.Mathematics" }, References(Engine).OrderBy(n => n));

    [Fact]
    public void RuleRuntimeIsIndependentAndTheGameNeverReferencesTheEditor()
    {
        Assert.Empty(References(typeof(ForesTycoon.Rules.WorldRule).Assembly));
        Assert.Contains("ForesTycoon.Rules", References(Desktop));
        Assert.DoesNotContain("ForesTycoon.Editor", References(Desktop));
        Assert.DoesNotContain(Desktop.GetTypes(), t => t.Name == "RuleEditorView");
    }

    [Fact]
    public void EcologyDependsOnlyOnTheEngineAndPureRuleRuntime() =>
        Assert.Equal(new[] { "ForesTycoon.Engine", "ForesTycoon.Rules", "OpenTK.Mathematics" }, References(Ecology).OrderBy(n => n));

    [Fact]
    public void TreeModelsContainTheGeneratorAndDependOnlyOnEcologyEngineAndRules() =>
        Assert.Equal(new[] { "ForesTycoon.Ecology", "ForesTycoon.Engine", "ForesTycoon.Rules", "OpenTK.Mathematics" },
            References(TreeModels).OrderBy(n => n));

    [Fact]
    public void TheGpuCoreDependsOnlyOnTheEngineAndOpenTk() =>
        Assert.Equal(new[] { "ForesTycoon.Engine", "OpenTK" }, References(Renderer).Where(n => !n.StartsWith("OpenTK.")).Append("OpenTK").Distinct().OrderBy(n => n).ToArray());

    [Fact]
    public void TheGpuCoreHoldsTheLightButNotTheCalendar()
    {
        var daylight = Renderer.GetType("ForesTycoon.Rendering.Daylight", true)!;
        Assert.DoesNotContain(daylight.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic), m => m.Name == "At");
        Assert.Null(daylight.GetField("DaysPerYear", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));
    }

    [Fact]
    public void ThePlatformLayerKnowsNothingOfTheGame() =>
        Assert.Equal(new[] { "ForesTycoon.Engine", "ForesTycoon.Rendering" },
            References(typeof(PlatformWindow).Assembly).Where(n => n.StartsWith("ForesTycoon")).Append("ForesTycoon.Engine").Distinct().OrderBy(n => n));

    private static readonly string[] GameWords = ["Forest", "Tree", "Bark", "Species", "Timber", "Truck", "Harvest"];

    [Fact]
    public void TheEngineModulesNameNothingOfTheForest()
    {
        foreach (var assembly in new[] { Engine, Renderer, typeof(PlatformWindow).Assembly, Models })
            Assert.DoesNotContain(assembly.GetTypes().Where(type => !type.Name.StartsWith('<')),
                // "Mill" only as a whole word, so Milliseconds stays free for the engine.
                type => GameWords.Any(type.Name.Contains) || System.Text.RegularExpressions.Regex.IsMatch(type.Name, "Mill(?![a-z])"));
    }

    [Fact]
    public void ContentPathsAndLeafPatternsBelongToTheGame()
    {
        Assert.DoesNotContain(Engine.GetTypes(), type => type.Name == "ContentFiles");
        Assert.DoesNotContain(Renderer.GetTypes(), type => type.Name == "ProceduralSurfaceTextures");
        Assert.Contains(Desktop.GetTypes(), type => type.Name is "ContentFiles");
        Assert.Contains(Desktop.GetTypes(), type => type.Name is "ProceduralSurfaceTextures");
    }

    // The sample is the outsider: it gets the engine's public surface and nothing else.
    [Theory]
    [InlineData("ForesTycoon.Engine")]
    [InlineData("ForesTycoon.Rendering")]
    [InlineData("ForesTycoon.Platform")]
    [InlineData("ForesTycoon.Models")]
    public void TheSampleUsesTheEngineLikeAnOutsider(string project) =>
        Assert.DoesNotContain("ForesTycoon.EngineSample", File.ReadAllText(Path.Combine(RepositoryRoot(), project, project + ".csproj")));

    [Fact]
    public void TheMapIsGameCodeOverEngineEcologyAndRules() =>
        Assert.Empty(References(typeof(TerrainMap).Assembly).Where(name => name.StartsWith("ForesTycoon.", StringComparison.Ordinal))
            .Except(["ForesTycoon.Engine", "ForesTycoon.Ecology", "ForesTycoon.Rules"]));

    [Fact]
    public void ModelLoadingBuildsOnTheGpuCoreAloneAndEffectsAddOnlyTheEcosystemWeather()
    {
        static void OnlyDependsOn(Assembly assembly, params string[] allowed) =>
            Assert.All(References(assembly).Where(n => n.StartsWith("ForesTycoon")), n => Assert.Contains(n, allowed));
        OnlyDependsOn(Models, "ForesTycoon.Engine", "ForesTycoon.Rendering");
        OnlyDependsOn(Effects, "ForesTycoon.Engine", "ForesTycoon.Rendering", "ForesTycoon.Ecology");
        Assert.Contains("ForesTycoon.Rendering", References(Models));
        Assert.Contains("ForesTycoon.Ecology", References(Effects));
        foreach (var assembly in new[] { Renderer, Models, Effects })
            Assert.DoesNotContain(References(assembly), n => n is "ForesTycoon" or "ForesTycoon.TreeModels" or "ImGui.NET");
    }

    [Fact]
    public void DesktopRuntimeComposesTheSceneModules()
    {
        var names = References(Desktop).ToHashSet();
        Assert.Contains("ForesTycoon.Engine", names);
        Assert.Contains("ForesTycoon.Ecology", names);
        Assert.Contains("ForesTycoon.TreeModels", names);
        Assert.Contains("ForesTycoon.Rendering", names);
        Assert.Contains("ForesTycoon.Models", names);
        Assert.Contains("ForesTycoon.Effects", names);
    }

    private static IEnumerable<string> EditorSources() => Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "ForesTycoon.Editor"), "*.cs", SearchOption.AllDirectories)
        .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    [Fact]
    public void RuleNameScopeAndScheduleAreEditedInOnePlace()
    {
        foreach (string file in EditorSources()) {
            string text = File.ReadAllText(file), name = Path.GetFileName(file);
            foreach (string field in new[] { "\"Szabály neve\"", "\"Mely objektumokon fusson?\"" })
                Assert.False(text.Contains(field) && name != "RuleSettingsForm.cs", $"{name} edits {field} outside the settings form");
            Assert.False(text.Contains("DrawSchedule(rule") && name is not ("RuleSettingsForm.cs" or "RuleBookView.Traffic.cs"), $"{name} edits the schedule outside the settings form");
        }
    }

    [Fact]
    public void TheOldRulePagesLeftNoTrace()
    {
        string[] banned = { "EditorPage.Responses", "EditorPage.Processes", "EditorPage.Controllers", "EditorPage.Stocks", "EditorPage.Library",
            "LastCommon", "CommonListPage", "GroupedRuleList", "\"Összefüggések\"", "\"Folyamatkapcsolatok\"", "\"Munkaciklusok\"", "\"Készletek és áramlások\"" };
        foreach (string file in EditorSources()) {
            string text = File.ReadAllText(file);
            foreach (string word in banned) Assert.False(text.Contains(word), $"{Path.GetFileName(file)} still has {word}");
        }
    }

    [Fact]
    public void TheRelationPagesAreOne()
    {
        string[] banned = { "EditorPage.SystemMap", "EditorPage.Objects", "EditorPage.Overview", "\"Rendszertérkép\", GameIcon", "\"Mezőhasználat\", GameIcon", "\"Objektumok\", GameIcon" };
        foreach (string file in EditorSources()) {
            string text = File.ReadAllText(file);
            foreach (string word in banned) Assert.False(text.Contains(word), $"{Path.GetFileName(file)} still has {word}");
        }
    }

    /// <summary>Who writes or reads a field comes from RuleUsage; only the rule book's own run order still reads its field analysis.</summary>
    [Fact]
    public void WhoWritesAFieldIsAskedInOnePlace()
    {
        var core = Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "ForesTycoon.Editor.Core"), "*.cs")
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));
        var callers = EditorSources().Concat(core).Where(f => !f.EndsWith("RuleUsage.cs"))
            .Where(f => System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(f), @"index\.(Writers|Readers)\(|\bRuleFieldAnalysis\.Build\(|\.FieldUses\(\)"))
            .Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "RuleBookEditor.cs", "RuleBookView.cs", "RuleOverviewView.cs", "RuleWorkspaceView.Fields.cs" }, callers);
    }

    [Fact]
    public void TheEditorWindowCarriesNoDiagnostics()
    {
        Assert.DoesNotContain(typeof(ForesTycoon.Editor.RuleEditorView).Assembly.GetTypes().Select(type => type.Name),
            name => name != "IEditorProbe" && (name.EndsWith("SmokeTest") || name.EndsWith("Benchmark") || name.EndsWith("Probe")));
        foreach (string probe in new[] { "--smoke-test", "--verify-oak-cycle", "--window-lifecycle-smoke-test" })
            Assert.StartsWith("Ismeretlen kapcsoló: " + probe, Assert.Throws<ArgumentException>(() => ForesTycoon.Editor.Program.Options(new[] { probe })).Message);
        Assert.Equal(("a.json", "b.json", true), ForesTycoon.Editor.Program.Options(new[] { "--project", "a.json", "--world", "b.json" }));
    }

    [Fact]
    public void ObjectVariantsAreMadeInOnePlace() =>
        Assert.EndsWith("RuleWorkspaceView.CommonRules.cs", Assert.Single(EditorSources(), f => File.ReadAllText(f).Contains("\"Saját változat egy objektumhoz…\"")));

    [Fact]
    public void TheEffectModeHasOneEditor() =>
        Assert.Single(EditorSources(), f => File.ReadAllText(f).Contains("SetMode("));

    [Fact]
    public void NoEditorPageHasItsOwnTestWorldApplyButton()
    {
        string dir = Path.Combine(RepositoryRoot(), "ForesTycoon.Editor");
        string[] banned = { "még nincs alkalmazva", "Paraméterek alkalmazása", "Kötések alkalmazása a tesztvilágban",
            "\"Alkalmazás a tesztvilágban\"", "alkalmazni külön kell", "UnappliedTuning" };
        foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
        {
            string text = File.ReadAllText(file);
            foreach (string word in banned) Assert.False(text.Contains(word), $"{Path.GetFileName(file)} still has \"{word}\"");
        }
    }

    [Theory]
    [InlineData("ForesTycoon.Rendering")]
    [InlineData("ForesTycoon.Models")]
    [InlineData("ForesTycoon.Effects")]
    public void RendererModulesNeverUseWindowingOrUi(string project)
    {
        string dir = Path.Combine(RepositoryRoot(), project);
        foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
        {
            string text = File.ReadAllText(file);
            foreach (string word in new[] { "OpenTK.Windowing", "ImGuiNET", "System.Windows" })
                Assert.False(text.Contains(word), $"{file} uses {word}");
        }
    }

    [Theory]
    [InlineData("ForesTycoon.Engine")]
    [InlineData("ForesTycoon.Ecology")]
    [InlineData("ForesTycoon.TreeModels")]
    [InlineData("ForesTycoon.Map")]
    [InlineData("ForesTycoon.Simulation")]
    public void LibrarySourcesNeverUseGraphicsWindowingOrUi(string project)
    {
        string dir = Path.Combine(RepositoryRoot(), project);
        var forbidden = new[] { "OpenTK.Graphics", "OpenTK.Windowing", "OpenTK.Input", "OpenTK.Audio.OpenAL", "ImGuiNET", "System.Windows" };
        foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
        {
            string text = File.ReadAllText(file);
            foreach (string word in forbidden) Assert.False(text.Contains(word), $"{file} uses {word}");
        }
    }

    [Fact]
    public void EachLibraryKeepsItsOwnNamespace()
    {
        static IEnumerable<Type> Own(Assembly assembly) => assembly.GetTypes()
            .Where(t => !t.FullName!.Contains('<') && t.Namespace is not ("System.Runtime.CompilerServices" or "Microsoft.CodeAnalysis"));
        Assert.All(Own(Engine), t => Assert.StartsWith("ForesTycoon.Engine", t.Namespace));
        Assert.All(Own(Ecology), t => Assert.StartsWith("ForesTycoon.Ecology", t.Namespace));
        Assert.All(Own(TreeModels), t => Assert.StartsWith("ForesTycoon.TreeModels", t.Namespace));
    }

    [Fact]
    public void ModelCpuContractsDoNotDependOnNativeGraphics()
    {
        string directory = Path.Combine(RepositoryRoot(), "ForesTycoon.Models");
        foreach (string file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.TopDirectoryOnly))
        {
            string source = File.ReadAllText(file);
            foreach (string forbidden in new[] { "OpenTK.Graphics", "GL.", "RenderStateScope", "#version" })
                Assert.False(source.Contains(forbidden), $"{file} leaks backend detail: {forbidden}");
        }
    }

    [Theory]
    [InlineData("ForesTycoon.Rendering")]
    [InlineData("ForesTycoon.Models")]
    [InlineData("ForesTycoon.Effects")]
    [InlineData("ForesTycoon/App")]
    [InlineData("ForesTycoon/Terrain")]
    [InlineData("ForesTycoon/Rendering")]
    [InlineData("ForesTycoon.Editor")]
    public void NativeGraphicsStayInsideBackendImplementations(string sourceDirectory)
    {
        string directory = Path.Combine(RepositoryRoot(), sourceDirectory);
        foreach (string file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
        {
            string[] segments = Path.GetRelativePath(directory, file).Split(Path.DirectorySeparatorChar);
            if (segments.Any(segment => segment is "OpenGl" or "obj" or "bin")) continue;
            string source = File.ReadAllText(file);
            foreach (string forbidden in new[] { "OpenTK.Graphics", "GL.", "#version", "PrimitiveType.",
                         "BufferUsageHint.", "ContextAPI.OpenGL", "ContextProfile.Core" })
                Assert.False(source.Contains(forbidden), $"{file} leaks backend detail: {forbidden}");
        }
    }

    [Fact]
    public void EcosystemRunsHeadlessWithoutTerrainOrRendering()
    {
        var habitat = new ForestSystemTests.TestHabitat(64, seed: 5);
        var ecosystem = new Ecosystem(habitat);
        for (int i = 0; i < 200; i++) ecosystem.Update(1.0 / 30);
        Assert.True(ecosystem.Environment.Time > 0);
        Assert.True(ecosystem.Forest.Count > 0);
        Assert.Equal(EcologyTime.DefaultGameSecondsPerYear, ecosystem.ForestYearSeconds);
        Assert.Throws<ArgumentOutOfRangeException>(() => new Ecosystem(habitat, 5));
        ecosystem.Reset(habitat, EcologyTime.SecondsPerForestYear);
        Assert.Equal(EcologyTime.SecondsPerForestYear, ecosystem.ForestYearSeconds);
    }

    private sealed class Settings : IWeatherSettings
    {
        public bool Weather => true;
        public bool Lightning => false;
        public int LightningRequest => 0;
        public bool AutomaticWeather => false;
        public WeatherPreset Preset { get; init; }
        public bool ExperimentalSnow => false;
        public int RainBudget => 1000;
        public int CloudSteps => 8;
    }

    [Fact]
    public void WeatherEffectsRunWithoutAGraphicsContext()
    {
        var state = new WeatherVisualState();
        var rain = new Settings { Preset = WeatherPreset.Rain };
        for (double t = 0; t < 10; t += 0.1) state.Update(t, rain);
        Assert.True(state.Rain > 0.9f && state.Cloud > 0.9f);
        var clear = new Settings { Preset = WeatherPreset.Sunny };
        for (double t = 10; t < 40; t += 0.1) state.Update(t, clear);
        Assert.True(state.Rain < 0.1f);
    }

    [Fact]
    public void WorldEffectsExpireOnTheEngineClock()
    {
        var effects = new WorldEffectSystem();
        effects.Spawn(WorldEffectKind.TreePlanted, new OpenTK.Mathematics.Vector3(1, 2, 3));
        Assert.Equal(1, effects.Count);
        for (int i = 0; i < 400; i++) effects.Update(1.0 / 30);
        Assert.Equal(0, effects.Count);
    }

    /// <summary>The gates let through what they do not name, so a new order has to be named in one of them or here, with its reason.</summary>
    [Fact]
    public void EveryOrderIsWeighedAgainstForeignProperty()
    {
        WorldCommandKind[] free = [
            // Cut to the own land where the work is carried out.
            WorldCommandKind.PlantForest, WorldCommandKind.HarvestForest, WorldCommandKind.PlantForestArea, WorldCommandKind.HarvestForestArea, WorldCommandKind.ThinForestArea, WorldCommandKind.TendPlantation,
            // Roads are everybody's to repair; who keeps a tile up is written down with it.
            WorldCommandKind.RoadRepair, WorldCommandKind.RoadMaintenance,
            // The gate knows it by its command type.
            WorldCommandKind.TimberHaul,
            // The estate's own books.
            WorldCommandKind.OpenDevelopment, WorldCommandKind.DissolveEstate,
            // The world itself and its tools.
            WorldCommandKind.SpawnVehicle, WorldCommandKind.SetWeather, WorldCommandKind.SetTuning, WorldCommandKind.SetBehaviors, WorldCommandKind.SetRuleProject,
            WorldCommandKind.TrafficPassage, WorldCommandKind.ForestCalendar, WorldCommandKind.TriggerDisturbance];
        string world = Path.Combine(RepositoryRoot(), "ForesTycoon.Simulation", "World");
        string gates = File.ReadAllText(Path.Combine(world, "Commands", "EstateOrder.cs")) + File.ReadAllText(Path.Combine(world, "LandRegister.cs"));
        Assert.All(Enum.GetValues<WorldCommandKind>(), kind =>
            Assert.True(free.Contains(kind) != System.Text.RegularExpressions.Regex.IsMatch(gates, $@"WorldCommandKind\.{kind}\b"), $"{kind}: name it in a gate or in the list above, not in both."));
    }

    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "ForesTycoon.sln"))) return dir.FullName;
        throw new DirectoryNotFoundException("ForesTycoon.sln");
    }
}
