namespace ForesTycoon.Tests;

public partial class FleetTests
{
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
