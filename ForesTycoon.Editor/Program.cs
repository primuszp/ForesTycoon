using System;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;
using OpenTK.Graphics.OpenGL;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;
using Vec2 = System.Numerics.Vector2;

namespace ForesTycoon.Editor
{
    internal static class Program
    {
        private static void Main(string[] args)
        {
            try { Run(args); }
            catch (DisplayUnavailableException error) { Console.Error.WriteLine(error.Message); Environment.ExitCode = 1; }
        }

        private static void Run(string[] args)
        {
            try {
                if (GraphRuntimeHost.RunHeadless(args) || RuleProjectCli.Run(args)) return;
            }
            catch (System.IO.IOException error) {
                Console.Error.WriteLine(error.Message);
                Environment.ExitCode = 1;
                return;
            }
            if (args.Length == 1 && args[0] == "--presentation-bindings-smoke-test") { PresentationBindingsSmokeTest.Run(); return; }
            if (args.Length is 1 or 2 && args[0] == "--editor-maintenance-benchmark")
            {
                EditorMaintenanceBenchmark.Run(args.Length == 2 ? args[1] : "artifacts/editor-next/maintenance-benchmark.json"); return;
            }
            if (args.Length == 1 && args[0] == "--rules-benchmark") { RuleOptimizationBenchmark.Run(); return; }
            if (args.Length == 1 && args[0] == "--check-editor-coverage")
            {
                using var world = WorldLoader.CreateProject(GameWorld.DefaultRuleProject());
                var report = EditorCoverage.Check(world, world.BehaviorDocument);
                Console.WriteLine(EditorCoverage.Format(report));
                Environment.ExitCode = report.Gaps.Count == 0 ? 0 : 1; return;
            }
            if (args.Length == 2 && args[0] == "--export-forest-year") { ForestYearScenario.Export(args[1]); return; }
            if (args.Length == 2 && args[0] == "--export-current-rules")
            {
                string destination = System.IO.Path.GetFullPath(args[1]);
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(destination));
                var rules = CurrentGameRules.Build(); System.IO.File.WriteAllText(destination, rules.ToJson());
                Console.WriteLine($"Exported {rules.Rules.Count} current rules and {rules.Connections().Length} dependencies: {destination}"); return;
            }
            RenderBackendSelection.UseOpenGl();
            if (args.Length == 4 && args[0] == "--observe-fence-exit" && args[2] is "prepare" or "open" or "repair") {
                using var observation = new EditorWindow(null, worldFile: args[1]) {
                    WildlifeProbe = args[2] == "prepare" ? new FreeWildlifeProbe(args[3], true) : new FenceExitProbe(args[3], args[2] == "repair")
                };
                observation.Run();
                return;
            }
            if (args.Length == 3 && args[0] == "--observe-free-wildlife") {
                using var observation = new EditorWindow(null, worldFile: args[1]) { WildlifeProbe = new FreeWildlifeProbe(args[2]) };
                observation.Run();
                return;
            }
            if (args.Length == 4 && args[0] == "--verify-fence-passage" && args[2] is "open" or "closed") {
                using var inspection = new EditorWindow(null, worldFile: args[1]) { FenceProbe = new(args[3], args[2] == "open") };
                inspection.Run();
                return;
            }
            if (Array.Exists(args, a => a == "--window-lifecycle-smoke-test")) { WindowLifecycleSmokeTest.Run(); return; }
            if (args.Length == 2 && args[0] == "--verify-stem-pickup") {
                using var pickupWindow = new EditorWindow(ProcessorPickupProbe.CreateScene(args[1]), smoke: true, explicitProject: true) {
                    PickupProbe = new(args[1])
                };
                pickupWindow.Run(); return;
            }
            if (args.Length == 2 && args[0] == "--verify-paper-freight") {
                using var freightWindow = new EditorWindow(PaperFreightProbe.CreateScene(args[1]), smoke: true, explicitProject: true) { PaperProbe = new(args[1]) };
                freightWindow.Run(); return;
            }
            if (args.Length == 2 && args[0] is ("--verify-oak-cycle" or "--inspect-oak-stand")) {
                using var cycle = new EditorWindow(WorldLoader.ResolveSceneProjectPath(OakHaulScenario.ScenePath),
                    smoke: true, explicitProject: true) { HaulCycle = new(args[1], args[0] == "--inspect-oak-stand") };
                cycle.Run(); return;
            }
            if (args.Length == 2 && args[0] == "--world-smoke-test") {
                using var saved = new EditorWindow(null, smoke: true, worldFile: args[1], previewSmoke: true);
                saved.Run();
                return;
            }
            if (args.Length >= 2 && args[0] == "--project-smoke-test") {
                bool accelerate = args.Length == 3 && args[2] == "--fast-forward";
                bool preview = args.Length == 3 && args[2] is "--live-preview" or "--forest-year";
                if (args.Length != 2 && !accelerate && !preview) throw new ArgumentException("--project-smoke-test project.json [--fast-forward|--live-preview|--forest-year]");
                using var projectWindow = new EditorWindow(args[1], smoke: true, explicitProject: true, accelerateSmoke: accelerate, previewSmoke: preview) { VerifyForestYear = preview && args[2] == "--forest-year" };
                projectWindow.Run(); return;
            }
            if (Array.Exists(args, a => a == "--smoke-test"))
            {
                RuleEditorSmokeTest.Run();
                using var smokeWindow = new EditorWindow(null, true); smokeWindow.Run(); return;
            }
            string file = null, worldFile = null;
            bool explicitProject = false;
            for (int i = 0; i < args.Length; i += 2)
            {
                if (i + 1 >= args.Length) throw new ArgumentException("Használat: ForesTycoon.Editor [--model projekt.json] [--world játékmentés.json]");
                if (args[i] is "--model" or "--project") { file = args[i + 1]; explicitProject = args[i] == "--project"; }
                else if (args[i] == "--world") worldFile = args[i + 1];
                else throw new ArgumentException("Ismeretlen kapcsoló: " + args[i]);
            }
            if (file == null && worldFile == null && System.IO.File.Exists(RuleProject.DefaultPath)) file = RuleProject.DefaultPath;
            using var window = new EditorWindow(file, worldFile: worldFile, explicitProject: explicitProject); window.Run();
        }
    }

    /// <summary>Standalone authoring host. Its sandbox runs the same GameWorld adapter as the game.</summary>
    internal sealed class EditorWindow : RenderGameWindow
    {
        private ImGuiController ui;
        protected override ImGuiController UiController => ui;
        private GameWorld sandbox;
        private EditorWorldPreview preview;
        private StartupWorldLoad startup;
        private readonly RuleEditorView editor;
        private bool open = true;
        private readonly bool smoke;
        private readonly bool accelerateSmoke;
        internal bool VerifyForestYear { get; init; }
        private readonly EditorWorldPreviewProbe previewProbe;
        internal IWildlifeObservation WildlifeProbe { get; init; }
        internal FencePassageProbe FenceProbe { get; init; }
        internal ProcessorPickupProbe PickupProbe { get; init; }
        internal PaperFreightProbe PaperProbe { get; init; }
        internal OakHaulCycleProbe HaulCycle { get; init; }
        private double? smokeTargetYear;
        private readonly System.Diagnostics.Stopwatch smokeTimer = new();
        private int frames;
        private readonly string worldFile;
        private TerrainMap savedSmokeMap;
        private readonly string initialScenePath;
        private System.Collections.Generic.SortedDictionary<string, string> openingReference;
        internal EditorWindow(string file, bool smoke = false, bool visible = true, string worldFile = null, bool explicitProject = false, bool accelerateSmoke = false, bool previewSmoke = false) : base(GameWindowSettings.Default, new NativeWindowSettings
        {
            Title = "ForesTycoon – Világszerkesztő",
            ClientSize = new(1600, 960),
            API = ContextAPI.OpenGL,
            APIVersion = new(3, 3),
            Profile = ContextProfile.Core,
            StartVisible = !smoke && visible
        })
        { editor = new RuleEditorView(file, explicitProject); initialScenePath = editor.InitialScenePath; this.smoke = smoke; this.accelerateSmoke = accelerateSmoke; previewProbe = previewSmoke ? new() : null; this.worldFile = worldFile; if (!smoke) FitToScreen(); }

        // A laptop screen (e.g. a 1512×982 pt MacBook) cannot hold the 1600×960 window: open inside the work area, and
        // shrink text and spacing a little so the panels and previews keep their room.
        private float uiScale = 1;
        private void FitToScreen()
        {
            if (!WindowDisplay.TryGetWorkArea(out int x, out int y, out int width, out int height)) return;
            if (width <= 40 || height <= 110) return;
            uiScale = Math.Clamp(Math.Min(width / 1800f, height / 1100f), .78f, 1);
            // Placed inside the work area below the menu bar, leaving the title bar and the Dock clear.
            ClientSize = new(Math.Min(1600, width - 40), Math.Min(960, height - 110));
            ClientLocation = new(x + (width - ClientSize.X) / 2, y + 32);
        }

        protected override void LoadScene()
        {
            VSync = VSyncMode.On;
            // The editor opens the scene the game starts from, missions and rules included.
            startup = new(initialScenePath, worldFile, SaveRuntimePolicy.MigrateForeign, rendering: false);
            float pixelsPerPoint = (float)FramebufferSize.X / Math.Max(1, ClientSize.X);
            ui = new ImGuiController(ImGuiController.Authoring.Scaled(uiScale), rasterScale: MathF.Round(pixelsPerPoint));
            EditorStyle.Apply(); if (uiScale < 1) ImGui.GetStyle().ScaleAllSizes(uiScale);
        }
        protected override void RenderScene(FrameEventArgs args)
        {
            if (sandbox == null)
            {
                if (startup.TryTake(out sandbox)) {
                    if (worldFile != null) editor.UseWorldFile(sandbox, worldFile);
                    if (VerifyForestYear) editor.ShowWorld(WorldTab.Map, MapLayer.Tracks);
                    if (FenceProbe != null || WildlifeProbe != null) { editor.ShowWorldPreview = true; editor.Simulation.Clock.IsPaused = true; }
                    if (smoke) openingReference = OpeningSceneReference.Fingerprints(sandbox);
                }
                else
                {
                    ui.Update(ClientSize.X, ClientSize.Y, FramebufferSize.X, FramebufferSize.Y, Vec2.One, (float)Math.Max(.001, args.Time));
                    ImGui.Begin("Pálya előkészítése"); ImGui.TextUnformatted("A tesztvilág szakaszosan épül fel…"); ImGui.End();
                    GL.Clear(ClearBufferMask.ColorBufferBit); ui.Render(); return;
                }
            }
            sandbox.WithSpecies(() => { editor.AdvanceSandbox(sandbox, args.Time); return 0; });
            Vec2 scale = new((float)FramebufferSize.X / Math.Max(1, ClientSize.X), (float)FramebufferSize.Y / Math.Max(1, ClientSize.Y));
            ui.Update(ClientSize.X, ClientSize.Y, FramebufferSize.X, FramebufferSize.Y, scale, (float)Math.Max(0.001, args.Time));
            if (editor.ShowWorldPreview) {
                preview ??= new EditorWorldPreview();
                bool ready = sandbox.WithSpecies(() => preview.Draw(sandbox, editor.Simulation.Clock, FramebufferSize, scale.X, args.Time, IsFocused || previewProbe != null));
                if (ready && previewProbe?.Check(preview, sandbox, editor.Simulation, FramebufferSize, VerifyForestYear) == true) Close();
                if (ready && WildlifeProbe?.Check(sandbox, editor.Simulation.Clock, FramebufferSize.X, FramebufferSize.Y,
                    p => preview.FocusOnPickup(p, 60)) == true) Close();
                if (ready && FenceProbe != null && FenceProbe.Check(sandbox, FramebufferSize.X, FramebufferSize.Y,
                    p => preview.FocusOnPickup(p, FencePassageProbe.PixelsPerWorldUnit))) Close();
                if (ready && PickupProbe != null) {
                    if (PickupProbe.Check(sandbox, preview.Frame, FramebufferSize.X, FramebufferSize.Y, editor.Simulation.Clock, p => preview.FocusOnPickup(p, 75 * scale.X))) Close();
                }
                if (ready && PaperProbe?.Check(sandbox, preview.Frame, FramebufferSize.X, FramebufferSize.Y, editor.Simulation.Clock) == true) Close();
                if (ready && HaulCycle != null) {
                    if (HaulCycle.Check(sandbox, preview.Frame, FramebufferSize.X, FramebufferSize.Y, editor.Simulation.Clock,
                        p => preview.FocusOnPickup(p, OakHaulCycleProbe.InspectionScale))) Close();
                }
                if (!ready) ClearEditorFrame();
                editor.DrawPreviewControls(sandbox, preview, ready);
            } else {
                preview?.Dispose(); preview = null;
                ImGui.SetNextWindowPos(Vec2.Zero);
                ImGui.SetNextWindowSize(new Vec2(ClientSize.X, ClientSize.Y));
                sandbox.WithSpecies(() => { editor.Draw(sandbox, ref open, true); return 0; });
                ClearEditorFrame();
            }
            ui.Render();
            if (smoke && !sandbox.BoundaryPending && ++frames == 3)
            {
                var actual = OpeningSceneReference.Fingerprints(sandbox);
                foreach (string field in new[] { "Terrain", "Ecology", "Graphics" })
                    if (openingReference[field] != actual[field]) throw new InvalidOperationException("Editor changed opening scene: " + field);
                if (worldFile == null && sandbox.RuleProjectDocument.World?.InitialState == null)
                    throw new InvalidOperationException("Editor did not retain the opening scene snapshot.");
                if (initialScenePath != null) {
                    var authored = RuleProject.FromJson(System.IO.File.ReadAllText(initialScenePath));
                    if (authored.World.Name != sandbox.RuleProjectDocument.World.Name
                        || authored.World.InitialState != sandbox.RuleProjectDocument.World.InitialState)
                        throw new InvalidOperationException("Editor sandbox differs from the requested scene.");
                    Console.WriteLine($"Editor sandbox opened {authored.World.Name}.");
                }
                GL.Finish();
                if (GL.GetError() != OpenTK.Graphics.OpenGL.ErrorCode.NoError) throw new InvalidOperationException("Standalone editor OpenGL error.");
                string capture = System.IO.Path.GetFullPath("artifacts/rule-editor/standalone.png");
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(capture));
                FramebufferCapture.SavePng(capture, FramebufferSize.X, FramebufferSize.Y);
                Console.WriteLine("Standalone editor window smoke passed: " + capture);
                if (accelerateSmoke) {
                    smokeTargetYear = sandbox.Forest.ForestYear + 2;
                    smokeTimer.Start();
                    editor.RunSandboxAt(256);
                } else if (worldFile != null) {
                    savedSmokeMap = sandbox.Map;
                    editor.OpenSavedPreview(sandbox, worldFile);
                } else if (VerifyForestYear && sandbox.Missions.Any(m => EstateGoals.IsEstate(m.Metric))) {
                    editor.ShowMissions(sandbox.Missions.ToList().FindIndex(m => EstateGoals.IsEstate(m.Metric)));
                } else if (previewProbe != null || HaulCycle != null || PaperProbe != null || PickupProbe != null) editor.ShowWorldPreview = true;
                else Close();
            }
            if (VerifyForestYear && frames == 7 && !editor.ShowWorldPreview) {
                GL.Finish();
                if (GL.GetError() != OpenTK.Graphics.OpenGL.ErrorCode.NoError) throw new InvalidOperationException("Estate goals OpenGL error.");
                string path = System.IO.Path.GetFullPath("artifacts/rule-editor/estate-goals.png");
                FramebufferCapture.SavePng(path, FramebufferSize.X, FramebufferSize.Y);
                Console.WriteLine("Annual estate goals: " + path);
                editor.ShowWorldPreview = true;
            }
            if (savedSmokeMap != null && !sandbox.GenerationPending) {
                if (savedSmokeMap == sandbox.Map || sandbox.GenerationError != null)
                    throw new InvalidOperationException(sandbox.GenerationError ?? "A szerkesztő nem váltott a mentett világra.");
                var restored = OpeningSceneReference.Fingerprints(sandbox);
                foreach (var field in openingReference)
                    if (field.Value != restored[field.Key]) throw new InvalidOperationException("A mentés újranyitásakor eltért: " + field.Key);
                savedSmokeMap = null;
                editor.ShowWorldPreview = true;
                Console.WriteLine($"Saved estate reopened in the editor at tick {sandbox.SimulationTick}.");
            }
            if (smokeTargetYear is double target) {
                if (smokeTimer.Elapsed.TotalMinutes > 4) throw new InvalidOperationException("Editor fast-forward timed out.");
                if (sandbox.Forest.ForestYear >= target) {
                    Console.WriteLine($"Editor at 256× advanced two forest years to tick {sandbox.SimulationTick}.");
                    Close();
                }
            }
            SwapBuffers(); if (!open) Close();
        }
        private void ClearEditorFrame()
        {
            GL.Viewport(0, 0, FramebufferSize.X, FramebufferSize.Y);
            GL.ClearColor(.08f, .1f, .12f, 1); GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        }
        protected override void UnloadScene()
        {
            editor?.StopBackgroundOperations(sandbox);
            startup?.Dispose(); startup = null;
            preview?.Dispose(); preview = null;
            ui?.Dispose(); sandbox?.Dispose(); ui = null; sandbox = null;
        }
    }
}
