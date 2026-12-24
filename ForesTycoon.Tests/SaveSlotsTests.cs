namespace ForesTycoon.Tests;

public class SaveSlotsTests
{
    // Saving before a load must not replace the very file about to be loaded.
    [Fact]
    public void TheSaveAboutToBeLoadedIsNotOverwritten()
    {
        string folder = Path.Combine(Path.GetTempPath(), "saves");
        Assert.False(SaveSlots.MayOverwrite(folder, SaveKind.Quick, SaveSlots.File(folder, SaveKind.Quick)));
        Assert.False(SaveSlots.MayOverwrite(folder, SaveKind.Slot2, Path.Combine(folder, "SAVE-2.JSON")));
        Assert.True(SaveSlots.MayOverwrite(folder, SaveKind.Slot1, SaveSlots.File(folder, SaveKind.Quick)));
        Assert.True(SaveSlots.MayOverwrite(folder, SaveKind.Slot1, null));
    }

    private static string Folder() => Directory.CreateTempSubdirectory("ft-saves").FullName;

    [Fact]
    public void TheQuickSaveKeepsItsName() => Assert.EndsWith("quicksave.json", SaveSlots.File("x", SaveKind.Quick));

    [Fact]
    public void TheListShowsExistingSavesNewestFirst()
    {
        string folder = Folder();
        File.WriteAllText(SaveSlots.File(folder, SaveKind.Slot2), "{}");
        File.SetLastWriteTimeUtc(SaveSlots.File(folder, SaveKind.Slot2), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.WriteAllText(SaveSlots.File(folder, SaveKind.Auto), "{}");
        File.SetLastWriteTimeUtc(SaveSlots.File(folder, SaveKind.Auto), new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(new[] { SaveKind.Auto, SaveKind.Slot2 }, SaveSlots.List(folder).Select(entry => entry.Kind));
        Assert.Equal(SaveKind.Auto, SaveSlots.Latest(folder).Kind);
    }

    [Fact]
    public void AnEmptyFolderHasNothingToContinue() => Assert.Null(SaveSlots.Latest(Folder()));

    [Fact]
    public void ADamagedSessionFileStillListsTheSave()
    {
        string folder = Folder(), save = SaveSlots.File(folder, SaveKind.Slot1);
        File.WriteAllText(save, "{}"); File.WriteAllText(save + ".session.json", "{ not json");
        var entry = Assert.Single(SaveSlots.List(folder));
        Assert.True(entry.Session.FreePlay);
        Assert.Null(entry.Session.Scene);
    }
}

public class EstateSessionTests
{
    [Fact]
    public void AMissingSessionFileMeansFreePlay() =>
        Assert.True(EstateSession.Read(Path.Combine(Directory.CreateTempSubdirectory("ft-session").FullName, "none.json")).FreePlay);

    [Fact]
    public void ASessionTravelsBesideItsSave()
    {
        string save = Path.Combine(Directory.CreateTempSubdirectory("ft-session").FullName, "save-1.json");
        var written = new EstateSession("erdoev", "Első birtok", 3, 9, -1250.5, new DateTime(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc), FreePlay: false, Warned: true, FirstStepsDone: 4);
        written.Write(save);
        Assert.Equal(written, EstateSession.Read(save));
    }
}
