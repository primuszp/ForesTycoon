using System;
using ForesTycoon.Rules;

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
}
