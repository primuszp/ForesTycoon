using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

/// <summary>Build the playable estate with the same scene loader and forestry orders used by the game.</summary>
internal static class OakHaulScenario
{
    internal const string ScenePath = "Content/Scenes/tolgyes-fuvar.project.json";
    private const int Size = 16, ForestLanding = 151, RoadLanding = 147, Mill = 195;

    internal static void Export(string path, bool largeHaul = false)
    {
        int side = largeHaul ? 96 : Size, margin = (side - Size) / 2;
        int Tile(int local) => (local / Size + margin) * side + local % Size + margin;
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(side + 1, 42),
            (_, v) => 4 + Math.Clamp((v - margin - 9) / 3, 0, 2));
        using var world = new SimulationWorld(map);
        var project = world.RuleProjectDocument;
        project.Name = largeHaul ? "Nagyerdő-fuvar" : "Tölgyes-fuvar";
        var forest = new Dictionary<int, ForestSpecies>();
        for (int u = 0; u < Size; u++)
            for (int v = 0; v < Size; v++)
            {
                int tile = Tile(u * Size + v);
                bool oak = (u - 8) * (u - 8) + (v - 10) * (v - 10) < 20 && v >= 8;
                bool fringe = v >= 9 && u < 4 && (u + v) % 4 != 0;
                forest[tile] = oak ? ForestSpecies.Oak : fringe ? ForestSpecies.Birch
                    : v > 10 && u > 12 ? ForestSpecies.Spruce : ForestSpecies.None;
            }
        world.Forest.PaintInitialForest(forest);
        map.BuildRoadTilePath(Tile(34), Tile(210), RoadPaving.Macadam);
        map.MarkSkidTrailPath(Tile(130), Tile(135));
        var logistics = world.Logistics;
        Require(logistics.PlaceMill(Tile(Mill)));
        Require(logistics.PlaceDepot(Tile(67)));
        int[] boundary = { Tile(72), Tile(200), Tile(203), Tile(174), Tile(110), Tile(76) };
        Require(logistics.DefineCompartment(boundary));
        int[] stand = { Tile(136), Tile(137), Tile(152), Tile(153) };
        SimulationWork.Complete(logistics.DesignateWork(stand, new WorkResult<int>(), thinningPercent: 30, compartmentNumber: logistics.Compartments[0].Number));
        var site = logistics.Sites.Single();
        Require(logistics.PlaceStack(Tile(ForestLanding)));
        Require(logistics.PlaceStack(Tile(RoadLanding)));
        var source = logistics.StackAt(Tile(ForestLanding));
        Require(logistics.AssignProcessor(logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester), source));
        Require(logistics.AssignForwarder(logistics.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder), source, Tile(RoadLanding)));
        Require(logistics.AssignTruck(logistics.Trucks.Single(), logistics.StackAt(Tile(RoadLanding)), Tile(Mill)));
        if (largeHaul) {
            // Save a live transfer so all runs start with real work and an imminent mill delivery.
            while (!logistics.Inventory.Trucks.Values.Any(load => load.Volume > .1f)) {
                if (world.SimulationTick >= 9000) throw new InvalidDataException("No timber reached the road truck.");
                world.Update(1d / 30);
            }
            Console.WriteLine($"Haul checkpoint: {side}x{side}, {world.Forest.IndividualTreeCount} trees, tick {world.SimulationTick}.");
        }
        project.World = WorldLoader.CaptureScenario(world);
        project.World.Name = project.Name;
        project.World.Missions.Add(new MissionGoal { Id = "elso-tolgyfuvar", Title = "Az első tölgyfuvar",
            Description = "Indítsd az időt. A gépsor a kijelölt tölgyest gyéríti. Kövesd a kihordót az erdei sarangtól az út menti rakodóig, majd a teherautót a fűrészmalomig.",
            Metric = "world.deliveredTimber", Target = Math.Min(1, site.InitialVolume) });
        foreach (string key in project.Presentation.MachineSounds.Keys.ToArray()) {
            bool moving = key.EndsWith(".driving", StringComparison.Ordinal);
            bool saw = key == "harvester.felling";
            project.Presentation.MachineSounds[key] = project.Presentation.MachineSounds[key] with {
                File = moving ? "estate/diesel.wav" : saw ? "estate/saw.wav" : "estate/hydraulics.wav",
                ContactFile = ActorBindingDefaults.Synchronized(key) ? "estate/timber.wav" : null };
        }
        project.Presentation.Sounds["Wind"] = project.Presentation.Sounds["Wind"] with { File = "estate/canopy.wav" };
        File.WriteAllText(path, project.ToJson());
        Console.WriteLine($"Tölgyes-fuvar: {site.MarkedTrees.Count} kijelölt fa, {site.InitialVolume:F2} m³.");
        void Require(bool placed) { if (!placed) throw new InvalidDataException(logistics.Status); }
    }
}
