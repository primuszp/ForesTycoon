using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Engine;

namespace ForesTycoon;

/// <summary>Build the playable estate with the same scene loader and forestry orders used by the game.</summary>
internal static class OakHaulScenario
{
    internal const string ScenePath = "Content/Scenes/tolgyes-fuvar.project.json";
    internal const string PlantingScenePath = "Content/Scenes/tolgyes-telepites.project.json";
    private const int Size = 16, ForestLanding = 151, RoadLanding = 147, Mill = 195;

    internal static void Export(string path, bool largeHaul = false, bool planting = false, int plotWidth = 0, int plotDepth = 0)
    {
        int side = largeHaul ? 96 : Size, margin = (side - Size) / 2;
        int Tile(int local) => (local / Size + margin) * side + local % Size + margin;
        if (plotDepth == 0) plotDepth = plotWidth;
        bool sizeTrial = plotWidth != 0;
        if (sizeTrial && (!planting || largeHaul || plotWidth is < 2 or > 10 || plotDepth is < 2 or > 7))
            throw new ArgumentOutOfRangeException(nameof(plotWidth));
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(side + 1, 42),
            (_, v) => sizeTrial ? 4 : 4 + Math.Clamp((v - margin - 9) / 3, 0, 2));
        var soil = SoilLandscapeDefinition.Default;
        if (sizeTrial) {
            int loam = Enumerable.Range(0, soil.Catalog.Profiles.Length).Single(i => soil.Catalog[i].Id == "loam");
            soil = new SoilLandscapeDefinition(1, soil.Catalog,
                Enumerable.Range(0, side * side).ToDictionary(id => id, _ => checked((byte)loam)));
        }
        using var world = new SimulationWorld(map, planting ? EcologyTime.MinGameSecondsPerYear : EcologyTime.DefaultGameSecondsPerYear, soil, ClimateDefinition.Default);
        var project = world.RuleProjectDocument;
        project.Name = largeHaul ? "Nagyerdő-fuvar" : planting ? "Tölgyes – telepítéstől a malomig" : "Tölgyes-fuvar";
        var forest = new Dictionary<int, ForestSpecies>();
        for (int u = 0; u < Size; u++)
            for (int v = 0; v < Size; v++)
            {
                int tile = Tile(u * Size + v);
                bool oak = (u - 8) * (u - 8) + (v - 10) * (v - 10) < 20 && v >= 8;
                bool fringe = v >= 9 && u < 4 && (u + v) % 4 != 0;
                forest[tile] = sizeTrial ? ForestSpecies.None : oak ? ForestSpecies.Oak : fringe ? ForestSpecies.Birch
                    : v > 10 && u > 12 ? ForestSpecies.Spruce : ForestSpecies.None;
            }
        int[] stand = { Tile(136), Tile(137), Tile(152), Tile(153) };
        int[] plotCorners = [stand[0], stand[2], stand[3], stand[1]];
        if (sizeTrial) {
            int left = 9 - plotWidth / 2, right = left + plotWidth - 1, front = 8, back = front + plotDepth - 1;
            plotCorners = [left * side + front, right * side + front, right * side + back, left * side + back];
        }
        if (planting)
            foreach (int tile in stand) forest[tile] = ForestSpecies.None;
        world.Forest.PaintInitialForest(forest);
        map.BuildRoadTilePath(Tile(34), Tile(210), RoadPaving.Macadam);
        map.MarkSkidTrailPath(Tile(130), Tile(135));
        var logistics = world.Logistics;
        Require(logistics.PlaceMill(Tile(Mill)));
        Require(logistics.PlaceDepot(Tile(67)));
        int[] boundary = { Tile(72), Tile(200), Tile(203), Tile(174), Tile(110), Tile(76) };
        Require(logistics.DefineCompartment(planting ? plotCorners : boundary));
        if (!planting) SimulationWork.Complete(logistics.DesignateWork(stand, new WorkResult<int>(), thinningPercent: 30, compartmentNumber: logistics.Compartments[0].Number));
        var site = logistics.Sites.SingleOrDefault();
        Require(logistics.PlaceStack(Tile(ForestLanding)));
        Require(logistics.PlaceStack(Tile(RoadLanding)));
        if (!planting) {
            var source = logistics.StackAt(Tile(ForestLanding));
            Require(logistics.AssignProcessor(logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester), source));
            Require(logistics.AssignForwarder(logistics.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder), source, Tile(RoadLanding)));
            Require(logistics.AssignTruck(logistics.Trucks.Single(), logistics.StackAt(Tile(RoadLanding)), Tile(Mill)));
        }
        if (largeHaul) {
            // Save a live transfer so all runs start with real work and an imminent mill delivery.
            while (!logistics.Inventory.Trucks.Values.Any(load => load.Volume > .1f)) {
                if (world.SimulationTick >= 9000) throw new InvalidDataException("No timber reached the road truck.");
                world.Update(FixedStepClock.DefaultStepSeconds);
            }
            Console.WriteLine($"Haul checkpoint: {side}x{side}, {world.Forest.IndividualTreeCount} trees, tick {world.SimulationTick}.");
        }
        project.World = WorldLoader.CaptureScenario(world);
        project.World.Name = project.Name;
        project.World.Missions.Add(new MissionGoal { Id = "elso-tolgyfuvar", Title = "Az első tölgyfuvar",
            Description = planting ? "Az erdőrészletre telepíts tölgyet, ápold, majd jelölj ki gyérítést. Állítsd helyre a közelítőnyomot az úttól az erdőig. A processzort küldd az erdei saranghoz, a kihordót onnan az út menti rakodóhoz, a teherautót a rakodótól a malomhoz." : "Indítsd az időt. A gépsor a kijelölt tölgyest gyéríti. Kövesd a kihordót az erdei sarangtól az út menti rakodóig, majd a teherautót a fűrészmalomig.",
            Metric = "world.deliveredTimber", Target = planting ? 0.001 : Math.Min(1, site.InitialVolume) });
        BindEstateSounds(project);
        File.WriteAllText(path, project.ToJson());
        if (!planting) Console.WriteLine($"Tölgyes-fuvar: {site.MarkedTrees.Count} kijelölt fa, {site.InitialVolume:F2} m³.");
        void Require(bool placed) { if (!placed) throw new InvalidDataException(logistics.Status); }
    }

    internal static void BindEstateSounds(RuleProject project)
    {
        foreach (string key in project.Presentation.MachineSounds.Keys.ToArray()) {
            bool moving = key.EndsWith(".driving", StringComparison.Ordinal);
            bool saw = key == "harvester.felling";
            project.Presentation.MachineSounds[key] = project.Presentation.MachineSounds[key] with {
                File = moving ? "estate/diesel.wav" : saw ? "estate/saw.wav" : "estate/hydraulics.wav",
                ContactFile = ActorBindingDefaults.Synchronized(key) ? "estate/timber.wav" : null };
        }
        project.Presentation.Sounds["Wind"] = project.Presentation.Sounds["Wind"] with { File = "estate/canopy.wav" };
    }
}
