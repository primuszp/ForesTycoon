using System;

namespace ForesTycoon
{
    /// <summary>
    /// What moving a cubic metre costs with each machine, from the tunables alone: machine time plus driving fuel on flat,
    /// sound ground, out loaded and back empty, and the handling at both ends. The rule book shows these, and the
    /// distances at which one machine hands over to the next follow from them.
    /// </summary>
    internal static class HaulEconomics
    {
        /// <summary>Carrying its own bunk: eFt per m³ over the given distance, the drop on the pile included.</summary>
        internal static double Processor(GameTuning t, double tiles) =>
            ProcessorPerTile(t) * tiles + ForestryLogistics.ProcessorDropSeconds / ForwarderLoading.LogVolume * (t[Tune.ProcessorHourCost] + t[Tune.FuelCrane] * t[Tune.DieselPrice]);

        /// <summary>The forwarder's leg: loading from a pile, the trip and unloading.</summary>
        internal static double Forwarder(GameTuning t, double tiles) => ForwarderHandling(t) + ForwarderPerTile(t) * tiles;

        /// <summary>The skidder with its crew, standing tree to sawn logs on the landing: their time and the trail, backwards in and loaded out.</summary>
        internal static double Skidder(GameTuning t, double tiles) =>
            CrewSeconds / t[Tune.SkidderHandling] * (t[Tune.SkidderHourCost] + t[Tune.FuelCrane] * t[Tune.DieselPrice]) +
            tiles * ((t[Tune.SkidderHourCost] + t[Tune.FuelDriving] * t[Tune.DieselPrice]) / Math.Min(t[Tune.ForwarderSpeed], ForestryLogistics.BackingSpeed / TileMetres) +
                (t[Tune.SkidderHourCost] + t[Tune.FuelDrivingLoaded] * t[Tune.DieselPrice]) / t[Tune.ForwarderLoadedSpeed]) / t[Tune.SkidderCapacity];

        /// <summary>The truck's leg on a road of the given paving. shortcut: time only, the truck's fuel comes from its engine model; add it when the estimate has to match the ledger.</summary>
        internal static double Truck(GameTuning t, double tiles, RoadSurface surface) =>
            (TruckLoadSeconds + TruckUnloadSeconds) / Vehicle.StandardCapacity * t[Tune.TruckHourCost] + TruckPerTile(t, surface) * tiles;

        /// <summary>Beyond this many tiles a forwarder from the pile is cheaper than the processor carrying on.</summary>
        internal static double ForwarderPaysFromTiles(GameTuning t)
        {
            double saved = ProcessorPerTile(t) - ForwarderPerTile(t);
            return saved > 0 ? ForwarderHandling(t) / saved : double.PositiveInfinity;
        }

        /// <summary>The timber, in m³, that has to pass a tile before a road there costs less than forwarding over it on a trail.</summary>
        internal static double RoadPaysFromVolume(GameTuning t, RoadPaving paving)
        {
            double saved = ForwarderPerTile(t) - TruckPerTile(t, paving.Surface() == RoadPaving.Asphalt ? RoadSurface.Asphalt : paving == RoadPaving.Dirt ? RoadSurface.Dirt : RoadSurface.Gravel);
            return saved > 0 ? (RoadCosts.Build(paving, t) - t[Tune.TrailCost]) / saved : double.PositiveInfinity;
        }

        // shortcut: the truck's crane times and cruise speed are repeated here, read them from the vehicle model once it names them
        private const double TruckLoadSeconds = 50, TruckUnloadSeconds = 50, TruckCruise = 1.5;

        // Felling, hooking, winching and sawing of a cubic metre, measured on a grown oak stand.
        // shortcut: one stand and the standard tile for all, take them from the site if an order ever shows the estimate
        private const double CrewSeconds = 30, TileMetres = 5 / Engine.WorldScale.MetresToWorld;

        private static double ProcessorPerTile(GameTuning t) =>
            2 / t[Tune.HarvesterSpeed] * (t[Tune.ProcessorHourCost] + (t[Tune.FuelDriving] + t[Tune.FuelDrivingLoaded]) / 2 * t[Tune.DieselPrice]) / t[Tune.ProcessorCapacity];

        private static double ForwarderPerTile(GameTuning t) =>
            ((t[Tune.ForwarderHourCost] + t[Tune.FuelDriving] * t[Tune.DieselPrice]) / t[Tune.ForwarderSpeed] +
             (t[Tune.ForwarderHourCost] + t[Tune.FuelDrivingLoaded] * t[Tune.DieselPrice]) / t[Tune.ForwarderLoadedSpeed]) / t[Tune.ForwarderCapacity];

        private static double ForwarderHandling(GameTuning t) =>
            (1 / t[Tune.ForwarderLoadRate] + 1 / t[Tune.ForwarderUnloadRate]) * (t[Tune.ForwarderHourCost] + t[Tune.FuelCrane] * t[Tune.DieselPrice]);

        private static double TruckPerTile(GameTuning t, RoadSurface surface) =>
            2 / (TruckCruise * VehicleDynamics.SurfacePace(surface)) * t[Tune.TruckHourCost] / Vehicle.StandardCapacity;
    }
}
