using System;
using System.IO;
using System.Linq;

namespace ForesTycoon;

/// <summary>A reproducible 16 × 16 estate, using the same planner, carrier orders and receipts as play.</summary>
internal static class RoadTrafficTrack
{
    internal static SimulationWorld Create()
    {
        const int side = 16;
        static int At(int x, int y) => x * side + y;
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(side + 1, 42), (_, _) => 4);
        var world = new SimulationWorld(map);
        var l = world.Logistics;
        void Require(bool ok, string step)
        {
            if (!ok) throw new InvalidDataException($"{step} – {l.Status}");
        }
        try {
            world.Forest.Clear();
            var plan = RoadNetworkPlan.Create(world, RoadPaving.Macadam);
            Require(plan?.TryQueue(world) == true, "Úthálózat");
            world.ExecutePendingCommands();

            // The trunk crosses two north-south roads. The first crossing carries
            // both through routes and a turn from the shared landing to the paper mill.
            int landing = At(1, 6), north = At(3, 1), mill = At(13, 6), paper = At(5, 9);
            Require(l.PlaceMill(mill), "Fűrésztelep");
            var placed = new WorkResult<bool>();
            SimulationWork.Complete(l.PlaceMillWork(paper, placed, ForestIndustry.PaperMill, side: 2));
            Require(placed.Value, "Papírgyár");
            Require(l.PlaceDepot(At(0, 2)), "Nyugati gépudvar");
            l.AddFleetVehicle(l.Depots[0], FleetVehicleType.Truck);
            Require(l.PlaceDepot(At(5, 0)), "Északi gépudvar");
            l.AddFleetVehicle(l.Depots[1], FleetVehicleType.Truck);
            Require(l.PlaceStack(landing) && l.PlaceStack(north), "Rakodók");
            var shared = l.StackAt(landing);
            shared.Add(52, 5200);
            l.StackAt(north).Add(28, 2800);

            int[] stand = [At(1, 8), At(2, 8), At(2, 9), At(1, 9)];
            world.Forest.PaintInitialForest(stand.ToDictionary(id => id, _ => ForestSpecies.Oak));
            Require(l.DefineCompartment(stand), "Erdőrészlet");
            SimulationWork.Complete(l.DesignateWork(stand, new WorkResult<int>(), thinningPercent: 30,
                compartmentNumber: l.Compartments[0].Number));
            Require(l.Sites.Count > 0, "Fakijelölés");
            map.MarkSkidTrailPath(At(2, 5), At(2, 7));
            Require(l.AssignProcessor(l.Machines.First(m => m.Kind == ForestMachineKind.Harvester), shared), "Kitermelés");
            Require(l.AssignTruck(l.Trucks[0], shared, mill), "Fűrésztelepi fuvar");
            Require(l.AssignTruck(l.Trucks[1], shared, paper), "Kanyarodó fuvar");
            Require(l.AssignTruck(l.Trucks[2], l.StackAt(north), paper), "Keresztező fuvar");
            return world;
        } catch { world.Dispose(); throw; }
    }

    internal static void Expand(SimulationWorld world)
    {
        // A second approach runs along the south of the shared landing to the paper mill.
        foreach (var (a,b) in new[] { (5, 11), (11, 107), (74, 75) }) {
            world.QueueRoadPath(a, b, false, RoadPaving.Macadam);
            world.ExecutePendingCommands();
            if (!world.Map.IsRoadTile(b)) throw new InvalidDataException($"Road {a}–{b} failed: {world.Logistics.Status}");
        }
    }

    internal static void AddTraffic(SimulationWorld world, int count)
    {
        var l = world.Logistics;
        while (l.Trucks.Count < count) {
            var template = l.Trucks[l.Trucks.Count % 3];
            l.AddFleetVehicle(template.Home, FleetVehicleType.Truck);
            if (!l.AssignTruck(l.Trucks[^1], template.Source, template.Destination))
                throw new InvalidOperationException(l.Status);
        }
        foreach (var t in l.Trucks) t.RepeatHaul = true;
    }

    internal static void Export(string path)
    {
        using var world = Create();
        var project = world.RuleProjectDocument;
        project.World = WorldLoader.CaptureScenario(world);
        project.Name = project.World.Name = "Két kereszteződés – három rönkszállító";
        project.World.Missions.Add(new MissionGoal {
            Id = "utproba", Title = "Szállíts összesen több mint 80 m³ fát",
            Description = "Indítsd el az időt. A három kamion a rakodókról a fűrésztelepre és a papírgyárba szállít. A kezdő 80 m³ után az új kitermelésre is szükség van.",
            Metric = "world.deliveredTimber", Target = 80.01 });
        RuleProject.WriteAtomic(path, project.ToJson());
        Console.WriteLine(Path.GetFullPath(path));
    }
}
