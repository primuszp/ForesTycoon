namespace ForesTycoon.Tests;

public sealed class PreviewSyncTests
{
    [Fact]
    public void NothingIsAppliedAtFirst()
    {
        var sync = new PreviewSync();
        Assert.Equal(PreviewNeed.Apply, sync.Need(false, true, true, 1, () => "a"));
        Assert.True(sync.Due(1, () => "a"));
    }

    [Fact]
    public void AppliedContentStaysCurrentWhenOnlyTheVersionMoves()
    {
        var sync = new PreviewSync(); sync.Applied(1, "a");
        Assert.Equal(PreviewNeed.None, sync.Need(false, true, true, 2, () => "a"));
        Assert.False(sync.Due(2, () => "a"));
    }

    [Fact]
    public void ReturningToTheAppliedContentIsCurrent()
    {
        var sync = new PreviewSync(); sync.Applied(1, "a");
        Assert.True(sync.Due(2, () => "b"));
        Assert.Equal(PreviewNeed.None, sync.Need(false, true, true, 3, () => "a"));
    }

    [Fact]
    public void ARejectedRevisionIsNotDueUntilItChanges()
    {
        var sync = new PreviewSync(); sync.Rejected(1, "b", "hiba");
        Assert.False(sync.Due(1, () => "b"));
        Assert.Equal(PreviewNeed.Failed, sync.Need(false, true, true, 1, () => "b"));
        Assert.Equal("hiba", sync.Error);
        Assert.True(sync.Due(2, () => "c"));
        sync.Applied(2, "c"); Assert.Null(sync.Error);
    }

    [Fact]
    public void TheLatestOutcomeWinsForTheSameRevision()
    {
        var sync = new PreviewSync(); sync.Applied(1, "a"); sync.Rejected(2, "a", "hiba");
        Assert.Equal(PreviewNeed.Failed, sync.Need(false, true, true, 2, () => "a"));
        Assert.False(sync.Due(2, () => "a"));
    }

    [Fact]
    public void BuildingAndAStaleMapComeFirst()
    {
        var sync = new PreviewSync(); sync.Applied(1, "a");
        Assert.Equal(PreviewNeed.Building, sync.Need(true, false, true, 1, () => "a"));
        Assert.Equal(PreviewNeed.Rebuild, sync.Need(false, false, true, 1, () => "a"));
    }

    [Fact]
    public void AFailureStaysVisibleWhileTheMouseIsDown()
    {
        var sync = new PreviewSync(); sync.Rejected(1, "b", "hiba");
        Assert.Equal(PreviewNeed.Failed, sync.Need(false, true, false, 1, () => throw new InvalidOperationException("hashed")));
    }

    [Fact]
    public void AFailureShowsEvenOnAStaleMap()
    {
        var sync = new PreviewSync(); sync.Rejected(1, "b", "hiba");
        Assert.Equal(PreviewNeed.Failed, sync.Need(false, false, true, 1, () => "b"));
    }

    [Fact]
    public void WhileEditingTheStateIsReadWithoutHashing()
    {
        int calls = 0; var sync = new PreviewSync(); sync.Applied(1, "a");
        Assert.Equal(PreviewNeed.Apply, sync.Need(false, true, false, 2, () => { calls++; return "a"; }));
        Assert.Equal(0, calls);
        Assert.Equal(PreviewNeed.None, sync.Need(false, true, false, 1, () => { calls++; return "a"; }));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void TheRevisionIsHashedOncePerVersion()
    {
        int calls = 0; Func<string> revision = () => { calls++; return "x"; };
        var sync = new PreviewSync();
        sync.Need(false, true, true, 5, revision); sync.Due(5, revision); sync.Need(false, true, true, 5, revision);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void ResetForgetsWhatWasApplied()
    {
        var sync = new PreviewSync(); sync.Applied(1, "a"); sync.Reset();
        Assert.True(sync.Due(1, () => "a"));
    }

    [Fact]
    public void TheBannerSpeaksOnlyWhenThereIsSomethingToDo()
    {
        Assert.Null(PreviewSync.Banner(PreviewNeed.None, null));
        Assert.Null(PreviewSync.Banner(PreviewNeed.Apply, null));
        Assert.Equal(("A tesztvilág épül…", (string?)null), PreviewSync.Banner(PreviewNeed.Building, null));
        Assert.Equal(("A tesztvilág régebbi a pályánál. A festéshez és a pálya módosításainak kipróbálásához építsd újra.", "Újraépítés"),
            PreviewSync.Banner(PreviewNeed.Rebuild, null));
        Assert.Equal(("A tesztvilág nem vette át a módosítást: Ismeretlen mező: x", "Ugrás oda"),
            PreviewSync.Banner(PreviewNeed.Failed, "Ismeretlen mező: x"));
    }
}
