namespace ForesTycoon.Tests;

public class FirstStepsTests
{
    private static readonly FirstStepsFacts Start = new(1, 1, 0, false, false, 0, false);

    private static int Done(int seenBefore, FirstStepsFacts facts) => FirstSteps.Done(FirstSteps.Seen(seenBefore, facts));

    [Fact]
    public void NothingIsDoneAtTheStart() => Assert.Equal(0, Done(0, Start));

    [Fact]
    public void StepsCountInOrder()
    {
        Assert.Equal(1, Done(0, Start with { ConnectedCompartments = 2 }));
        Assert.Equal(0, Done(0, Start with { PlantedTiles = 3 }));          // planting before the road does not skip step 1
        Assert.Equal(6, Done(0, new FirstStepsFacts(2, 1, 3, true, true, 1.5, true)));
    }

    [Fact]
    public void ThereAreSixSteps() => Assert.Equal(FirstSteps.Count, FirstSteps.Steps.Length);

    [Fact]
    public void LessThanACubicMetreIsNotYetADelivery() =>
        Assert.Equal(4, Done(0b1111, Start with { Delivered = 0.99 }));

    // The facts are passing states: planted hectares reset on March 1, a thinning site lasts until the work is done.
    [Fact]
    public void AStepDoneOutOfOrderCountsOnceTheEarlierOnesAreDone()
    {
        int seen = FirstSteps.Seen(0, Start with { ThinningApproved = true });
        Assert.Equal(0, FirstSteps.Done(seen));
        seen = FirstSteps.Seen(seen, Start with { ConnectedCompartments = 2 });   // the thinning site is gone by now
        seen = FirstSteps.Seen(seen, Start with { PlantedTiles = 1 });
        Assert.Equal(3, FirstSteps.Done(seen));
    }

    [Fact]
    public void WhatWasSeenIsNeverLost() => Assert.Equal(4, Done(0b1111, Start));

    [Fact]
    public void DeliveredTimberMeansAHaulWasOrdered() =>
        Assert.Equal(5, Done(0b111, Start with { Delivered = 2 }));   // the haul itself is long out of service

    [Fact]
    public void TheForestYearEstateStartsWithEveryStepStillToDo()
    {
        using var world = WorldLoader.CreateStart(Scenarios.ForestYear.Path(), enableRendering: false);
        int connected = FirstSteps.Connected(world);
        var facts = FirstSteps.Read(world, connected, saved: false);
        Assert.Equal(0, Done(0, facts));
        Assert.Equal(new FirstStepsFacts(connected, connected, 0, false, false, 0, false), facts);
        // The count is settled as soon as the estate starts, and there is a compartment left to connect: step one can be done.
        Assert.InRange(connected, 1, world.Logistics.Compartments.Count - 1);
    }
}
