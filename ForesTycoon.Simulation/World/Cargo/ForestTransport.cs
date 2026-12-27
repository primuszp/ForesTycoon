namespace ForesTycoon;

/// <summary>The fleet, cargo ledger and forestry operations belonging to one terrain and forest.</summary>
internal sealed class ForestTransport
{
    internal TimberCargoSystem Cargo { get; }
    internal VehicleSystem Vehicles { get; }
    internal ForestryLogistics Logistics { get; }

    internal ForestTransport(TerrainMap map, ForestSystem forest, WorldSystemCollection systems)
    {
        Cargo = systems.Add(new TimberCargoSystem());
        Vehicles = systems.Add(new VehicleSystem(Cargo) {
            Terrain = map,
            TimeScale = SimulationWorld.VehicleTimeScale,
            AreConnected = map.AreNetworkNeighbours,
            // A level crossing is kept clear like a junction: no truck enters it before its exit is free.
            IsJunction = tile => map.GetNetworkNeighbours(tile, stackalloc int[4]) > 2 || map.RailEdges(tile) != RoadEdge.None,
            IsNarrow = tile => map.IsSkidTrail(tile) || map.IsRoadTile(tile) && map.GetRoadPaving(tile) == RoadPaving.Dirt && !map.HasPassingWidth(tile),
            RoadRouteFactory = route => VehicleRoadRoute.Create(map, route),
            RoadRouteWorkFactory = (route, result) => VehicleRoadRoute.CreateWork(map, route, result)
        });
        Logistics = new ForestryLogistics(map, forest) { Vehicles = Vehicles };
        Vehicles.CrossingClosed = Logistics.CrossingClosed;
        Vehicles.SourceLoader = Logistics.Load;
        Vehicles.DestinationReceiver = Logistics.Deliver;
    }
}
