using System.Globalization;
using ForesTycoon;
using ForesTycoon.Ecology;
using ForesTycoon.Map;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length != 3 || !int.TryParse(args[0], out int seed) || !int.TryParse(args[1], out int years) || years < 0)
    throw new ArgumentException("Expected a map seed, a nonnegative number of forest years and an output directory.");
string folder = args[2];
Directory.CreateDirectory(folder);

using var world = new SimulationWorld(TerrainSettings.Default.WithNodeSize(17, seed));
world.QueueRuleProject(world.RuleProjectDocument);
world.QueueCalendarSpeed(ForestCalendar.MaximumSpeed);
world.ExecutePendingCommands();
IForestHabitat terrain = world.Map;
double[] hectares = Enumerable.Range(0, terrain.TileCount).Select(i =>
{
    var g = terrain.GetForestTileGeometry(i);
    return (double)g.Width * g.Height / 10000;
}).ToArray();
double totalHa = hectares.Sum();
using var annual = File.CreateText(Path.Combine(folder, "annual.csv"));
using var inventory = File.CreateText(Path.Combine(folder, "inventory.csv"));
annual.WriteLine("year,total_ha,eligible_ha,occupied_tree_ha,all_trees,shrubs,n0_5,n5_10,n10_20,n20_30,n30_40,n40_60,n60plus,height_under_1_3,seedling,age_under_10,median_cm,basal_area_m2,outside_eligible");
inventory.WriteLine("year,id,tile,species,age,height_m,diameter_cm");
for (int year = 0; year <= years; year++)
{
    if (year > 0)
    {
        // Advance exactly one forest day per update, including at the year boundary.
        for (int day = 0; day < 360; day++) world.Update(world.DaySeconds / world.Calendar.Speed);
    }
    if (Math.Abs(world.Forest.ForestYear - year) > 1e-6) throw new Exception("Calendar drift");
    var diameters = new List<double>();
    var bins = new int[7];
    int shrubs = 0, shortTrees = 0, seedlings = 0, underTen = 0, outside = 0;
    double occupied = 0, basalArea = 0;
    var eligible = Enumerable.Range(0, terrain.TileCount).Where(terrain.CanSupportForest).ToHashSet();
    double eligibleHa = eligible.Sum(i => hectares[i]);
    foreach (var (tile, patch) in world.Forest.IndividualTrees.Patches)
    {
        bool hasTrees = false;
        for (int i = 0; i < patch.Count; i++)
        {
            var t = patch.Trees[i];
            if (ForestSpeciesTraits.For(t.Species).Shrub) { shrubs++; continue; }
            hasTrees = true;
            var size = t.At(year);
            double cm = 100d * size.Diameter;
            if (!double.IsFinite(cm) || cm <= 0) throw new Exception("Invalid diameter");
            if (!eligible.Contains(tile)) outside++;
            diameters.Add(cm);
            var age = t.Age(year);
            int diameterClass = cm switch { < 5 => 0, < 10 => 1, < 20 => 2, < 30 => 3, < 40 => 4, < 60 => 5, _ => 6 };
            bins[diameterClass]++;
            if (size.Height < 1.3) shortTrees++;
            if (TreeLifePhases.Of(t.Species, age) == TreeLifePhase.Seedling) seedlings++;
            if (age < 10) underTen++;
            basalArea += Math.PI / 4 * size.Diameter * size.Diameter;
            if (year % 10 == 0) inventory.WriteLine($"{year},{t.Id},{tile},{t.Species},{age:R},{size.Height:R},{cm:R}");
        }
        if (hasTrees) occupied += hectares[tile];
    }
    diameters.Sort();
    int n = diameters.Count;
    double median = n == 0 ? 0 : (diameters[n / 2] + diameters[(n - 1) / 2]) / 2;
    annual.WriteLine($"{year},{totalHa:R},{eligibleHa:R},{occupied:R},{n},{shrubs},{string.Join(",", bins)},{shortTrees},{seedlings},{underTen},{median:R},{basalArea:R},{outside}");
    if (year % 20 == 0) { annual.Flush(); inventory.Flush(); Console.WriteLine($"{seed} year={year} trees={n} area={eligibleHa:F4}"); }
}
