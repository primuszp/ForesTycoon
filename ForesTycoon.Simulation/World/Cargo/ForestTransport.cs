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
            TimeScale = SimulationWorld.VehicleTimeScale,
            IsJunction = tile => map.GetNetworkNeighbours(tile, stackalloc int[4]) > 2,
            IsNarrow = tile => map.IsSkidTrail(tile) || map.IsRoadTile(tile) && map.GetRoadPaving(tile) == RoadPaving.Dirt,
            RoadRouteFactory = route => VehicleRoadRoute.Create(map, route),
            RoadRouteWorkFactory = (route, result) => VehicleRoadRoute.CreateWork(map, route, result)
        });
        Logistics = new ForestryLogistics(map, forest) { Vehicles = Vehicles };
        // The map check keeps the per-tile query cheap away from the track.
        Vehicles.IsBarrierDown = tile => map.IsLevelCrossing(tile) && Logistics.BarrierDown(tile);
        Vehicles.SourceLoader = Logistics.Load;
        Vehicles.DestinationReceiver = Logistics.Deliver;
        Vehicles.RouteValidator = Logistics.RouteConnected;
    }
}
