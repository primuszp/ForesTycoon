using ForesTycoon.Rules;
namespace ForesTycoon.Tests;

public sealed class MachineModelBindingTests
{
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
}
