using System;
using System.Collections.Generic;
using System.Text.Json;

namespace ForesTycoon;

internal sealed record TimberHaulOrder(int Compartment, int StackId, int MillTile, int ProcessorId, FleetVehicleType Carrier, int CarrierId) : IWorldCommand
{
    public void Execute(IWorldCommandTarget world) => world.ExecuteTimberHaul(this);
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.TimberHaul, 0, 0, 0, 0, false, JsonSerializer.Serialize(this));
}

internal sealed class TimberHaulPreview
{
    internal int[] Extraction, Delivery, TruckApproach;
    internal float PlannedLoad;
    internal string Problem;
    internal bool Ready => Problem == null && Extraction != null && Delivery != null;
}

partial class ForestryLogistics
{
    internal (TimberHaulOrder Order, bool Accepted, string Message) LastTimberHaul { get; private set; }

    // Both the hover preview and the command at the simulation boundary resolve the same
    // named stops and vehicle-specific paths. No vehicle changes jobs until both legs pass.
    internal IEnumerable<int> PreviewExtractionWork(TimberHaulOrder order, WorkResult<TimberHaulPreview> result)
    {
        var plan = new TimberHaulPreview();
        result.Value = plan;
        if (order.Compartment < 1 || order.Compartment > Compartments.Count) {
            plan.Problem = "Válassz bejegyzett erdőrészletet."; yield break;
        }
        var stack = Stacks.Find(s => s.Id == order.StackId);
        if (stack == null) { plan.Problem = "Válassz meglévő sarangot."; yield break; }
        var processor = Machines.Find(m => m.Id == order.ProcessorId && m.Kind == ForestMachineKind.Harvester);
        if (processor == null) { plan.Problem = "A részlethez válassz processzort a gépparkból."; yield break; }
        var path = new WorkResult<int[]>();
        foreach (int unit in FindPathWork(null, OrderOrigin(processor), t => SourceTimber(t,order.Compartment) > 0, path, agent: processor)) yield return unit;
        if (path.Value == null) { plan.Problem = "A processzor nem ér el kitermelésre jelölt faanyagot ebben a részletben."; yield break; }
        int workTile = path.Value[^1];
        foreach (int unit in FindPathWork(null, workTile, t => t == stack.Tile, path, agent: processor)) yield return unit;
        if (path.Value == null) { plan.Problem = "A részletből nem vezet járható út a saranghoz."; yield break; }
        plan.Extraction = path.Value;
        plan.Problem = MachineOrderRejection(processor, stack, hasTimber:true);
    }

    internal IEnumerable<int> PreviewDeliveryWork(TimberHaulOrder order, WorkResult<TimberHaulPreview> result)
    {
        var plan = new TimberHaulPreview();
        result.Value = plan;
        var stack = Stacks.Find(s => s.Id == order.StackId);
        if (stack == null) { plan.Problem = "Válassz meglévő sarangot."; yield break; }
        var mill = MillAt(order.MillTile);
        if (mill == null || mill.TileId != order.MillTile) { plan.Problem = "Válassz fogadóüzemet."; yield break; }
        if (!mill.AcceptsWood) { plan.Problem = WoodRejected; yield break; }
        if (order.Carrier == FleetVehicleType.Train) {
            var railway = Railways.Find(r => r.From == stack.Tile && r.To == mill.TileId);
            if (railway == null || order.CarrierId != stack.Id) plan.Problem = "Ehhez a rakodóhoz és üzemhez nincs kisvasúti kapcsolat.";
            else plan.Delivery = railway.Tiles;
        } else if (order.Carrier == FleetVehicleType.Truck) {
            var truck = Trucks.Find(t => t.Id == order.CarrierId);
            if (truck == null) { plan.Problem = "Válassz rönkszállítót vagy kihordót."; yield break; }
            bool same = TruckOnHaul(truck, stack, mill);
            if (truck.Phase != TruckPhase.Parked && !same) { plan.Problem = "Ez a rönkszállító más fuvaron van. Válassz másikat vagy hívd haza."; yield break; }
            var journey = new WorkResult<TruckJourney>();
            int fixedDock = same && truck.Vehicle != null ? truck.Phase == TruckPhase.Working ? truck.Vehicle.Route[0] : truck.Vehicle.Route[^1] : -1;
            foreach (int unit in TruckJourneyWork(truck, stack.Tile, mill.TileId, journey, fixedDock)) yield return unit;
            plan.Delivery = journey.Value.Route;
            plan.TruckApproach = journey.Value.Approach;
            plan.PlannedLoad = journey.Value.Load;
            plan.Problem = plan.Delivery == null ? "Nincs összefüggő, engedélyezett fuvarút a rönkszállítónak a saranghoz és az üzemhez."
                : TruckOrderRejection(truck, stack, true);
        } else if (order.Carrier == FleetVehicleType.Forwarder) {
            var carrier = Machines.Find(m => m.Id == order.CarrierId && m.Kind == ForestMachineKind.Forwarder);
            if (carrier == null) { plan.Problem = "Válassz kihordót a gépparkból."; yield break; }
            var path = new WorkResult<int[]>();
            foreach (int unit in ForwarderOrderPathWork(carrier, stack.Tile, mill.TileId, path)) yield return unit;
            plan.Delivery = path.Value;
            plan.Problem = plan.Delivery == null ? "A kihordó nem jut el a saranghoz és az üzemhez. Ellenőrizd a közelítőnyomot és az utat."
                : MachineOrderRejection(carrier, stack, true);
        } else plan.Problem = "A sarangtól rönkszállító vagy kihordó viheti a fát.";
    }

    private bool TruckOnHaul(FleetTruck truck, TimberStack stack, Sawmill mill) =>
        truck.Phase is TruckPhase.ToWork or TruckPhase.Working && !truck.HomeRequested && truck.Source == stack && MillAt(truck.Destination) == mill;

    internal bool HaulInService(TimberHaulOrder order)
    {
        if (order == null) return false;
        if (order.Carrier == FleetVehicleType.Train)
            return Railways.Exists(r => StackAt(r.From)?.Id == order.StackId && r.To == order.MillTile && r.Running);
        return order.Carrier == FleetVehicleType.Truck
            ? Trucks.Exists(t => t.Id == order.CarrierId && t.Source?.Id == order.StackId && t.Destination == order.MillTile &&
                t.Phase is TruckPhase.ToWork or TruckPhase.Working)
            : Machines.Exists(m => m.Kind == ForestMachineKind.Forwarder && m.Id == order.CarrierId &&
                m.Source?.Id == order.StackId && m.Destination == order.MillTile);
    }

    internal IEnumerable<int> AssignTimberHaulWork(TimberHaulOrder order)
    {
        var checkedLeg = new WorkResult<TimberHaulPreview>();
        foreach (int unit in PreviewExtractionWork(order, checkedLeg)) yield return unit;
        if (checkedLeg.Value.Problem == null)
            foreach (int unit in PreviewDeliveryWork(order, checkedLeg)) yield return unit;
        var plan = checkedLeg.Value;
        if (plan.Problem != null) {
            Status = plan.Problem;
            LastTimberHaul = (order, false, Status); yield break;
        }
        var processor = Machines.Find(m => m.Id == order.ProcessorId);
        var stack = Stacks.Find(s => s.Id == order.StackId);
        var mill = MillAt(order.MillTile);
        if (order.Carrier == FleetVehicleType.Train) {
            Railways.Find(r => r.From == stack.Tile && r.To == mill.TileId).Running = true;
        } else if (order.Carrier == FleetVehicleType.Truck) {
            var truck = Trucks.Find(t => t.Id == order.CarrierId);
            if (!TruckOnHaul(truck,stack,mill))
                foreach (int unit in StartTruckOrderWork(truck, stack, mill.TileId, true, plan.Delivery, plan.TruckApproach)) yield return unit;
        } else {
            var carrier = Machines.Find(m => m.Id == order.CarrierId);
            if (carrier.Source != stack || MillAt(carrier.Destination) != mill || carrier.HomeRequested)
                StartForwarderOrder(carrier,stack,mill.TileId);
        }
        if (processor.SourceCompartment != order.Compartment || processor.Target != stack || processor.HomeRequested)
            StartProcessorOrder(processor,stack,true,order);
        else processor.Haul = order;
        Status = $"Fuvar kiadva · #{order.Compartment} részlet → #{stack.Id} sarang → {mill.Kind.Label()} #{mill.TileId}.";
        LastTimberHaul = (order, true, Status);
    }
}

partial class SimulationWorld
{
    internal void QueueTimberHaul(TimberHaulOrder order) => Enqueue(order);
    void IWorldCommandTarget.ExecuteTimberHaul(TimberHaulOrder order) => ExecuteCommandSynchronously(order);
}
