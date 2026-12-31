using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ForesTycoon;

internal static class TrafficEstate
{
    const int Side = 64;
    static int Tile(int x, int y, int quarter = 0, int size = 1)
    {
        for (int i = 0; i < quarter % 4; i++) (x, y) = (Side - y - size + 1, x);
        return x * Side + y;
    }

    static void Build(SimulationWorld world, bool mixed)
    {
        if (mixed)
        {
            var project = world.RuleProjectDocument;
            project.Name = "Fenyves – vegyes erdei forgalom";
            project.Presentation.SceneModels[SceneModels.ForesterCar] = new() { File = "Assets/Licensed/car_002.glb" };
            project.Presentation.SceneModels[SceneModels.ForesterVan] = new() { File = "Assets/Licensed/cargo_car_001.glb" };
            project.Presentation.MachineModels["skidder"] = new() { File = "Assets/Licensed/tractor_002.glb" };
            project.Presentation.SceneModels[SceneModels.TruckCab] = new() { File = "Assets/Licensed/truck_002.glb" };
            project.Presentation.MachineModels["harvester"] = new() { File = "Assets/Licensed/harvester_vehicle_002.glb" };
            project.Presentation.MachineModels["forwarder"] = new() { File = "Assets/Licensed/forestry_vehicle_002.glb" };
            world.QueueRuleProject(project);
            world.ExecutePendingCommands();
        }
        using var model = VehicleRenderer.LoadModel(TruckParts.From(world.Presentation));
        world.VehicleState.TruckModel = model.Geometry;
        world.Forest.Clear();
        var l = world.Logistics;
        void Require(bool ok, string step)
        {
            if (!ok) throw new InvalidDataException($"{step} – {l.Status}");
        }
        void Road(int a, int b, RoadPaving paving)
        {
            world.Map.BuildRoadTilePath(a, b, paving);
            Require(world.Map.IsRoadTile(a) && world.Map.IsRoadTile(b), $"Út {a}–{b}");
        }
        int[] axes = [20, 32, 44];
        for (int q = 0; q < 4; q++)
        {
            if (mixed) Road(Tile(6, 12, q), Tile(58, 12, q), RoadPaving.Asphalt);
            Road(Tile(6, 6, q), Tile(58, 6, q), RoadPaving.Macadam);
            if (q < 2)
                foreach (int x in axes) Road(Tile(x, 2, q), Tile(x, 62, q), RoadPaving.Asphalt);
        }
        for (int q = 0; q < 4; q++)
            foreach (int x in axes)
            {
                Require(l.PlaceMill(Tile(x + 3, 7, q, 2)), "Malom");
                Require(l.PlaceDepot(Tile(x - 3, 2, q, 3)), "Gépudvar");
                while (l.Trucks.Count(t => t.Home == l.Depots[^1]) < 4)
                    l.AddFleetVehicle(l.Depots[^1], FleetVehicleType.Truck);
                Require(l.PlaceStack(Tile(x + 1, 3, q)), "Sarang");
                l.Stacks[^1].Add(2000, 200000);
            }
        for (int i = 0; i < 12; i++)
        {
            int opposite = (i / 3 + 2) % 4 * 3;
            int[] targets = [opposite + 2 - i % 3, opposite + (3 - i % 3) % 3, (i + 3) % 12, (i + 10) % 12];
            int j = 0;
            foreach (var t in l.Trucks.Where(t => t.Home == l.Depots[i]))
            {
                Require(l.AssignTruck(t, l.Stacks[i], l.Mills[targets[j++]].TileId), "Fuvar");
                t.RepeatHaul = true;
            }
        }
        if (mixed) for (int q = 0; q < 4; q++)
        {
            var placed = new WorkResult<bool>();
            SimulationWork.Complete(l.PlaceOfficeWork(Tile(26, 4, q, 2), placed));
            Require(placed.Value, "Erdészet");
            foreach (int x in new[] { 14, 37 })
            {
                Require(l.PlaceDepot(Tile(x, 13, q, 3)), "Közelítő gépudvar");
                var depot = l.Depots[^1];
                var type = x == 14 ? FleetVehicleType.Forwarder : FleetVehicleType.Skidder;
                l.AddFleetVehicle(depot, type);
                if (type == FleetVehicleType.Skidder) continue;   // it goes into a felling once the forest stands
                int start = Tile(15, 11, q), end = Tile(23, 11, q);
                Require(l.PlaceStack(start) && l.PlaceStack(end), "Közelítő rakodó");
                l.StackAt(start).Add(24, 2400);
                Require(l.AssignForwarder(l.Machines[^1], l.StackAt(start), end), "Közelítés");
            }
        }
        if (mixed)
        {
            Road(Tile(10, 1), Tile(52, 1), RoadPaving.Asphalt);
            foreach (int x in new[] { 10, 52 })
            {
                Road(Tile(x, 1), Tile(x, 6), RoadPaving.Asphalt);
                var placed = new WorkResult<bool>();
                SimulationWork.Complete(l.PlaceOfficeWork(Tile(x == 10 ? 8 : 53, 3), placed));
                Require(placed.Value, "Körzeti iroda");
            }
            for (int i = 0; i < l.Offices.Count; i++)
            {
                var office = l.Offices[i];
                while (office.Foresters.Count < (i < 4 ? 4 : 5)) l.AddForester(office);
                for (int j = i < 4 ? 2 : 0; j < office.Foresters.Count; j++)
                {
                    var car = office.Foresters[j];
                    car.ShuttleOffice = l.Offices[i < 4 ? (i + 2) % 4 : 9 - i].Id;
                    car.WorkLeft = i < 4 ? 158 + 7 * i + 12 * (j - 2) : 216 + (i - 4) * 16 + j * 6;
                    if (j == 0 || j == 2 && i < 4) car.CruiseLimit = .55;
                }
            }
            Require(l.PlaceDepot(Tile(22, 33)), "Kitermelő gépudvar");
            l.AddFleetVehicle(l.Depots[^1], FleetVehicleType.Processor);
            Require(l.PlaceStack(Tile(26, 33)), "Kitermelő rakodó");
        }
        var woods = new Dictionary<int, ForestSpecies>();
        foreach (var tile in world.Map.Tiles)
        {
            int x = tile.Id / Side, y = tile.Id % Side;
            static int Gap(int p) => Math.Min(Math.Min(Math.Abs(p - 6), Math.Abs(p - 58)), Math.Min(Math.Abs(p - 32), Math.Abs(Math.Abs(p - 32) - 12)));
            if (mixed && (Math.Abs(Math.Abs(x - 32) - 20) < 2 || Math.Abs(Math.Abs(y - 32) - 20) < 2)) continue;
            if (Gap(x) < 2 || Gap(y) < 2 || world.Map.IsBuildingTile(tile.Id) || l.StackAt(tile.Id) != null) continue;
            if (world.Map.IsRoadTile(tile.Id) || mixed && y <= 2 && x is >= 9 and <= 53) continue;
            double patch = Math.Sin(.45 * x + .17 * y) + Math.Cos(.36 * y - .22 * x) + .4 * Math.Sin(.91 * x - .8 * y);
            if (patch > .25 || x < 5 || x > 59 || y < 5 || y > 59)
                woods[tile.Id] = patch < .6 ? ForestSpecies.Birch : x + y > 64 ? ForestSpecies.Spruce : ForestSpecies.Oak;
        }
        if (mixed) for (int q = 0; q < 4; q++)
            foreach (int x in new[] { 22, 38, 25, 35, 29, 33 })
            {
                int[] parcel = [Tile(x, 18, q), Tile(x + 1, 18, q), Tile(x + 1, 19, q), Tile(x, 19, q)];
                foreach (int id in parcel) woods[id] = ForestSpecies.Oak;
                Require(l.DefineCompartment(parcel), "Felmérendő erdőrészlet");
            }
        if (mixed)
        {
            int[] stand = [Tile(25, 36), Tile(26, 36), Tile(26, 37), Tile(25, 37)];
            foreach (int id in stand) woods[id] = ForestSpecies.Oak;
            Require(l.DefineCompartment(stand), "Kitermelő erdőrészlet");
        }
        world.Forest.PaintInitialForest(woods);
        if (mixed)
        {
            var parcel = l.Compartments[^1];
            SimulationWork.Complete(l.DesignateWork(parcel.Tiles.ToArray(), new WorkResult<int>(), thinningPercent: 30,
                compartmentNumber: parcel.Number));
            Require(l.Sites.Count > 0, "Fakijelölés");
            world.Map.MarkSkidTrailPath(Tile(25, 32), Tile(25, 35));
            foreach (var skidder in l.Machines.Where(m => m.Skidder)) {
                world.Map.TryGetTileCenter(skidder.Home.TileId, out var yard);
                var felling = l.Compartments.Where(c => !l.Sites.Exists(s => s.CompartmentNumber == c.Number))
                    .MinBy(c => { world.Map.TryGetTileCenter(c.Tiles.First(), out var at); return (at - yard).Length; });
                SimulationWork.Complete(l.DesignateWork(felling.Tiles.ToArray(), new WorkResult<int>(), compartmentNumber: felling.Number));
                var sent = new WorkResult<bool>();
                SimulationWork.Complete(l.AssignSkidderWork(skidder, felling.Tiles.First(), sent));
                Require(sent.Value, "Vonszoló: " + l.Status);
            }
        }
        Console.WriteLine($"roads={world.Map.Tiles.Count(t => world.Map.IsRoadTile(t.Id))} fleet={l.Trucks.Count}");
    }

    // Check the physical bodies at each completed tick. Parked and queued trucks are in their yards.
    static void CheckRoad(SimulationWorld world, int tick, TextWriter report, ref int truckTouches, ref int carTouches)
    {
        const int stride = 5;
        var road = world.Vehicles.Where(v => v.Kinematics != null && !v.TransitArrived && !v.AtDepotGate &&
            v.FleetOwner?.Parking != true && !(v.DockQueued && v.TrafficReason != null)).ToArray();
        var cars = world.Logistics.Foresters.Where(f => f.Ride != null && (!f.AtEnd || f.WorkingOnSite)).ToArray();
        int n = road.Length + cars.Length;
        Span<RigBox> boxes = stackalloc RigBox[stride * n];
        Span<int> count = stackalloc int[n];
        string Name(int i) => i < road.Length ? $"truck-{road[i].Id}" : $"car-{cars[i - road.Length].Id}";
        for (int i = 0; i < n; i++)
        {
            var body = boxes.Slice(i * stride, stride);
            if (i < road.Length) count[i] = road[i].RoadBoxes(body);
            else
            {
                var car = cars[i - road.Length];
                var (axle, yaw) = car.Ride.Units[0];
                body[0] = car.BodyAt(world.Map, axle, yaw);
                count[i] = 1;
            }
            for (int j = 0; j < i; j++)
            {
                if (!RigBox.Touch(body[..count[i]], boxes.Slice(j * stride, count[j]))) continue;
                if (i < road.Length) truckTouches++; else carTouches++;
                report.WriteLine($"{tick} {Name(i)} {Name(j)} {body[0].Centre} {body[0].Forward} {boxes[j * stride].Centre} {boxes[j * stride].Forward}");
            }
        }
    }

    internal static void Run(string output, bool mixed = false, string checkpoint = null)
    {
        Directory.CreateDirectory(output);
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(Side + 1, 42), (_, _) => 4), mixed ? 1200 : EcologyTime.DefaultGameSecondsPerYear);
        if (checkpoint == null) Build(world, mixed);
        else
        {
            using var stream = File.OpenRead(checkpoint);
            world.Load(stream);
            if (world.SimulationTick != 1650 || world.Logistics.Mills.Count() != 12)
                throw new InvalidDataException("A Fenyves pálya 1650. lépésben mentett állapota szükséges.");
        }
        double initialDelivery = world.DeliveredTimber;
        string file = Path.Combine(output, "fenyves.json");
        var l = world.Logistics;
        using var report = new StreamWriter(Path.Combine(output, "contacts.log")) { AutoFlush = true };
        using var log = new StreamWriter(Path.Combine(output, "traffic.tsv")) { AutoFlush = true };
        log.WriteLine("Lépés\tHaladó kamion\tVárakozó kamion\tHaladó autó\tElőzés megkezdve\tKamionérintkezés (pár × lépés)\tAutóérintkezés (pár × lépés)\tLeszállítva (m³)");
        using var waits = new StreamWriter(Path.Combine(output, "waits.tsv"));
        var metrics = new TrafficMetrics(waits);
        var passing = new HashSet<int>();
        var driven = new HashSet<int>();
        var worked = new HashSet<int>();
        int start = checkpoint == null ? 0 : 1650;
        int end = checkpoint == null ? 10800 : 18000;
        int lastShuttleMove = start;
        int truckTouches = 0, carTouches = 0, passes = 0;
        for (int tick = start + 1; tick <= end; tick++)
        {
            if (mixed && tick == 1400 && !l.AssignProcessor(l.Machines[^1], l.StackAt(Tile(26, 33))))
                throw new InvalidDataException(l.Status);
            if (mixed && tick is 1520 or 1600)
            {
                for (int i = 0; i < l.Compartments.Count - 1; i++)
                {
                    if (tick == 1520 ? i % 6 != 0 : i % 6 == 0) continue;
                    var parcel = l.Compartments[i];
                    var error = l.QueueForesterOrder(parcel, parcel.Tiles[0], 0, 0, null, world.Forest.ForestYear, ForesterJobKind.Survey);
                    if (error != null) throw new InvalidDataException(error);
                }
            }
            world.Update(1d / 30);
            if (tick == 1650)
            {
                using (var stream = File.Create(file)) world.Save(stream);
                using (var stream = File.OpenRead(file)) world.Load(stream);
                l = world.Logistics;
            }
            metrics.Observe(world, tick, world.Tuning[Tune.VehicleTimeScale] / 30);
            CheckRoad(world, tick, report, ref truckTouches, ref carTouches);
            foreach (var f in l.Foresters)
            {
                if (f.Motion.Speed > .001)
                {
                    driven.Add(f.Id);
                    if (f.ShuttleOffice != 0) lastShuttleMove = tick;
                }
                if (f.Passing is { Obstacle: < 0 })
                {
                    if (passing.Add(f.Id)) passes++;
                }
                else passing.Remove(f.Id);
            }
            if (mixed && tick > 2700 && tick - lastShuttleMove > 450)
                throw new InvalidDataException($"Az irodaközi forgalom leállt. Utolsó mozgás a(z) {lastShuttleMove}. lépésben.");
            foreach (var m in l.Machines)
                if (m.State is ForestMachineState.Loading or ForestMachineState.Unloading or ForestMachineState.Felling)
                    worked.Add(m.Id);
            if (tick % 150 != 0) continue;
            var trucks = l.Trucks.Select(t => t.Vehicle).Where(v => v != null).ToArray();
            int moving = trucks.Count(v => v.CurrentSpeed > .001);
            int waiting = trucks.Count(v => v.TrafficWait > 0);
            int cars = l.Foresters.Count(f => f.Motion.Speed > .001);
            log.WriteLine($"{tick}\t{moving}\t{waiting}\t{cars}\t{passes}\t{truckTouches}\t{carTouches}\t{world.DeliveredTimber:F1}");
            Console.WriteLine($"{tick} moving={moving} cars={cars} delivered={world.DeliveredTimber:F1} truck={truckTouches} car={carTouches}");
        }
        metrics.Finish();
        Console.WriteLine(FormattableString.Invariant($"initial={initialDelivery:F1} deliveredDuringRun={world.DeliveredTimber - initialDelivery:F1}"));
        foreach (var truck in world.Vehicles.Where(v => v.TrafficWait >= 60 && v.Kinematics != null))
        {
            var axle = truck.Kinematics.Units[0].Axle * WorldScale.MetresToWorld;
            Console.WriteLine($"truck-{truck.Id} ({axle.X:F1}, {axle.Y:F1}) {truck.TrafficWait:F0}s {truck.TrafficReason} tile={truck.TrafficTile} blocker={truck.BlockingVehicle}");
        }
        foreach (var car in l.Foresters.Where(f => !f.AtEnd && f.Ride != null && f.Motion.Speed < .001))
        {
            var axle = car.Ride.Units[0].Axle * WorldScale.MetresToWorld;
            Console.WriteLine($"car-{car.Id} ({axle.X:F1}, {axle.Y:F1}) {car.Tile} -> {car.Path[car.PathIndex + 1]} gap={world.VehicleState.SharedRoadSpace(car, car.Path, car.Motion.Position):F1}");
        }
        Console.WriteLine($"cars={driven.Count} machines={worked.Count} passes={passes} mills={string.Join(",", l.Mills.Select(m => Math.Round(m.Received)))}");
        if (mixed && (truckTouches != 0 || carTouches != 0))
            throw new InvalidDataException($"Járműátfedés történt. Kamion {truckTouches}, autó {carTouches} pár × lépés. Részletek a contacts.log fájlban.");
        if (l.Mills.Any(m => m.Received <= 0) || mixed && (driven.Count != l.Foresters.Count() || worked.Count < 9 || passes == 0))
            throw new InvalidDataException("A forgalmi próba egy része nem indult el.");
    }
}
