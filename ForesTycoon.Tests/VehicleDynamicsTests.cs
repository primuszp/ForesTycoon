using ForesTycoon;
using Xunit;

public class VehicleDynamicsTests
{
    private static readonly TruckSpec Spec = TruckSpec.Default;

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void EveryTruckAxleCarriesWeightAndTheLoadedEndSettles(int layout)
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        var tuning = GameTuning.FromOverrides(new Dictionary<string, double> { ["TruckTrailerLayout"] = layout });
        var rig = new VehicleKinematics(VehicleGeometryProfiles.Truck(tuning), default, 0);
        rig.UpdateSuspension(map, rig.Units[0], 1d / 30, 16000, 36000, null, 0);
        var wheels = rig.Suspension.ToArray();
        Assert.Equal(2 * rig.Profile.Axles.Length, wheels.Length);
        Assert.All(wheels, w => Assert.True(w.Newtons > 0));
        Assert.Equal(36000d * VehicleDynamics.Gravity, wheels.Sum(w => w.Newtons), 2);
        Assert.True(wheels[layout == 0 ? 0 : wheels.Length - 1].Offset < -.03);
        Assert.Equal(wheels, VehicleKinematics.Restore(rig.Capture()).Suspension.ToArray());
    }

    [Fact]
    public void SpringAbsorbsABumpThenSettlesWithoutFrameRateDependentDrift()
    {
        const double dt = 1d / 30;
        var wheel = VehicleDynamics.Spring(null, 0, 20000, 20000, dt);
        wheel = VehicleDynamics.Spring(wheel, .08, 20000, 20000, dt);
        Assert.InRange(wheel.Offset, -.08, -.001);
        Assert.True(wheel.Newtons > 20000);
        for (int i = 0; i < 120; i++) wheel = VehicleDynamics.Spring(wheel, .08, 20000, 20000, dt);
        Assert.Equal(0, wheel.Offset, 6);
        Assert.Equal(0, wheel.Velocity, 6);
        Assert.Equal(20000, wheel.Newtons, 2);
    }

    [Fact]
    public void LoadedTruck_ClimbsSlowerThanEmpty()
    {
        float empty = VehicleDynamics.BalanceSpeed(Spec, VehicleDynamics.Mass(Spec, 0), 0.08f, RoadSurface.Gravel, 0);
        float loaded = VehicleDynamics.BalanceSpeed(Spec, VehicleDynamics.Mass(Spec, 25), 0.08f, RoadSurface.Gravel, 0);
        Assert.True(loaded < empty * 0.7f);
        Assert.InRange(loaded, 3f, 12f);
    }

    [Fact]
    public void Climb_SlowsTruckAtFullThrottle()
    {
        float mass = VehicleDynamics.Mass(Spec, 25), speed = 20;
        for (int i = 0; i < 600; i++) speed = VehicleDynamics.Step(Spec, mass, speed, 25, 0.1f, RoadSurface.Gravel, 0, 0.1f).Speed;
        Assert.InRange(speed, 0.5f, VehicleDynamics.BalanceSpeed(Spec, mass, 0.1f, RoadSurface.Gravel, 0) + 0.2f);
    }

    [Fact]
    public void RougherSurfaceAndClimb_BurnMoreFuel()
    {
        RoadSurface smooth = RoadSurface.Asphalt, rough = RoadSurface.Dirt;
        float mass = VehicleDynamics.Mass(Spec, 25);
        float Fuel(RoadSurface s, float grade, float roughness) =>
            VehicleDynamics.Step(Spec, mass, 15, 15, grade, s, roughness, 1).Fuel;
        Assert.True(Fuel(rough, 0, 0) > Fuel(smooth, 0, 0));
        Assert.True(Fuel(smooth, 0, 0.8f) > Fuel(smooth, 0, 0));
        Assert.True(Fuel(smooth, 0.05f, 0) > Fuel(smooth, 0, 0) * 2);
    }

    [Fact]
    public void Downhill_BrakesInsteadOfRunningAway()
    {
        float mass = VehicleDynamics.Mass(Spec, 25), speed = 10;
        for (int i = 0; i < 300; i++) speed = VehicleDynamics.Step(Spec, mass, speed, 10, -0.12f, RoadSurface.Gravel, 0, 0.1f).Speed;
        Assert.InRange(speed, 9.9f, 10.01f);
    }
}
