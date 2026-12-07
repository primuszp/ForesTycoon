using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ForesTycoon;

internal static class StandManagementCycle
{
    internal static void Run(string directory, string output)
    {
        var results = new List<object>();
        ulong closingTick = 0;
        foreach (bool continuous in new[] { false, true }) {
            using var world = WorldLoader.CreateStart(Path.GetFullPath(Path.Combine(directory, "plot.project.json")), enableRendering: false);
            using (var input = File.OpenRead(Path.Combine(directory, "before-thinning.world.json"))) world.Load(input);
            var parcel = world.Logistics.Compartments.Single();
            var tiles = parcel.Tiles.ToHashSet();
            int trailPassages = 0;
            double wearAdded = 0, maximumTrailWear = 0;
            world.TrailTraversed += (_, before, after) => {
                trailPassages++;
                wearAdded += Math.Max(0, after - before);
                maximumTrailWear = Math.Max(maximumTrailWear, after);
            };
            var established = new HashSet<ulong>();
            world.Forest.SeedlingEstablished += (_, tree, _) => {
                if (tiles.Contains(tree.TileId)) established.Add(tree.Id);
            };
            world.QueueCompartmentOrder(parcel.Tiles[0], continuous ? CompartmentWork.PlanContinuousCover : CompartmentWork.PlanRotation, 25);
            world.ExecutePendingCommands();
            var first = OakFinalHarvest.Finish(world, world.SimulationTick, applyPlan: true);
            ulong AtYear(int year) => (ulong)Math.Round(year * world.Environment.ForestYearSeconds * 30);
            OakFinalHarvest.Harvest second = continuous ? OakFinalHarvest.Finish(world, AtYear(63), applyPlan: true) : null;
            while (world.SimulationTick < AtYear(80)) world.Update(1d / 30);
            object Survey() {
                var trees = parcel.Tiles.SelectMany(t => world.Forest.TryGetPresentedPatch(t, out var patch)
                    ? patch.Trees.Take(patch.Count) : Enumerable.Empty<ForestTree>()).ToArray();
                double age = world.Forest.ForestYear;
                return new { Year = age, Stems = trees.Length, EstablishedSince45 = established.Count, SurvivingRecruitsSince45 = trees.Count(t => established.Contains(t.Id)),
                    LiveVolumeM3 = trees.Sum(t => (double)ForestTree.Volume(t.At(age))),
                    DiameterClasses5cm = trees.GroupBy(t => (int)Math.Floor(t.At(age).Diameter * 20)).ToDictionary(g => g.Key * 5, g => g.Count()),
                    trailPassages, wearAdded, maximumTrailWear, TrailWear = world.Map.SkidTrailTiles.Order().ToDictionary(t => t, t => world.Map.GetSkidTrailWear(t)),
                    MillReceived = world.Logistics.Mills.Single().Received, world.Balance, world.Income, world.Expenses, world.Logistics.RunningCosts };
            }
            var at80 = Survey();
            var final = continuous ? null : OakFinalHarvest.Finish(world, world.SimulationTick);
            if (!continuous) closingTick = world.SimulationTick;
            while (world.SimulationTick < closingTick) world.Update(1d / 30);
            results.Add(new { continuous, first, second, at80, final, afterWork = Survey() });
            File.WriteAllText(output, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
