using OpenTK.Mathematics;

namespace ForesTycoon.Tests;

public class VehiclePresentationTests
{
    private sealed class Model : ITruckModel
    {
        public TruckGeometry Geometry => new(BodyBounds.Empty, BodyBounds.Empty, BodyBounds.Empty, Width,
            AxleMidpoint - Wheelbase * .5f, Wheelbase, Kingpin, TrailerAxle, DioramaScale.Truck(Width));
        public float Radius => 3;
        public float Width => .6f;
        public float Wheelbase => .8f;
        public float AxleMidpoint => 1;
        public float Kingpin => .6f;
        public float TrailerAxle => -1;
        public float WheelTrack => .4f;
        public float WheelRadius => .12f;
        public void Draw(Matrix4 transform, float cargoFill, float wheelAngle, float curvature = 0, float scale = 1,
            Matrix4? suspension = null, float outlineWidth = 0, float articulation = 0, float trailerPitch = 0, RigModelFrames? rigFrames = null, float logRadius = 0) { }
        public void Dispose() { }
    }

    [Fact]
    public void CollisionVolumesFollowTheDisplayedAxleAndHitchThroughABend()
    {
        using var model = VehicleRenderer.LoadModel(VehicleRenderer.ModelPath());
        var g = model.Geometry;
        var road = new VehicleRoadRoute([new(0, 0, 0), new(5, 0, 0), new(10, 0, 0), new(10, 5, 0), new(10, 10, 0)],
            [default, default, default, default, default]);
        var fleet = new VehicleSystem(null, _ => road) { TruckModel = g, Spec = GameTuning.Default.Truck };
        var truck = fleet.SpawnTransit([1, 2, 3, 4, 5]);
        Span<RigBox> boxes = stackalloc RigBox[5];
        bool turning = false;
        for (int tick = 0; tick < 600 && truck.RoutePosition < 3; tick++) {
            fleet.Update(.1);
            if (truck.RoutePosition < 1.5) continue;
            var frame = RigRenderer.TruckFrames(truck.Kinematics, model, g.RoadScale, (_, _) => 0, fleet.Spec.ModelBinding,
                (pin, length, yaw) => truck.TrailerYaw(truck.RoutePosition, pin, length, yaw));
            Assert.Equal(g.Articulated ? 2 : 1, truck.RoadBoxes(boxes));
            Check(g.Cab, boxes[0], frame.Tractor);
            if (g.Articulated) Check(g.Trailer, boxes[1], frame.Trailer);
            turning |= Math.Abs(boxes[0].Forward.Y) > .3 && Math.Abs(boxes[0].Forward.X) > .3;
        }
        Assert.True(turning);

        static void Check(BodyBounds body, RigBox box, Matrix4 frame)
        {
            var centre = Vector3.TransformPosition((body.Min + body.Max) / 2, frame);
            Assert.InRange((centre - box.Centre).Length, 0, .001f);
            Assert.InRange((frame.Row0.Xyz.Normalized() - box.Forward).Length, 0, .001f);
        }
    }

    [Fact]
    public void AHighLoadOnlyBlocksTheSpaceAboveTheBedWhileLoaded()
    {
        var dims = new Model().Geometry with {
            Cab = new(new(0, -.3f, 0), new(1, .3f, .8f)),
            Trailer = new(new(-2, -.25f, 0), new(.7f, .25f, .5f)),
            Cargo = new(new(-2, -.25f, .5f), new(.5f, .25f, 1.3f))
        };
        var fleet = new VehicleSystem(null, _ => new VehicleRoadRoute([new(0, 0, 0), new(5, 0, 0)], [default, default]))
            { TruckModel = dims, Spec = GameTuning.Default.Truck };
        var truck = fleet.SpawnTransit([1, 2]);
        fleet.Update(.1);
        Span<RigBox> boxes = stackalloc RigBox[5];
        Assert.Equal(2, truck.RoadBoxes(boxes));
        var probe = boxes[1] with { Centre = boxes[1].Centre + Vector3.UnitZ * (.7f * dims.RoadScale), Half = new(.05f) };
        Assert.False(boxes[1].Touches(probe));
        truck.Load(3);
        truck.RoadBoxes(boxes);
        Assert.True(boxes[1].Touches(probe));
    }

    [Fact]
    public void AxleAndHitchEditsDoNotResizeTheExistingTruckOrTrailerBodies()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        var profile = VehicleGeometryProfiles.Truck(GameTuning.Default);
        var model = new Model(); float legacyScale = DioramaScale.Truck(model.Width);
        var rig = new VehicleKinematics(profile, default, .3);
        var first = RigRenderer.TruckFrames(rig, model, map, legacyScale);
        var custom = GameTuning.FromOverrides(new Dictionary<string, double> {
            ["TruckWheelbase"] = 8, ["TruckTrack"] = 3, ["TruckTrailerLength"] = 12, ["TruckHitchOffset"] = -3 });
        var second = RigRenderer.TruckFrames(new(VehicleGeometryProfiles.Truck(custom), default, .3), model, map, legacyScale);
        foreach (var frame in new[] { first.Tractor, first.Trailer, second.Tractor, second.Trailer }) {
            Assert.Equal(legacyScale, frame.Row0.Xyz.Length, 5);
            Assert.Equal(legacyScale, frame.Row1.Xyz.Length, 5);
            Assert.Equal(legacyScale, frame.Row2.Xyz.Length, 5);
        }
        float configuredHitch = model.Kingpin + (-3 + 1.5f) * (model.Wheelbase / 4);
        Vector3 tractorHitch = Vector3.TransformPosition(new Vector3(configuredHitch, 0, model.WheelRadius * 2), second.Tractor);
        Vector3 trailerHitch = Vector3.TransformPosition(new Vector3(model.Kingpin, 0, model.WheelRadius * 2), second.Trailer);
        Assert.InRange((tractorHitch - trailerHitch).Length, 0, .0001f);
    }

    [Fact]
    public void ABindingEqualToTheProfilePutsEveryWheelAndHitchOnTheModelWithoutMovingThePath()
    {
        var custom = GameTuning.FromOverrides(new Dictionary<string, double> {
            ["TruckWheelbase"] = 5.5, ["TruckTrack"] = 2.4, ["TruckWheelRadius"] = .6, ["TruckHitchOffset"] = -.8, ["TruckTrailerLength"] = 9, ["TruckAxleSpacing"] = 1.5,
            ["TruckModelWheelbase"] = 5.5, ["TruckModelTrack"] = 2.4, ["TruckModelWheelRadius"] = .6, ["TruckModelHitch"] = -.8, ["TruckModelTrailerLength"] = 9 });
        var model = new Model(); const float scale = 3;
        var rig = new VehicleKinematics(VehicleGeometryProfiles.Truck(custom), default, 0);
        var frame = RigRenderer.TruckFrames(rig, model, scale, (_, _) => 0, VehicleGeometryProfiles.TruckBinding(custom));
        var wheels = frame.Visual.Wheels; var units = frame.Visual.Units;
        float rear = model.AxleMidpoint - model.Wheelbase / 2;
        int front = Array.FindIndex(rig.Profile.Axles, a => a.Steered) * 2;
        Vector3 Model(float x, float y = 0) => Vector3.TransformPosition(new Vector3(x, y, 0), frame.Tractor);
        Assert.Equal(Model(rear + model.Wheelbase).X, wheels[front].Position.X, 3);
        Assert.Equal(Model(rear + model.Wheelbase, model.WheelTrack / 2).Y, wheels[front].Position.Y, 3);
        Vector3 hitch = Vector3.TransformPosition(new Vector3(model.Kingpin, 0, model.WheelRadius * 2), frame.Tractor);
        Assert.Equal(hitch.X, frame.Visual.Hitches[0].X, 3);
        Vector3 trailerAxle = Vector3.TransformPosition(new Vector3(model.TrailerAxle, 0, 0), frame.Trailer);
        Assert.Equal(trailerAxle.X, units[1].Axle.X, 3);
        Assert.Equal(frame.Visual.Appearance.RadiusScale * .6f, model.WheelRadius * scale, 4);
        Assert.Equal(rig.Units[1], new VehicleKinematics(VehicleGeometryProfiles.Truck(custom), default, 0).Units[1]);
    }

    [Fact]
    public void TheDefaultBindingKeepsTheShippedAppearanceAndCustomBindingsAreSavedTuning()
    {
        var model = new Model(); var rig = new VehicleKinematics(VehicleGeometryProfiles.Truck(GameTuning.Default), default, .3);
        var implicitBinding = RigRenderer.TruckFrames(rig, model, 3, (_, _) => 0);
        var explicitBinding = RigRenderer.TruckFrames(rig, model, 3, (_, _) => 0, GameTuning.Default.Truck.ModelBinding);
        Assert.Equal(implicitBinding.Tractor, explicitBinding.Tractor); Assert.Equal(implicitBinding.Trailer, explicitBinding.Trailer);
        Assert.Equal(implicitBinding.Visual.Appearance, new RigAppearance(3, model.Wheelbase * 3 / 4, model.WheelTrack * 3 / 2, model.WheelRadius * 3 / .5f,
            (model.Kingpin - model.TrailerAxle) * 3 / 6, (model.Kingpin - (model.AxleMidpoint - model.Wheelbase / 2)) * 3 + 1.5f * (model.Wheelbase * 3 / 4)));
        var tuned = GameTuning.FromOverrides(new Dictionary<string, double> { ["ForwarderModelFrontLength"] = 2.6 });
        Assert.Equal(2.6, VehicleGeometryProfiles.MachineBinding(tuned, ForestMachineKind.Forwarder).FrontLength);
        Assert.Equal(2.2, GameTuning.Default[Tune.ForwarderModelFrontLength], 9);
    }

    [Fact]
    public void TheRepositoryTruckSurveyFindsItsAxlesWithoutAGraphicsContext()
    {
        var survey = VehicleModelSurvey.Truck(Path.Combine(AppContext.BaseDirectory, "Assets", "Vehicles", "log-truck.glb"));
        Assert.False(survey.Jointed);
        Assert.Equal(2, survey.Axles(0).Length);
        Assert.Equal(survey.Wheels.Max(w => w.X), survey.Axles(0)[0]);
        Assert.InRange(survey.Track(0), .5, 1.2);
    }

    [Fact]
    public void TheAutomaticTruckSurveyUsesTheRenderersSelectedModel()
    {
        string path = VehicleRenderer.ModelPath(); var survey = VehicleModelSurvey.Truck();
        Assert.Equal(Path.GetFileName(path), survey.File); Assert.NotEmpty(survey.Wheels);
        if (path.EndsWith("-textured.glb", StringComparison.Ordinal)) {
            Assert.True(survey.Licensed); Assert.True(survey.Jointed); Assert.NotNull(survey.Joint);
            Assert.NotEmpty(survey.Axles(0)); Assert.NotEmpty(survey.Axles(1));
        } else {
            Assert.False(survey.Licensed); Assert.False(survey.Jointed); Assert.Null(survey.Joint);
            Assert.Equal(2, survey.Axles(0).Length);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void TractorAndTrailerStaySupportedAcrossACrestAndASagWithoutStretching(int terrain)
    {
        var model = new Model(); const float scale = 3;
        float Height(float x, float y) => (terrain == 0 ? Math.Max(0, x * .3f) : terrain == 1 ? 2 - Math.Abs(x) * .3f : Math.Abs(x) * .3f) + y * .12f;
        var rig = new VehicleKinematics(VehicleGeometryProfiles.Truck(GameTuning.Default), default, 0);
        var frame = RigRenderer.TruckFrames(rig, model, scale, Height);
        Vector3 Coupler(Matrix4 transform) => Vector3.TransformPosition(new Vector3(model.Kingpin, 0, model.WheelRadius * 2), transform);
        Assert.InRange((Coupler(frame.Tractor) - Coupler(frame.Trailer)).Length, 0, .0001f);
        var rear = Vector3.TransformPosition(new Vector3(model.TrailerAxle, 0, model.WheelRadius), frame.Trailer);
        float wheelRadius = model.WheelRadius * scale;
        Assert.InRange(Math.Abs(rear.Z - Height(rear.X, rear.Y) - wheelRadius - .025f), 0, .002f);
        Assert.InRange(Math.Abs(frame.Tractor.Row0.Z - frame.Trailer.Row0.Z), .1f, 3);
        Assert.Equal(scale, frame.Tractor.Row0.Xyz.Length, 5); Assert.Equal(scale, frame.Trailer.Row0.Xyz.Length, 5);
        var frontRear = Vector3.TransformPosition(new Vector3(model.AxleMidpoint - model.Wheelbase / 2, 0, model.WheelRadius), frame.Tractor);
        Assert.InRange(Math.Abs(frontRear.Z - Height(frontRear.X, frontRear.Y) - wheelRadius - .025f), 0, .002f);
    }

    [Fact]
    public void TyreCentreFollowsTheNormalOfACamberedGrade()
    {
        static float Height(float x, float y) => .32f * x - .12f * y;
        var wheel = new RigWheelPose("truck.front", true, new(3, 5), .7, 0);
        const float radius = .2f;
        var hub = RigVisualPose.WheelContact(wheel, radius, Height(3, 5), Height);
        var normal = new Vector3(-.32f, .12f, 1).Normalized();
        Assert.InRange((hub.Row2.Xyz - normal).Length, 0, .00001f);
        Assert.Equal(radius, Vector3.Dot(hub.Row3.Xyz, normal), 5);
    }

    [Fact]
    public void LoadingCompressesTheRearSpringsWithoutMovingTheTyresOrOpeningTheHinge()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        var rig = new VehicleKinematics(VehicleGeometryProfiles.Machine(GameTuning.Default, ForestMachineKind.Forwarder), default, 0);
        const double dt = 1d / 30;
        void Step(double mass) => rig.UpdateSuspension(map, rig.Units[0], dt, 16000, mass, null, 0);
        var joint = new Vector3(-2.2f, 0, .8f);
        RigVisualPose Pose() => new(rig, new(1, 1, 1, 1));
        Step(16000);
        var empty = Pose();
        var (_, rest) = empty.MachineFrames(rig.Profile, joint, (_, _) => 0);
        var first = rig.CapturePresentation();
        for (int i = 0; i < 180; i++) Step(27200);
        var full = Pose();
        var (cab, bunk) = full.MachineFrames(rig.Profile, joint, (_, _) => 0);
        Assert.Equal(empty.WheelFrames, full.WheelFrames);
        Assert.True((Vector3.TransformPosition(joint, cab) - Vector3.TransformPosition(joint, bunk)).Length < 1e-5);
        var seat = new Vector3(-7, 0, 0);
        Assert.InRange(Vector3.TransformPosition(seat, rest).Z - Vector3.TransformPosition(seat, bunk).Z, .08f, .15f);
        var springs = rig.Suspension.ToArray();
        Assert.Equal(27200 * VehicleDynamics.Gravity, springs.Sum(s => s.Newtons), 1);
        Assert.True(springs[^1].Newtons > springs[0].Newtons);
        Assert.Equal(0, first.Suspension[^1].Offset, 6);
        Assert.Equal(springs[^1].Offset / 2, rig.Interpolated(first, .5).Suspension[^1].Offset, 6);
        Assert.Throws<ArgumentException>(() => VehicleKinematics.Restore(first with { Suspension = [] }));
    }

    [Fact]
    public void OneWheelClimbsARootWhileTheRearBogieStaysOnTheGroundAndTheHingeStaysClosed()
    {
        var rig = new VehicleKinematics(VehicleGeometryProfiles.Machine(GameTuning.Default, ForestMachineKind.Forwarder), default, 0);
        rig.Advance(1, .32, 1);
        var pose = new RigVisualPose(rig, new(1, 1, 1, 1));
        var root = pose.Wheels[0].Position;
        float Height(float x, float y) => (new PlanPoint(x, y) - root).Length < .55 ? .18f : 0;
        var pivot = new Vector3(-2.2f, 0, .8f);
        var (front, rear) = pose.MachineFrames(rig.Profile, pivot, Height);
        Assert.Equal(8, pose.Wheels.Length);
        for (int i = 0; i < pose.Wheels.Length; i++) {
            var hub = pose.WheelFrames[i].Row3.Xyz;
            Assert.Equal((float)rig.Profile.Axles[i / 2].Radius + (i == 0 ? .18f : 0), hub.Z, 5);
        }
        Assert.True(front.Row1.Z > 0);
        Assert.Equal(0, rear.Row1.Z, 5);
        Assert.True((Vector3.TransformPosition(pivot, front) - Vector3.TransformPosition(pivot, rear)).Length < 1e-5);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void EveryTyreIsTangentToTheSameBankedSlopeAsTheGround(int kind)
    {
        var rig = new VehicleKinematics(VehicleGeometryProfiles.Machine(GameTuning.Default, (ForestMachineKind)kind), default, .3);
        rig.Advance(-2, -.3, 1);
        var pose = new RigVisualPose(rig, new(.42f, .42f, .42f, .42f));
        var normal = new Vector3(-.2f, .12f, 1).Normalized();
        pose.MachineFrames(rig.Profile, Vector3.Zero, (x, y) => .2f * x - .12f * y);
        for (int i = 0; i < pose.WheelFrames.Length; i++) {
            var frame = pose.WheelFrames[i];
            Assert.InRange((frame.Row2.Xyz - normal).Length, 0, 1e-5f);
            Assert.Equal((float)rig.Profile.Axles[i / 2].Radius * .42f, Vector3.Dot(frame.Row3.Xyz, normal), 5);
        }
    }

    [Theory]
    [InlineData(2.5f, 5)]
    [InlineData(3, 5)]
    [InlineData(2.5f, 7)]
    public void TrailRutsHaveExactlyTheDisplayedWheelTrack(float trackMetres, float tileWidth)
    {
        var profile = VehicleGeometryProfiles.Machine(GameTuning.Default, ForestMachineKind.Forwarder);
        var axles = profile.Axles.Select(a => a with { Track = trackMetres }).ToArray();
        var rig = new VehicleKinematics(profile with { Axles = axles }, default, .4);
        var appearance = new RigAppearance(.42f, .42f, .42f, .42f);
        var pose = new RigVisualPose(rig, appearance);
        double wheelSpacing = (pose.Wheels[0].Position - pose.Wheels[1].Position).Length;
        float rutSpacing = Terrain.RutGaugeFraction(trackMetres * appearance.TrackScale, tileWidth) * 2 * tileWidth;
        Assert.Equal(wheelSpacing, rutSpacing, 5);
    }
}
