using ForesTycoon.Rules;
namespace ForesTycoon.Tests;

public sealed class MachineModelBindingTests
{
    /// <summary>The skidder drawn as the bought tractor with the forwarder's crane, as a project may bind it.</summary>
    internal static readonly PresentationProfile Tractor = new(new PresentationBindings { MachineModels = MachineModels.Defaults().ToDictionary(p => p.Key,
        p => p.Key == "skidder" ? new MachineModelBinding { File = "Assets/Licensed/skidder.glb" } : p.Value) });

    [Fact]
    public void TheLibrarySkidderUsesItsTractorAndItsTwoDifferentTyreSizes()
    {
        if (!File.Exists(ContentFiles.Find("Assets/Licensed/tractor_001.glb"))) return;
        var model = MachineModelFile.Load(MachineModelFile.Skidder, Tractor);
        Assert.NotNull(model);
        var pose = model.CreatePose();
        pose.Evaluate(null, 0);
        var profile = VehicleGeometryProfiles.Machine(GameTuning.Default, ForestMachineKind.Forwarder, true);
        foreach (var axle in profile.Axles.Where(a => a.Unit == 0)) {
            var hub = pose.World[Array.FindIndex(model.Nodes, node => node.Name == (axle.X > 0 ? "wheel_front.L" : "wheel_back.L"))].Row3;
            Assert.InRange(Math.Abs(axle.X - hub.X), 0, .01);
            Assert.InRange(Math.Abs(axle.Radius - hub.Y), 0, .01);
            Assert.InRange(Math.Abs(.5 * axle.Track + hub.Z), 0, .01);
            Assert.Equal(axle.X > 0, axle.Steered);
        }
    }

    [Fact]
    public void TheUsualSkidderIsTheOwnTimberjackWithEveryPartItsMotionNeeds()
    {
        var names = MachineModelFile.Bones(PresentationProfile.Default.MachineModels["skidder"].File);
        foreach (string part in new[] { "body", "rear", "winch_drum", "cable_pivot", "cable", "hook", "blade", "wheel_fl", "wheel_fr", "wheel_rl", "wheel_rr",
            "steer_cyl_l_barrel", "steer_cyl_l_rod", "steer_cyl_r_barrel", "steer_cyl_r_rod", "blade_cyl_l_barrel", "blade_cyl_r_rod" }) Assert.Contains(part, names);
        Assert.DoesNotContain("grapple", names);
    }

    [Fact]
    public void BonesPairByNameThenByOtherSpellingAndAChosenBoneWins()
    {
        var bones = new[] { "body", "trailer", "knee_1", "knee_2", "knee_3", "knee_4", "rotator", "claw.L", "claw.R" };
        var automatic = MachineModels.Pair("forwarder", new() { File = "Assets/x.glb" }, bones);
        Assert.Equal(new[] { 1, 2, 3, 4, 5, -1, 7, 8 }, automatic);
        var chosen = MachineModels.Pair("forwarder", new() { File = "Assets/x.glb", Bones = new() { ["knee_5"] = "rotator" } }, bones);
        Assert.Equal(6, chosen[5]);
    }

    [Fact]
    public void BindingSurvivesSavingAndRejectsNonsense()
    {
        var project = RuleProject.CreateDefault();
        project.Presentation.MachineModels["forwarder"] = new() { File = "Assets/Models/masik.glb", Bones = new() { ["knee_1"] = "oszlop" } };
        var copy = RuleProject.FromJson(project.ToJson());
        Assert.Equal("oszlop", copy.Presentation.MachineModels["forwarder"].Bones["knee_1"]);
        Assert.NotEqual(PresentationProfile.Default.ModelRevision, new PresentationProfile(copy.Presentation).ModelRevision);
        copy.Presentation.MachineModels["forwarder"].Bones["knee_2"] = "oszlop";
        Assert.Throws<InvalidDataException>(copy.Presentation.Validate);
    }

    [Fact]
    public void ABuildingRoleSurvivesSavingAndOlderProjectsHaveNone()
    {
        var project = RuleProject.CreateDefault();
        Assert.Empty(project.Presentation.SceneModels);
        project.Presentation.SceneModels[SceneModels.Office] = new() { File = "Library/models/glb/cabin_001.glb", Turn = 90, Scale = 1.5 };
        var copy = RuleProject.FromJson(project.ToJson());
        Assert.Equal(project.Presentation.SceneModels[SceneModels.Office], new PresentationProfile(copy.Presentation).SceneModels[SceneModels.Office]);
        Assert.NotEqual(PresentationProfile.Default.Revision, new PresentationProfile(copy.Presentation).Revision);
        var old = System.Text.Json.Nodes.JsonNode.Parse(project.ToJson())!;
        Assert.True(old["presentation"]!.AsObject().Remove("sceneModels"));
        Assert.Empty(RuleProject.FromJson(old.ToJsonString()).Presentation.SceneModels);
    }

    [Theory]
    [InlineData("castle", "a.glb", 0, 1)]
    [InlineData("office", "../a.glb", 0, 1)]
    [InlineData("office", "a.glb", double.NaN, 1)]
    [InlineData("office", "a.glb", 0, 0)]
    [InlineData("office", "a.glb", 0, double.NaN)]
    public void ABrokenBuildingRoleIsRefused(string role, string file, double turn, double scale) =>
        Assert.Throws<InvalidDataException>(new PresentationBindings { SceneModels = new() { [role] = new() { File = file, Turn = turn, Scale = scale } } }.Validate);

    [Theory]
    [InlineData(0, 1)]      // 10 deep in a place 10 deep
    [InlineData(90, 2)]     // lying along the place, 20 wide
    public void ABoundModelStaysInsideItsPlace(float degrees, float fit) =>
        Assert.Equal(fit, BoundSceneModels.Fit(new(5, 10, 3), new(20, 10), OpenTK.Mathematics.MathHelper.DegreesToRadians(degrees)), 3);
}
