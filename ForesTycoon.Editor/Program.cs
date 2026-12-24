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
            string file, worldFile; bool explicitProject;
            try { (file, worldFile, explicitProject) = Options(args); }
            catch (ArgumentException error) { Console.Error.WriteLine(error.Message); Environment.ExitCode = 1; return; }
            RenderBackendSelection.UseOpenGl();
            // The scene holds the whole document and every save writes it; the published rules may be older.
            if (file == null && worldFile == null)
                file = WorldLoader.OpeningScenePath() ?? (System.IO.File.Exists(RuleProject.DefaultPath) ? RuleProject.DefaultPath : null);
            using var window = new EditorWindow(file, worldFile: worldFile, explicitProject: explicitProject); window.Run();
        }

        internal static (string File, string WorldFile, bool ExplicitProject) Options(string[] args)
        {
            string file = null, worldFile = null; bool explicitProject = false;
            for (int i = 0; i < args.Length; i += 2)
            {
                if (args[i] is not ("--model" or "--project" or "--world")) throw new ArgumentException("Ismeretlen kapcsoló: " + args[i]);
                if (i + 1 >= args.Length) throw new ArgumentException("Használat: ForesTycoon.Editor [--model projekt.json] [--world játékmentés.json]");
                if (args[i] == "--world") worldFile = args[i + 1];
                else { file = args[i + 1]; explicitProject = args[i] == "--project"; }
            }
            return (file, worldFile, explicitProject);
        }
    }
}
