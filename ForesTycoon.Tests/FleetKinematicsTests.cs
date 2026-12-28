namespace ForesTycoon.Tests;

public partial class FleetTests
{
    [Fact]
    public void ReversingWaitsForTheOppositeLaneToClear()
    {
        var s = Build();
        s.Vehicles.Spec = s.Logistics.Tuning.Truck;
        var truck = s.Logistics.Trucks.Single();
        var source = s.Logistics.StackAt(RoadStack);
        source.Add(3, 300);
        Assert.True(s.Logistics.AssignTruck(truck, source, Mill));
        for (int i = 0; i < 9000 && !truck.Parking; i++) Run(s, 1d / 30);
        Assert.True(truck.Parking);
        var passing = s.Vehicles.SpawnTransit([82, 98, 114, 130, 146]);
        Run(s, .1);
        passing.Broken = true;
        Run(s, 18);
        Assert.True(truck.Parking);
        Assert.Equal(passing.Id, truck.Vehicle.BlockingVehicle);
        passing.Broken = false;
        Run(s, 35);
        Assert.Equal(TruckPhase.Parked, truck.Phase);
    }

    [Fact]
    public void DepotSpeedFallsToZeroAtTheGearChangeAndAtRest()
    {
        var move = new DepotMove(1, 0, true, 0);
        Assert.Equal(0, move.Speed);
        Assert.True((move with { Progress = .15 }).Speed > 0);
        Assert.Equal(0, (move with { Progress = DepotMove.Stop }).Speed);
        Assert.Equal(0, (move with { Progress = DepotMove.Reverse }).Speed);
        Assert.True((move with { Progress = .6 }).Speed > 0);
        Assert.Equal(0, (move with { Progress = 1 }).Speed);
    }

    [Fact]
    public void ALongApproachAllowsTimeForBothGearsAndKeepsTheStop()
    {
        var move = new DepotMove(1, 0, true, 0);
        const double pull = 52, reverse = 42;
        double Step(double time) => move.Advance(time, pull, reverse);
        Assert.InRange(Step(5), 0.01, DepotMove.Stop - .01);
        double halfway = Step(14);
        Assert.InRange(halfway, DepotMove.Stop, DepotMove.Reverse);
        double later = Step(23);
        Assert.InRange(later, DepotMove.Reverse, .95);
        move = move with { Progress = halfway };
        Assert.Equal(later, Step(9), 8);
        Assert.True(Step(30) >= 1);
    }

    [Fact]
    public void TruckTakesTimeToLeaveAndReverseIntoItsOwnBay()
    {
        var s = Build();
        var truck = s.Logistics.Trucks.Single();
        var source = s.Logistics.StackAt(RoadStack);
        source.Add(3, 300);
        Assert.True(s.Logistics.AssignTruck(truck, source, Mill));
        Run(s, 1);
        Assert.True(truck.Vehicle.AtDepotGate);
        for (int i = 0; i < 9000 && !(truck.Phase == TruckPhase.ToHome && truck.Vehicle.TransitArrived); i++)
            Run(s, 1d / 30);
        Assert.Equal(TruckPhase.ToHome, truck.Phase);
        Run(s, 1);
        Assert.Equal(TruckPhase.ToHome, truck.Phase);
        Assert.True(truck.Parking);
        var saved = s.Logistics.Capture();
        var copy = Build();
        copy.Logistics.Restore(saved);
        Assert.Equal(truck.Home.Move, copy.Logistics.Depots.Single().Move);
        Run(s, 25);
        Assert.Equal(TruckPhase.Parked, truck.Phase);
        Assert.Equal(3, s.Logistics.Mills.Single().Received, 3);
    }

    [Fact]
    public void DepotReservesIndividualBaysEvenWhenTheFirstVehicleLeaves()
    {
        var fleet = Build().Logistics;
        var home = fleet.Depots.Single();
        foreach (var type in new[] { FleetVehicleType.Processor, FleetVehicleType.Forwarder, FleetVehicleType.Skidder,
            FleetVehicleType.Truck, FleetVehicleType.Truck }) fleet.AddFleetVehicle(home, type);
        // An older save can hold more vehicles than places: the rest dispatch from the hall.
        Assert.Equal(new[] { 0, 1, 2, 3, -1 }, fleet.Machines.Select(m => fleet.ParkingBay(m)));
        Assert.All(fleet.Trucks, t => Assert.Equal(-1, fleet.ParkingBay(t)));
        fleet.Machines.RemoveRange(2, 3);
        fleet.Trucks[0].Phase = TruckPhase.ToWork;
        Assert.Equal(new[] { 3, 2, -1 }, fleet.Trucks.Select(t => fleet.ParkingBay(t)));
        fleet.Trucks[2].Home = new();
        Assert.Equal(3, fleet.ParkingBay(fleet.Trucks[2]));
    }

    [Fact]
    public void ANewDepotDepartureDiscardsPresentationOfThePreviousMechanicalProfile()
    {
        var scene = Build(); var machine = Processor(scene);
        var profile = VehicleGeometryProfiles.Machine(GameTuning.Default, machine.Kind);
        machine.SteeringDriver = new(new VehicleKinematics(profile, default, 0));
        machine.Presentation.Publish(new(machine.Kinematics.CapturePresentation(), true));
        Assert.True(scene.Logistics.AssignProcessor(machine, scene.Logistics.StackAt(ForestStack)));
        Assert.Null(machine.SteeringDriver); Assert.Null(machine.Presentation.Current); Assert.Null(machine.Presentation.Previous);
    }

    [Fact]
    public void ConfiguredTruckAndPassiveTrailerCompleteTheTimberCycleAndReturnWithoutLosingWood()
    {
        var s = Build(); s.Vehicles.Spec = GameTuning.Default.Truck;
        var truck = s.Logistics.Trucks[0]; var source = s.Logistics.StackAt(RoadStack);
        source.Add(3, 300);
        Assert.True(s.Logistics.AssignTruck(truck, source, Mill));
        for (int i = 0; i < 9000 && truck.Phase != TruckPhase.Parked; i++) Run(s, 1d / 30);
        Assert.Equal(3, s.Logistics.Mills[0].Received, 3);
        Assert.Equal(300, s.Logistics.Income, 3);
        Assert.Equal(TruckPhase.Parked, truck.Phase); Assert.Equal(0, source.Volume);
        Assert.Empty(s.Vehicles.Vehicles);
    }
}
