using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ForesTycoon.RuleCompiler;
using ForesTycoon.Engine;

namespace ForesTycoon;

internal static class GraphRuntimeHost
{
    internal static bool RunHeadless(string[] args)
    {
        if (args.Length < 4 || args[0] != "--run-rule-project") return false;
        if (!int.TryParse(args[2], out int ticks) || ticks < 0 || ticks > 100000) throw new ArgumentException("0–100000 tick szükséges.");
        var project = RuleProject.FromJson(File.ReadAllText(args[1]));
        bool fromSave = args.Length >= 6 && args[4] == "--world";
        ulong appliedTick = Simulate(project, ticks, args[3], fromSave ? args[5] : null, args.Contains("--migrate"));
        int acknowledgement = Array.IndexOf(args, "--ack");
        if (acknowledgement >= 0)
            new RuntimeHandoffAcknowledgement(project.ContentRevision(), AlgorithmBuild.CurrentRevision, appliedTick).Write(args[acknowledgement + 1]);
        Console.WriteLine("Gráfszimuláció kész: " + Path.GetFullPath(args[3])); return true;
    }

    internal static ulong Simulate(RuleProject project, int ticks, string output, string save, bool migrate = false)
    {
        if (project.Algorithms != null && project.Algorithms.Revision != AlgorithmBuild.CurrentRevision) throw new InvalidDataException("A futtató algoritmusrevíziója eltér a projekttől.");
        using var world = save != null ? new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false)
            : WorldLoader.CreateProject(project);
        if (save != null) {
            using var input = File.OpenRead(save); world.Load(input, allowAlgorithmMigration: migrate);
            world.QueueRuleProject(project); world.ExecutePendingCommands();
        }
        ulong appliedTick = world.SimulationTick;
        var trace = new List<object>();
        for (int i = 0; i <= ticks; i++) {
            if (i % (int)FixedStepClock.DefaultTicksPerSecond == 0 || i == ticks) trace.Add(new { tick = world.SimulationTick, seconds = i / FixedStepClock.DefaultTicksPerSecond,
                stocks = world.DynamicsValues.ToDictionary(p => p.Key, p => p.Value), fields = world.CaptureTrialFields() });
            if (i < ticks) world.Update(FixedStepClock.DefaultStepSeconds);
            if (world.DynamicsError != null || world.BehaviorError != null) throw new InvalidDataException(world.DynamicsError ?? world.BehaviorError);
        }
        RuleProject.WriteAtomic(output, JsonSerializer.Serialize(new { revision = AlgorithmBuild.CurrentRevision, trace, world = world.ExportRuleWorld("Algoritmusgráf szimuláció") },
            new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        return appliedTick;
    }
    internal static bool DispatchProjectRuntime(string[] args)
    {
        if (!File.Exists(RuleProject.DefaultPath)) return false;
        RuleProject project;
        // An unreadable local project must not keep the game from starting; the rule link reports it in game.
        try { project = RuleProject.FromJson(File.ReadAllText(RuleProject.DefaultPath)); }
        catch (Exception error) when (error is InvalidDataException or JsonException or IOException) {
            Console.WriteLine("A helyi szabályprojektet nem lehet betölteni (" + error.Message + "); a játék a lefordított kódjával indul.");
            return false;
        }
        if (project.Algorithms == null || project.Algorithms.Revision == AlgorithmBuild.CurrentRevision) return false;
        if (AlgorithmBuild.StaleReason(project.Algorithms) is string stale) {
            Console.WriteLine("A projekt algoritmusmásolatát figyelmen kívül hagyom (" + stale + "); a játék a lefordított kódjával indul.");
            return false;
        }
        // Startup builds without asking, so only this checkout and a bundle stored beside a project may take part.
        string workspace = AlgorithmBuild.FindWorkspace();
        if (workspace == null || !string.Equals(Path.GetFullPath(project.Algorithms.WorkspaceRoot), workspace, StringComparison.OrdinalIgnoreCase)
            || !Path.GetDirectoryName(Path.GetFullPath(project.Algorithms.BundlePath))!.EndsWith(".algorithms", StringComparison.OrdinalIgnoreCase)) {
            Console.WriteLine("A projekt algoritmusmásolata idegen munkaterületre vagy mappára mutat; a játék a lefordított kódjával indul.");
            return false;
        }
        Console.WriteLine("Az editor algoritmusgráfjainak fordítása…");
        AlgorithmBuildResult runtime;
        try { runtime = AlgorithmBuild.CompileAsync(project.Algorithms).GetAwaiter().GetResult(); }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException) {
            Console.WriteLine("Az algoritmusgráfok nem fordíthatók (" + error.Message + "); a játék a lefordított kódjával indul.");
            return false;
        }
        using var child = AlgorithmBuild.StartRuntime(runtime, args, RuleProject.DefaultPath);
        return true;
    }
}

// Host observations are outside the editable simulation algorithms; sampling does not advance the world.
sealed partial class GameWorld
{
    internal Dictionary<string, double> CaptureTrialFields()
    {
        var fields = RuleWorldFields.ToDictionary(k => k, ReadRuleValue);
        double volume = 0, height = 0, diameter = 0, health = 0; int count = 0;
        foreach (var patch in Forest.IndividualTrees.Patches.Select(p => p.Value))
            for (int i = 0; i < patch.Count; i++) {
                var tree = patch.Trees[i]; var size = tree.At(Forest.ForestYear);
                volume += ForestTree.Volume(size); height += size.Height; diameter += size.Diameter; health += tree.Health; count++;
            }
        fields["forest.totalVolume"] = volume;
        if (count > 0) {
            fields["forest.meanHeight"] = height / count; fields["forest.meanDiameter"] = diameter / count; fields["forest.meanHealth"] = health / count;
        }
        double condition = 0; int roads = 0;
        for (int i = 0; i < Map.Tiles.Count; i++) if (Map.IsRoadTile(i)) { condition += Map.GetRoadCondition(i); roads++; }
        if (roads > 0) fields["road.meanCondition"] = condition / roads;
        foreach (var stock in DynamicsValues) fields["stock." + stock.Key] = stock.Value;
        return fields;
    }
}
