using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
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
        Simulate(project, ticks, args[3], fromSave ? args[5] : null);
        Console.WriteLine("Gráfszimuláció kész: " + Path.GetFullPath(args[3])); return true;
    }

    internal static void Simulate(RuleProject project, int ticks, string output, string save)
    {
        using var world = save != null ? new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false)
            : WorldLoader.CreateProject(project);
        if (save != null) {
            using var input = File.OpenRead(save); world.Load(input);
            world.QueueRuleProject(project); world.ExecutePendingCommands();
        }
        var trace = new List<object>();
        for (int i = 0; i <= ticks; i++) {
            if (i % (int)FixedStepClock.DefaultTicksPerSecond == 0 || i == ticks) trace.Add(new { tick = world.SimulationTick, seconds = i / FixedStepClock.DefaultTicksPerSecond,
                stocks = world.DynamicsValues.ToDictionary(p => p.Key, p => p.Value), fields = world.CaptureTrialFields() });
            if (i < ticks) world.Update(FixedStepClock.DefaultStepSeconds);
            if (world.DynamicsError != null || world.BehaviorError != null) throw new InvalidDataException(world.DynamicsError ?? world.BehaviorError);
        }
        RuleProject.WriteAtomic(output, JsonSerializer.Serialize(new { trace, world = world.ExportRuleWorld("Szabályprojekt-szimuláció") },
            new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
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
