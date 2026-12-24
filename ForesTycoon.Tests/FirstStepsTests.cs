namespace ForesTycoon.Tests;

public class FirstStepsTests
{
    private static readonly FirstStepsFacts Start = new(1, 1, 0, false, false, 0, false);

    [Fact]
    public void NothingIsDoneAtTheStart() => Assert.Equal(0, FirstSteps.Done(0, Start));

    [Fact]
    public void StepsCountInOrder()
    {
        Assert.Equal(1, FirstSteps.Done(0, Start with { ConnectedCompartments = 2 }));
        Assert.Equal(0, FirstSteps.Done(0, Start with { PlantedTiles = 3 }));          // planting before the road does not skip step 1
        Assert.Equal(2, FirstSteps.Done(1, Start with { PlantedTiles = 3 }));
        Assert.Equal(6, FirstSteps.Done(0, new FirstStepsFacts(2, 1, 3, true, true, 1.5, true)));
    }

    [Fact]
    public void DoneStepsNeverGoBack() => Assert.Equal(4, FirstSteps.Done(4, Start));

    [Fact]
    public void ThereAreSixSteps() => Assert.Equal(FirstSteps.Count, FirstSteps.Steps.Length);

    [Fact]
    public void LessThanACubicMetreIsNotYetADelivery() =>
        Assert.Equal(4, FirstSteps.Done(4, Start with { Delivered = 0.99 }));

    [Fact]
    public void TheForestYearEstateStartsWithEveryStepStillToDo()
    {
        using var world = WorldLoader.CreateStart(Scenarios.All[0].Path(), enableRendering: false);
        var facts = FirstSteps.Read(world, FirstSteps.Connected(world), saved: false);
        Assert.Equal(0, FirstSteps.Done(0, facts));
        Assert.Equal(new FirstStepsFacts(facts.ConnectedCompartments, facts.ConnectedCompartments, 0, false, false, 0, false), facts);
        // The estate has a compartment left to connect: step one can be done.
        Assert.True(facts.ConnectedCompartments < world.Logistics.Compartments.Count, $"{facts.ConnectedCompartments} of {world.Logistics.Compartments.Count} connected");
    }
}
