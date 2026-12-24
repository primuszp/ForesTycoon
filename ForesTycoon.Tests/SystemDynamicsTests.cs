namespace ForesTycoon.Tests;

public class SystemDynamicsTests
{
    private sealed class Process(string id, EcologicalPhase phase, Action<EcologicalStep>? action = null,
        string[]? reads = null, string[]? writes = null) : IEcologicalProcess
    {
        public EcologicalProcessDescriptor Descriptor { get; } = new(id, phase, reads!, writes!);
        public void Advance(in EcologicalStep step) => action?.Invoke(step);
        public IEnumerable<int> AdvanceWork(EcologicalStep step) { Advance(step); yield return 1; }
    }

    private sealed class Calendar : IEcologicalProcess
    {
        public EcologicalProcessDescriptor Descriptor { get; } = new("calendar", EcologicalPhase.Vegetation);
        public EcologicalBoundary Boundary => EcologicalBoundary.ForestMonth;
        public double SecondsUntilBoundary { get; private set; } = .75;
        public void Advance(in EcologicalStep step) => SecondsUntilBoundary = step.EndsAt(Boundary)
            ? .75 : SecondsUntilBoundary - step.DeltaSeconds;
        public IEnumerable<int> AdvanceWork(EcologicalStep step) { Advance(step); yield return 1; }
    }

    [Fact]
    public void PhasesAreStableAndCalendarBudgetsFinishAtTheExactBoundary()
    {
        var calls = new List<(string Id, double Dt, EcologicalBoundary Flags)>();
        var runtime = new EcologicalProcessRuntime(.5, new IEcologicalProcess[] {
            new Process("finish", EcologicalPhase.Finalization, s => calls.Add(("finish", s.DeltaSeconds, s.Boundaries))),
            new Calendar(),
            new Process("water", EcologicalPhase.Environment, s => calls.Add(("water", s.DeltaSeconds, s.Boundaries))),
            new Process("prepare", EcologicalPhase.Preparation, s => calls.Add(("prepare", s.DeltaSeconds, s.Boundaries)))
        });
        runtime.Update(.2); runtime.Update(.3); runtime.Update(.5);
        Assert.Equal(new[] { "prepare", "water", "finish", "prepare", "water", "finish", "prepare", "water", "finish" },
            calls.Select(c => c.Id));
        Assert.Equal(new[] { .5, .25, .25 }, calls.Where(c => c.Id == "finish").Select(c => c.Dt));
        Assert.Equal(EcologicalBoundary.ForestMonth, calls[5].Flags);
        Assert.Equal(EcologicalBoundary.EnvironmentStep, calls[8].Flags);
        Assert.Equal(2UL, runtime.CompletedSteps);
        Assert.Equal(1, runtime.TimeSeconds);
    }

    [Fact]
    public void InvalidDependenciesAndConflictingWritersAreRejectedBeforeRunning()
    {
        Assert.Throws<ArgumentException>(() => new EcologicalProcessRuntime(.5, new IEcologicalProcess[] {
            new Process("consumer", EcologicalPhase.Environment, reads: new[] { "missing" }) }));
        Assert.Throws<ArgumentException>(() => new EcologicalProcessRuntime(.5, new IEcologicalProcess[] {
            new Process("a", EcologicalPhase.Environment, writes: new[] { "water" }),
            new Process("b", EcologicalPhase.Environment, writes: new[] { "water" }) }));
        Assert.Throws<ArgumentException>(() => new EcologicalProcessRuntime(.5, new IEcologicalProcess[] {
            new Process("a", EcologicalPhase.Environment), new Process("a", EcologicalPhase.Vegetation) }));
        var valid = new EcologicalProcessRuntime(.5, new IEcologicalProcess[] {
            new Process("water", EcologicalPhase.Environment, writes: new[] { "soil" }),
            new Process("growth", EcologicalPhase.Vegetation, reads: new[] { "soil" }) });
        valid.Update(.5);
        Assert.Equal(1UL, valid.CompletedSteps);
    }

    [Fact]
    public void PartialProcessFailureCannotBeRetriedOnAMutatedWorld()
    {
        int mutations = 0;
        var runtime = new EcologicalProcessRuntime(.5, new IEcologicalProcess[] {
            new Process("mutate", EcologicalPhase.Environment, _ => mutations++),
            new Process("fail", EcologicalPhase.Vegetation, _ => throw new InvalidOperationException()) });
        Assert.Throws<InvalidOperationException>(() => runtime.Update(.5));
        Assert.True(runtime.IsFaulted);
        Assert.Throws<InvalidOperationException>(() => runtime.Update(.5));
        Assert.Equal(1, mutations);
        Assert.Equal(0UL, runtime.CompletedSteps);
    }

    [Fact]
    public void WarmSlicedRuntimeAllocationsAreBounded()
    {
        var process = new Process("idle", EcologicalPhase.Environment);
        var runtime = new EcologicalProcessRuntime(.5, new IEcologicalProcess[] { process });
        for (int i = 0; i < 100; i++) runtime.Update(.5);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) runtime.Update(.5);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 256000);
    }

    private sealed class Habitat : IForestHabitat
    {
        public int TileCount => 4;
        public int Seed => 42;
        public bool CanSupportForest(int id) => true;
        public float GetMoisture(int id) => .65f;
        public float GetNormalizedElevation(int id) => .45f;
        public ForestTileGeometry GetForestTileGeometry(int id) => new(id * 16, 0, 16, 16);
        public int GetAdjacentTileIds(int id, Span<int> target) => 0;
    }

    [Theory]
    [InlineData(13, true)]
    [InlineData(13, false)]
    [InlineData(1200, true)]
    public void ProcessRuntimeMatchesThePreviousCoordinatorAcrossMonthsAndTerrainEdits(double year, bool prepare)
    {
        var habitat = new Habitat();
        var actualForest = new ForestSystem(habitat, year);
        var referenceForest = new ForestSystem(habitat, year);
        var actualWater = new EnvironmentSystem(habitat, actualForest);
        var referenceWater = new EnvironmentSystem(habitat, referenceForest);
        var runtime = new ForestEnvironmentCoordinator(actualForest, actualWater, prepare);
        referenceForest.Environment = referenceWater;
        referenceForest.RefreshEnvironmentRates();
        actualWater.ForceWeather(WeatherPreset.Storm, 32, 90);
        referenceWater.ForceWeather(WeatherPreset.Storm, 32, 90);
        double remainder = 0;
        void Advance(double seconds)
        {
            runtime.Update(seconds);
            // Independent copy of the established pre-runtime integration order.
            remainder += seconds;
            while (remainder + 1e-10 >= EnvironmentSystem.StepSeconds)
            {
                remainder -= EnvironmentSystem.StepSeconds;
                double remaining = EnvironmentSystem.StepSeconds;
                while (remaining > 1e-10)
                {
                    double until = referenceForest.SecondsUntilMonth;
                    double dt = Math.Min(remaining, until);
                    if (prepare) referenceForest.PrepareNextMonthStep();
                    referenceWater.AdvanceStep(dt); referenceForest.Update(dt);
                    if (dt == until) referenceWater.FinishForestMonth();
                    remaining -= dt;
                }
            }
        }
        for (int i = 0; i < 100; i++) Advance(.13);
        actualForest.ClearTerrainTiles(new[] { 0 }); referenceForest.ClearTerrainTiles(new[] { 0 });
        Advance(220.7);
        Assert.Equal(referenceForest.ForestYear, actualForest.ForestYear);
        Assert.Equal(referenceForest.Statistics, actualForest.Statistics);
        Assert.Equal(referenceWater.Time, actualWater.Time);
        Assert.Equal(referenceWater.StoredWater, actualWater.StoredWater);
        Assert.Equal(referenceWater.Transpired, actualWater.Transpired);
        for (int id = 0; id < habitat.TileCount; id++)
        {
            Assert.Equal(referenceWater.Cell(id), actualWater.Cell(id));
            Assert.Equal(referenceForest.IndividualTrees.TryGet(id, out var expected), actualForest.IndividualTrees.TryGet(id, out var actual));
            if (expected != null) Assert.Equal(expected.Trees, actual!.Trees);
        }
    }

    [Fact]
    public void InvalidInputDoesNotFaultTheRuntime()
    {
        var process = new Process("idle", EcologicalPhase.Environment);
        var runtime = new EcologicalProcessRuntime(.5, new IEcologicalProcess[] { process });
        Assert.Throws<ArgumentOutOfRangeException>(() => runtime.Update(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => runtime.Update(-1));
        Assert.False(runtime.IsFaulted);
        runtime.Update(0); Assert.Equal(0UL, runtime.CompletedSteps);
    }
}
