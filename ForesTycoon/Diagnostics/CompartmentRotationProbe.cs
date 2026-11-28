using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ForesTycoon;

/// <summary>Advance a planted oak cohort through complete forest months, including weather, water and competition.</summary>
internal static class CompartmentRotationProbe
{
    internal static void SaveBrowsedEstate(string filename, bool fenced = false, bool maintained = false)
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 2), 120);
        world.Forest.Clear();
        world.Forest.PaintInitialForest(new Dictionary<int, ForestSpecies> {
            [101] = ForestSpecies.Oak, [117] = ForestSpecies.Oak, [133] = ForestSpecies.Oak
        });
        world.QueueCompartment([102, 150, 152, 104]);
        world.QueueCompartmentOrder(102, CompartmentWork.Plant, (int)ForestSpecies.Oak);
        world.ExecutePendingCommands();
        double initialExpenses = world.Expenses;
        if (fenced) {
            world.QueueCompartmentOrder(102, CompartmentWork.BuildFence);
            world.ExecutePendingCommands();
            if (!world.Logistics.FencedCompartments.Contains(1)) throw new InvalidDataException(world.Logistics.Status);
        }
        double builtExpenses = world.Expenses;
        if (maintained) {
            world.QueueCompartmentOrder(102, CompartmentWork.SetFenceMaintenance, 1);
            world.ExecutePendingCommands();
        }
        int repairs = 0;
        for (int tick = 1; tick <= 18000; tick++) {
            world.Update(1d / 30);
            if (maintained && tick % 900 == 0) {
                if (world.Logistics.FenceDamage(1) != 0) throw new InvalidDataException(world.Logistics.Status);
                repairs++;
            }
        }
        var parcel = world.Logistics.Compartments.Single();
        var affected = world.Forest.IndividualTrees.Patches.Where(p => parcel.Tiles.Contains(p.Key))
            .SelectMany(p => p.Value.Trees.Take(p.Value.Count)).Where(t => t.BrowsedHeight > 0).ToArray();
        if (!fenced && affected.Length == 0) throw new InvalidDataException("No browsing observed on the planted estate.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filename)));
        using var output = File.Create(filename);
        world.Save(output);
        Console.WriteLine($"Kerítés {fenced} · {world.Logistics.FenceLength(parcel):F2} m perem · {builtExpenses - initialExpenses:F2} eFt építés · {repairs} javítás · {world.Expenses - builtExpenses:F2} eFt javítás · vadkár · {affected.Length} élő fa · {affected.Sum(t => t.BrowsedHeight):F2} m");
    }

    internal static void Run(string filename, bool control, bool snapshots, bool fertile, bool thin)
    {
        const double secondsPerYear = 120;
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(9, 42), (_, _) => fertile ? 2 : 4), secondsPerYear);
        if (control) {
            var rules = world.RuleProjectDocument;
            var mortality = rules.Rules.Single(r => r.Id == "forest.mortality");
            mortality.Effects.Single().Influence.Terms.Single(t => t.Conditions.Any(c => c.Field == "plantingRank")).Enabled = false;
            world.QueueRuleProject(rules);
        }
        world.Forest.Clear();
        world.QueueCompartment([18, 42, 44, 20]);
        world.QueueCompartmentOrder(18, CompartmentWork.Plant, (int)ForestSpecies.Oak);
        world.ExecutePendingCommands();
        var parcel = world.Logistics.Compartments.Single();
        IEnumerable<ForestTree> Trees() {
            foreach (int tile in parcel.Tiles) {
                if (!world.Forest.IndividualTrees.TryGet(tile, out var patch)) continue;
                for (int i = 0; i < patch.Count; i++) yield return patch.Trees[i];
            }
        }
        var planted = Trees().Select(tree => tree.Id).ToHashSet();
        if (planted.Count == 0) throw new InvalidDataException("Empty initial plantation.");
        int years = (int)Math.Ceiling(TreeLifePhases.NextAge(ForestSpecies.Oak, TreeLifePhase.Mature)) + 1;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filename)));
        using var writer = new StreamWriter(filename) { AutoFlush = true };
        writer.WriteLine("year,initial_oaks_alive,all_living,seedling,sapling,young,mature,old,senescent,basal_area_m2,mean_height_m,mean_diameter_m,mean_health,mean_light,mean_water,mean_space,mean_fitness,mean_crown_width_m,planted_mean_crown_width_m,removed_by_thinning,care_tiles");
        int removed = 0;
        for (int month = 0; month <= years * 12; month++) {
            if (month > 0) world.Update(secondsPerYear / 12);
            if (month == 5) {
                world.QueueCompartmentOrder(18, CompartmentWork.Tend);
                world.ExecutePendingCommands();
            }
            if (month % 12 != 0) continue;
            if (thin && month / 12 is 45 or 80 or 115) {
                int before = Trees().Count();
                world.QueueCompartmentOrder(18, CompartmentWork.Thin, 35);
                world.ExecutePendingCommands();
                foreach (var site in world.Logistics.Sites)
                    foreach (int tile in site.Tiles)
                        SimulationWork.Complete(world.Forest.ExtractTimberWork(tile, float.MaxValue, new WorkResult<float>(), site.MarkedTrees));
                removed += before - Trees().Count();
            }
            if ((snapshots || fertile) && (month == 0 || month == 15 * 12 || month == years * 12 || fertile && month == 80 * 12)) {
                string stage = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(filename)), $"oak-{month / 12:D3}.world.json");
                using var output = File.Create(stage);
                world.Save(output);
            }
            var trees = Trees().ToArray();
            var counts = new int[6];
            double basal = 0;
            foreach (var tree in trees) {
                counts[(int)TreeLifePhases.Of(tree.Species, tree.Age(world.Forest.ForestYear))]++;
                double diameter = tree.At(world.Forest.ForestYear).Diameter;
                basal += Math.PI * diameter * diameter / 4;
            }
            double Mean(Func<ForestTree, double> value) => trees.Length == 0 ? 0 : trees.Average(value);
            var survivors = trees.Where(t => planted.Contains(t.Id)).ToArray();
            var measures = new[] { basal, Mean(t => t.At(world.Forest.ForestYear).Height), Mean(t => t.At(world.Forest.ForestYear).Diameter),
                Mean(t => t.Health), Mean(t => t.Resources.Light), Mean(t => t.Resources.Water), Mean(t => t.Resources.Space),
                Mean(t => world.Forest.SiteFitness(t.Species, t.TileId)), Mean(t => 2 * t.At(world.Forest.ForestYear).CrownRadius),
                survivors.Length == 0 ? 0 : survivors.Average(t => 2d * t.At(world.Forest.ForestYear).CrownRadius) };
            writer.WriteLine(string.Join(",", new[] { month / 12, survivors.Length, trees.Length }.Concat(counts)) +
                "," + string.Join(",", measures.Select(x => x.ToString("F4", CultureInfo.InvariantCulture))) + "," + removed + "," + (month >= 12 ? world.LastForestryArea.Applied : 0));
        }
    }
}
