using System.Text.Json;
using System.Text.Json.Nodes;
using ForesTycoon.Rules;

namespace ForesTycoon.Tests;

public class BehaviorControllerTests
{
    private static CompiledBehaviorControllers Compile(params BehaviorController[] controllers) => new(new() { Controllers = controllers.ToList() });
    private static ControllerInputs Input(double dt = 1, double cargo = 0, int state = 0, bool working = true, bool broken = false) => new(dt, cargo, state, working, broken);

    [Fact]
    public void TypeAndObjectControllersKeepIndependentTimersAndDoNotChangeTheSource()
    {
        var type = BehaviorController.TimedPause("forwarder");
        var specific = BehaviorController.TimedPause("forwarder"); specific.ObjectId = 7;
        specific.States[0].Transitions[0].Conditions[0].Value = 2;
        var runtime = Compile(type, specific);
        specific.States[0].Action = BehaviorAction.ReturnHome;
        Assert.Equal(BehaviorAction.Wait, runtime.Step("forwarder", 7, Input()));
        Assert.Equal(BehaviorAction.Autonomous, runtime.Step("forwarder", 7, Input()));
        Assert.Equal(BehaviorAction.Wait, runtime.Step("forwarder", 8, Input()));
        Assert.Equal(BehaviorAction.Autonomous, runtime.Step("processor", 7, Input()));
        Assert.Equal(2, runtime.Capture().Length);
        Assert.Equal(1, runtime.Capture().Single(s => s.ObjectId == 8).Elapsed);
    }
    [Fact]
    public void ConditionsAreConjoinedAndTransitionsHaveStablePriorityWithBoundedLoops()
    {
        var controller = BehaviorController.TimedPause("forwarder");
        controller.States[0].Transitions[0].Conditions = new() { new() { Trigger = BehaviorTrigger.CargoAtLeast, Value = 2 }, new() { Trigger = BehaviorTrigger.MachineState, Value = 3 } };
        controller.States[0].Transitions.Add(new() { Target = "wait", Conditions = new() { new() { Trigger = BehaviorTrigger.Always } } });
        controller.States[1].Transitions.Add(new() { Target = "wait", Conditions = new() { new() } });
        var runtime = Compile(controller);
        Assert.Equal(BehaviorAction.Wait, runtime.Step("forwarder", 1, Input(cargo: 3, state: 1)));
        Assert.Equal(BehaviorAction.Autonomous, runtime.Step("forwarder", 1, Input(cargo: 3, state: 3)));
        Assert.Equal(BehaviorAction.Wait, runtime.Step("forwarder", 1, Input(cargo: 3, state: 3)));
    }
    [Fact]
    public void EnteredStateEventIsNotRepeatedAfterSaveOrWhileStateIsUnchanged()
    {
        var controller = BehaviorController.TimedPause("forwarder");
        controller.States[0].Transitions[0].Conditions = new() { new() { Trigger = BehaviorTrigger.EnteredMachineState, Value = 3 } };
        controller.States[1].Transitions.Add(new() { Target = "wait", Conditions = new() { new() } });
        var runtime = Compile(controller);
        Assert.Equal(BehaviorAction.Autonomous, runtime.Step("forwarder", 1, Input(state: 3)));
        Assert.Equal(BehaviorAction.Wait, runtime.Step("forwarder", 1, Input(state: 3)));
        var restored = Compile(controller); restored.Restore(runtime.Capture());
        Assert.Equal(BehaviorAction.Wait, restored.Step("forwarder", 1, Input(state: 3)));
        restored.Step("forwarder", 1, Input(state: 1));
        Assert.Equal(BehaviorAction.Autonomous, restored.Step("forwarder", 1, Input(state: 3)));
    }
    [Theory]
    [InlineData(BehaviorTrigger.WorkAssigned)]
    [InlineData(BehaviorTrigger.WorkFinished)]
    [InlineData(BehaviorTrigger.Repaired)]
    public void LifecycleEventsSurviveRestoration(BehaviorTrigger trigger)
    {
        var controller = BehaviorController.TimedPause("processor");
        controller.States[0].Transitions[0].Conditions = new() { new() { Trigger = trigger } };
        var runtime = Compile(controller);
        runtime.Step("processor", 1, Input(working: trigger == BehaviorTrigger.WorkFinished, broken: trigger == BehaviorTrigger.Repaired));
        var restored = Compile(controller); restored.Restore(runtime.Capture());
        Assert.Equal(BehaviorAction.Autonomous, restored.Step("processor", 1, Input(working: trigger != BehaviorTrigger.WorkFinished)));
    }
    [Fact]
    public void InvalidBindingsStatesAndSnapshotsAreRejectedAtomically()
    {
        var controller = BehaviorController.TimedPause("forwarder");
        Assert.Throws<InvalidDataException>(() => Compile(controller, controller));
        controller.States[0].Transitions[0].Target = "missing";
        Assert.Throws<InvalidDataException>(() => Compile(controller));
        controller.States[0].Transitions[0].Target = "work";
        var runtime = Compile(controller); runtime.Step("forwarder", 1, Input()); var before = runtime.Capture();
        Assert.Throws<InvalidDataException>(() => runtime.Restore(new[] { before[0] with { Elapsed = double.NaN } }));
        Assert.Throws<InvalidDataException>(() => runtime.Restore(new[] { before[0], before[0] }));
        Assert.Equal(before, runtime.Capture());
        controller.States[0].Transitions[0].Conditions[0].Value = double.PositiveInfinity;
        Assert.Throws<InvalidDataException>(() => Compile(controller));
    }
    [Fact]
    public void CosmeticEditsKeepTimersButChangedLogicRestartsItsOwnInstance()
    {
        var type = BehaviorController.TimedPause("forwarder"); var specific = BehaviorController.TimedPause("forwarder"); specific.ObjectId = 7;
        var old = Compile(type, specific); old.Step("forwarder", 7, Input()); old.Step("forwarder", 8, Input());
        type.States[0].Name = "New title"; type.States[0].X = 200;
        specific.States[0].Transitions[0].Conditions[0].Value = 10;
        var updated = Compile(type, specific); updated.PreserveUnchanged(old);
        Assert.Equal(8UL, Assert.Single(updated.Capture()).ObjectId);
        updated.Step("forwarder", 8, Input()); Assert.Equal(2, updated.Capture()[0].Elapsed);
        updated.Step("forwarder", 7, Input()); Assert.Equal(1, updated.Capture().Single(s => s.ObjectId == 7).Elapsed);
    }
    [Fact]
    public void WaitingMidGrapplePreservesWoodAndFuelThenResumesLoading()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(9, 42), (_, _) => 4);
        map.BuildRoadTilePath(0, 2);
        var logistics = new ForestryLogistics(map, new ForestSystem(map)) { Tuning = ClassicPace.Tuning };
        var machine = new ForestMachine { Id = 1, Kind = ForestMachineKind.Forwarder, Path = new[] { 0 }, State = ForestMachineState.Loading,
            Source = new() { Tile = 8, Volume = 10, Value = 100 }, Upkeep = new(1), Tuning = ClassicPace.Tuning };
        logistics.Machines.Add(machine);
        ForwarderLoading.Step(machine, 3, (_, _) => throw new Exception());
        Assert.True(machine.LogTransferVolume > 0);
        double time = machine.WorkTime, wood = machine.Source.Volume + machine.Cargo + machine.LogTransferVolume, value = machine.Source.Value + machine.CargoValue + machine.LogTransferValue;
        logistics.Controllers = Compile(BehaviorController.TimedPause("forwarder"));
        logistics.Update(4);
        Assert.Equal(time, machine.WorkTime); Assert.Equal(0, machine.FuelUsed); Assert.Equal(0, machine.Upkeep.Wear);
        logistics.Update(2);
        Assert.True(machine.WorkTime > time); Assert.True(machine.FuelUsed > 0);
        Assert.Equal(wood, machine.Source.Volume + machine.Cargo + machine.LogTransferVolume, 4);
        Assert.Equal(value, machine.Source.Value + machine.CargoValue + machine.LogTransferValue, 4);
    }
    [Fact]
    public void WaitingDoesNotPreventRepair()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(9, 42), (_, _) => 4);
        var logistics = new ForestryLogistics(map, new ForestSystem(map)) { Controllers = Compile(BehaviorController.TimedPause("forwarder")) };
        var machine = new ForestMachine { Id = 1, Kind = ForestMachineKind.Forwarder, Path = new[] { 0 }, State = ForestMachineState.Loading,
            Source = new() { Volume = 10 }, Upkeep = new(1) { Broken = true, RepairLeft = .5f } };
        logistics.Machines.Add(machine); logistics.Update(1);
        Assert.False(machine.Upkeep.Broken); Assert.Equal(0, machine.WorkTime); Assert.True(logistics.RunningCosts > 0);
    }
}
