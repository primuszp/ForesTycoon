using ForesTycoon.Editor;
using ForesTycoon.Rules;

namespace ForesTycoon.Tests;

public sealed class MotionModelTests
{
    [Fact]
    public void MissingTruckPartsFallBackToACompleteRigAndIdentifyTheMissingFile()
    {
        var project = RuleProject.CreateDefault();
        project.Presentation.SceneModels[SceneModels.TruckCab] = new() { File = "Assets/Models/truck_004.glb" };
        var profile = new PresentationProfile(project.Presentation);
        var text = VehicleGeometryView.MotionModel(MotionTrial.Truck, TrialMotion.Curve, profile);
        Assert.Contains("truck_004.glb", text);
        Assert.Contains(Path.GetFileName(VehicleRenderer.ModelPath()), text);
    }

    [Fact]
    public void TheTrialReportsTheSelectedModelAndTheFallbackForAMissingBinding()
    {
        var project = RuleProject.CreateDefault();
        project.Presentation.SceneModels[SceneModels.ForesterCar] = new() { File = "Assets/Models/unavailable-car.glb" };
        var profile = new PresentationProfile(project.Presentation);
        var car = VehicleGeometryView.MotionModel(MotionTrial.Car, TrialMotion.Curve, profile);
        Assert.Contains("unavailable-car.glb", car);
        Assert.Contains("forester-car.glb", car);
        TruckParts.From(profile).Load(out string parts);
        Assert.Contains(parts == "" ? Path.GetFileName(VehicleRenderer.ModelPath()) : parts, VehicleGeometryView.MotionModel(MotionTrial.Truck, TrialMotion.Curve, profile));
        Assert.Contains("fire-truck.glb", VehicleGeometryView.MotionModel(MotionTrial.FireEngine, TrialMotion.Curve, profile));
        for (int kind = MotionTrial.Truck; kind <= MotionTrial.Tipper; kind++)
            Assert.Contains(".glb", VehicleGeometryView.MotionModel(kind, TrialMotion.Curve, profile));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 4)]
    [InlineData(2, 1)]
    [InlineData(2, 4)]
    [InlineData(3, 1)]
    [InlineData(3, 4)]
    [InlineData(4, 1)]
    [InlineData(4, 4)]
    public void LibraryCabAndTrailerMoveTogetherAndRewind(int cab, int trailer)
    {
        const string folder = "Assets/Licensed/";
        if (!File.Exists(ContentFiles.Find(folder + "truck_001.glb"))) return;
        var project = RuleProject.CreateDefault();
        var bindings = project.Presentation.SceneModels;
        bindings[SceneModels.TruckCab] = new() { File = folder + $"truck_{cab:000}.glb" };
        bindings[SceneModels.TruckTrailer] = new() { File = folder + $"truck_trailer_{trailer:000}.glb" };
        var parts = TruckParts.From(new PresentationProfile(project.Presentation));
        var survey = VehicleModelSurvey.Truck(parts);
        Assert.True(survey.Jointed, survey.File);
        Assert.DoesNotContain("helyettesítés", survey.File);
        Assert.Equal(6, survey.Wheels.Count(w => w.Unit == 0));
        Assert.Equal(6, survey.Wheels.Count(w => w.Unit == 1));
        using var rules = new MotionRules(project);
        using var trial = new MotionTrial(MotionTrial.Truck, TrialMotion.Curve, rules);
        Assert.Equal(parts, TruckParts.From(trial.World.Presentation));
        var shape = rules.TruckModel;
        Assert.True(shape.Articulated);
        Assert.True(shape.Cargo.Max.X > shape.Cargo.Min.X);
        Assert.True(shape.Cargo.Min.Z > 2 * shape.WheelRadius, $"Cargo base {shape.Cargo.Min.Z}, wheel radius {shape.WheelRadius}");
        Assert.Equal(shape, trial.World.Logistics.Trucks[0].Vehicle.BodyGeometry);
        Assert.Empty(trial.Warnings);
        trial.Seek(trial.Duration / 2);
        var pose = trial.Rig.Units.ToArray();
        Assert.Equal(2, pose.Length);
        Assert.All(trial.Rig.Wheels(), wheel => Assert.True(double.IsFinite(wheel.Roll) && Math.Abs(wheel.Roll) > 1e-6));
        trial.Seek(0);
        trial.Seek(trial.Duration / 2);
        Assert.Equal(pose, trial.Rig.Units.ToArray());
    }

    [Fact]
    public void MissingJointsAndSharedBonesAreNamed()
    {
        var project = RuleProject.CreateDefault();
        project.Presentation.MachineModels["forwarder"] = new() {
            File = "Assets/Models/fire-truck.glb", Bones = new() { ["knee_1"] = "knee_2" }
        };
        var binding = project.Presentation.MachineModels["forwarder"];
        var result = VehicleGeometryView.BoneIssues("forwarder", binding, ["knee_2", "knee_3"]);
        Assert.Contains("trailer", result);
        Assert.Contains("knee_2", result);
        Assert.DoesNotContain("knee_3", result);
    }

    [Fact]
    public void TheDisplayedTruckSetsTheEnvelopeInTheTrialAndOnRewind()
    {
        using var display = VehicleRenderer.LoadModel(TruckParts.From(PresentationProfile.Default));
        using var rules = new MotionRules(RuleProject.CreateDefault());
        using var trial = new MotionTrial(MotionTrial.Truck, TrialMotion.Following, rules);
        Assert.Equal(display.Geometry, trial.Driver.BodyGeometry);
        trial.Seek(trial.Duration / 2);
        trial.Seek(0);
        Assert.Equal(display.Geometry, trial.Other.BodyGeometry);
    }

    [Fact]
    public void TheTurnTrialExposesTheAccelerationThatSetsItsCurveSpeed()
    {
        Assert.Contains(Tune.LateralAcceleration, VehicleGeometryView.MotionNumbers(MotionTrial.Truck, TrialMotion.Curve));
    }
}
