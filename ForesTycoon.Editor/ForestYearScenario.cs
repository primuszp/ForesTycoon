using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ForesTycoon.Rules;

namespace ForesTycoon.Editor;

internal static class ForestYearScenario
{
    internal static void Export(string path)
    {
        const int size = 16;
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(size + 1, 42),
            (x, y) => 4 + Math.Clamp((y - 10) / 3, 0, 2));
        using var world = new SimulationWorld(map, 360);
        var l = world.Logistics;
        void Require(bool ok) { if (!ok) throw new InvalidDataException(l.Status); }

        var trees = new Dictionary<int, ForestSpecies>();
        for (int x = 0; x < size; x++)
            for (int y = 0; y < size; y++) {
                bool stand = x is 8 or 9 && y is 8 or 9;
                bool edge = y >= 11 + x % 3 || x >= 12 && y > 6 || x < 3 && y >= 6;
                trees[x * size + y] = stand ? ForestSpecies.Oak : !edge ? ForestSpecies.None
                    : (x + y) % 4 == 0 ? ForestSpecies.Birch : x >= 10 ? ForestSpecies.Spruce : ForestSpecies.Pine;
            }
        world.Forest.PaintInitialForest(trees);
        map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        map.MarkSkidTrailPath(130, 135);
        Require(l.PlaceMill(195));
        Require(l.PlaceDepot(67));
        Require(l.PlaceStack(147));
        world.Disasters.AddTruck(l.Depots[0]);
        Require(l.DefineCompartment([136, 152, 153, 137]));
        Require(l.DefineCompartment([163, 179, 180, 164]));
        Require(l.DefineCompartment([56, 72, 73, 57]));
        l.RenameCompartment(1, "Hegyalji tölgyes");
        l.RenameCompartment(2, "Malomréti tisztás");
        l.RenameCompartment(3, "Felső-rét");
        var project = world.RuleProjectDocument;
        OakHaulScenario.BindEstateSounds(project);
        project.World = WorldLoader.CaptureScenario(world);
        project.World.Railways.Add(new RailwayConnection { From = 147, To = 195 });
        project.Name = project.World.Name = "Erdőév – a hegyaljai birtok";
        project.Tuning["ForestWorkReach"] = 3;
        project.Tuning["MinimumServiceCondition"] = .3;
        project.Tuning["SeasonalForestry"] = 1;
        project.Tuning["VehicleTimeScale"] = 8;
        const string growing = "(calendar.month > 2) * (calendar.month < 9)";
        SetSeason("forest.plantSeason", growing);
        SetSeason("forest.careSeason", growing);
        SetSeason("forest.fellSeason", "max(calendar.month < 3; calendar.month > 8)");
        void SetSeason(string id, string formula)
        {
            var graphs = project.Behaviors.Graphs;
            int index = graphs.FindIndex(g => g.Hook == id);
            var hook = GameplayRules.Hooks.Single(h => h.Id == id);
            graphs[index] = RuleFormula.Compile(formula, graphs[index], RuleFormula.Names(hook));
        }
        project.World.Missions.Add(new MissionGoal {
            Id = "hegyalja", Title = "Az első rakomány",
            Description = "Tavasszal gyéríts a Hegyalji tölgyesben. A Faanyagfuvar eszközzel válaszd ki az út menti rakodót és a fűrésztelepet. Nyár végéig telepíts és ápold a fiatalost. Ősszel indul a véghasználat.",
            Metric = "world.deliveredTimber", Target = 1 });
        void Annual(string id, string title, string metric, double target, string help) =>
            project.World.Missions.Add(new MissionGoal { Id = id, Title = title, Metric = metric, Target = target, Description = help });
        Annual("telepites", "Telepítés", EstateGoals.Plant, .09, "Ültesd be a Malomréti tisztást, vagy válassz másik elérhető, üres területet.");
        Annual("apolas", "Ápolás", EstateGoals.Tend, .09, "Ápold a fiatal telepítést a vegetációs időszakban. Évente egyszer számít.");
        Annual("utkapcsolat", "Útbekötés", EstateGoals.Access, 3, "Kösd be a Felső-rétet a gépudvar hálózatába. A részlet minden csempéje legyen elérhető.");
        Annual("szallitas", "Szállítás", EstateGoals.Deliver, 4, "A fűrésztelepre vagy más üzembe érkező fa számít. Közúton és kisvasúton is szállíthatsz.");
        RuleProject.WriteAtomic(path, project.ToJson());
        Console.WriteLine(Path.GetFullPath(path));
    }

    // Only the explicit preview test issues orders. A new estate always waits for the player.
    internal static void StartPreviewHaul(GameWorld world)
    {
        var l = world.Logistics;
        var parcel = l.Compartments[0];
        world.QueueCompartmentOrder(parcel.Tiles[0], CompartmentWork.Thin, 30);
        world.QueueTimberHaul(new(parcel.Number, l.Stacks.Single().Id, l.Mills.Single().TileId,
            l.Machines.Single(m => m.Kind == ForestMachineKind.Harvester).Id,
            FleetVehicleType.Truck, l.Trucks.Single().Id));
    }
}
