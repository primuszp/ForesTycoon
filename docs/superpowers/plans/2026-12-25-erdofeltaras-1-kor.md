# Erdőfeltárás, 1. kör: három szakasz a brigádban — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The one-click crew builds the textbook chain (processor → forest pile → forwarder → roadside landing → truck) from the network, while every manual order that works today keeps working and the processor can also be sent to a mill.

**Architecture:** Everything is assembled from existing parts: `TimberStack`, `AssignProcessorWork`, `AssignForwarderWork` (stack → stack), `AssignTimberHaulWork`. A stack's kind is derived from terrain, not saved. The crew decides from the kind of the stack nearest the felling whether a forwarder leg is needed. Nothing is forbidden: steering happens through what the crew chooses and what the messages say.

**Tech Stack:** C# / .NET 8, xUnit (`ForesTycoon.Tests`), ImGui.NET UI in `ForesTycoon/App`.

**Spec:** `docs/superpowers/specs/2026-12-25-erdofeltaras-design.md` (1. kör, célok 1–6).

## Global Constraints

- The game steers, it does not forbid: no order that is accepted today may be rejected after this plan (truck to a trail-side stack, long processor carry).
- No new saved field except Task 5's `MillTile`, which must be omittable (`JsonIgnore(Condition = WhenWritingDefault)` pattern used in `WorldCheckpointData.cs`); old saves load.
- Simulation code in `ForesTycoon.Simulation`, labels in `ForesTycoon/App` and `ForesTycoon/UI`; all player-facing text Hungarian.
- Never run the whole test suite. Use `dotnet test ForesTycoon.Tests -c Release --filter "<filter>"`.
- Before the last commit: `dotnet build ForesTycoon.sln -c Release -warnaserror` gives 0 warnings; `ForesTycoon/bin/Release/net8.0/ForesTycoon.exe --scene-project Content/Scenes/kettos-gerinc.project.json --smoke-test` exits 0.
- Commits without a Co-Authored-By trailer; work on branch `erdofeltaras`; no push, no merge.
- Search with the Grep tool scoped to project folders, never recursive shell grep over the repo root; `default.project.json` is huge, never read it whole.

## Review Focus

- A forwarder ordered to a pile that is still empty (the processor has not delivered yet): the order must be accepted and the forwarder must wait, not go home. (Test in Task 2.)
- A save made mid-chain (processor felling, forwarder loaded, truck en route) restores and the wood still reaches the mill. (Test in Task 2.)
- An old save with a truck order to a trail-side stack keeps hauling. (Covered by "nothing changed for trucks"; assert in Task 2's manual-order test.)
- The junction has no free tile for a landing: the crew must not leave a half-built chain behind (processor sent, no landing). (Test in Task 2.)
- A processor on a mill order when the mill stops accepting wood: it waits with a message, cargo is not lost. (Test in Task 5.)

---

### Task 1: Stack kind from terrain

**Files:**
- Modify: `ForesTycoon.Simulation/World/Cargo/ForestryLogistics.Stacks.cs`
- Modify: `ForesTycoon/App/Viewport.Hud.cs` (line ~793, the `sarang #` label)
- Test: `ForesTycoon.Tests/CrewDispatchTests.cs`

**Interfaces:**
- Produces: `internal bool IsRoadLanding(int tile)` on `ForestryLogistics` — true when `terrain.FindNetworkDocks([tile])` contains a tile with `terrain.IsRoadTile`. Works for a tile with or without a stack.
- Produces: `internal string StackName(TimberStack stack)` — `"felső rakodó #{Id}"` when `IsRoadLanding(stack.Tile)`, `"erdei rakás #{Id}"` when its docks are trail only, `"sarang #{Id}"` when it has no network dock (rail landing).

- [ ] **Step 1: Failing test** `AStackBesideARoadIsALandingAndBesideATrailAForestPile`: on `Mountain()`, take `MarkFelling`'s landing tile → `IsRoadLanding` true and `StackName` starts with `"felső rakodó"`; build a skid trail with `world.QueueSkidTrailPath(a, b)` (pattern in `AFellingCutOffFromTheRoadAsksForASkidTrailAndLeavesNoLanding`), place a stack beside its far end with `l.PlaceStack(tile)` → `IsRoadLanding` false, name starts with `"erdei rakás"`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~CrewDispatchTests.AStackBeside"`. Expected: compile error, `IsRoadLanding` not defined.
- [ ] **Step 3:** Implement both members next to `CanPlaceStack`; use `StackName` at `Viewport.Hud.cs:793`.
- [ ] **Step 4:** Run the same filter. Expected: PASS.
- [ ] **Step 5:** Commit: `Kétféle sarang: felső rakodó az út mellett, erdei rakás a nyom mellett`.

### Task 2: The crew adds the forwarder leg

**Files:**
- Modify: `ForesTycoon.Simulation/World/Cargo/CrewDispatch.cs`
- Test: `ForesTycoon.Tests/CrewDispatchTests.cs`

**Interfaces:**
- Consumes: `IsRoadLanding`, `StackName` (Task 1); `AssignForwarderWork(machine, source, destinationTile, result)`; `FindPathWork(null, from, predicate, result, networkOnly: true, agent: machine)`; `DestinationDocks(tile)`.
- Produces: `private TimberStack CrewLanding` — the stack a crew truck serves: `WorkingProcessor.Target` when it is a road landing, otherwise the stack at the `Destination` of the forwarder whose `Source` is that target (null when there is none).
- Produces: `internal bool PileAwaitsForwarder` — the working processor's target is not a road landing, no machine has it as `Source`, and a free forwarder exists (`Kind == Forwarder && !Working && !HomeRequested && !Upkeep.Broken`).
- Changes: `LandingAwaitsTruck` uses `CrewLanding` instead of `WorkingProcessor.Target`.

Behaviour of `DispatchCrewWork` after the processor is sent to `stack` (existing code up to `AssignProcessorWork` stays):

1. `IsRoadLanding(stack.Tile)` → unchanged: `SendCrewTruckWork(stack, …)`.
2. Otherwise find the junction: forwarder network path from `DestinationDocks(stack.Tile)` to the first tile with `terrain.IsRoadTile`. The upper landing is, in this order: an existing stack with `IsRoadLanding` within `CrewLandingReach` tiles of the junction; else the `CanPlaceStack` tile with `IsRoadLanding` nearest the junction within `CrewLandingReach` (place it with `PlaceStack`).
3. No junction or no landing tile: undo everything this call did (release the processor with the existing `Release`/home path used on failure, remove stacks it placed) and set `Status = "A közelítőnyom torkolatánál nincs hely felső rakodónak az út mellett. Tisztíts helyet az út mellett, aztán indítsd újra a brigádot."`.
4. Free forwarder → `AssignForwarderWork(forwarder, stack, upper.Tile, sent)`, then `SendCrewTruckWork(upper, …)`. Status: `"Brigád kiküldve · #{p} processzor → {StackName(stack)} · #{f} forwarder → {StackName(upper)} · {carrier}."`
5. No free forwarder → the processor works; the upper landing stays; Status ends with `"nincs szabad forwarder: a fa az erdei rakáson marad, amíg egy felszabadul (a Brigád indítása gomb kiküldi)."`. No truck is sent yet.
6. Top-up at the head of `DispatchCrewWork`: if `PileAwaitsForwarder`, run steps 2–4 for `WorkingProcessor.Target`; then the existing `LandingAwaitsTruck` branch.
7. Long carry hint (spec goal 5): when `reach.Value.Length - 1 > 5`, append `" A processzor {metres:0} m-t hord a rakásig: közelebb húzott közelítőnyom vagy út rövidítené."` to the success status (metres = tiles × tile width in metres, the conversion `Engine.WorldScale.MetresToWorld` already used in `ForestryLogistics.Machines.cs`).

`AwaitsCrew`-style HUD hint: wherever `LandingAwaitsTruck` is read in `ForesTycoon/App` (Grep it), also show the offer when `PileAwaitsForwarder`.

- [ ] **Step 1: Failing tests**
  - `AFellingOnASkidTrailGetsAForwarderBetweenThePileAndTheRoadLanding`: road + skid trail into the forest, felling at the trail end, `QueueDispatchCrew`; assert two stacks, processor `Target` is the one with `!IsRoadLanding`, the forwarder has `Source == pile` and `Destination == landing.Tile`, the truck has `Source == landing`; run up to two months of `world.Update(1d / 30)` until `world.DeliveredTimber > 0`.
  - `AFellingBesideTheRoadStillNeedsNoForwarder`: after `MarkFelling` + dispatch, no machine of kind Forwarder is `Working` (extend the existing first test with this assert instead of a new world if cheaper).
  - `WithoutAFreeForwarderThePileWaitsAndTheSameOrderSendsItLater`: make the forwarder busy/broken (`Upkeep` pattern from `ATruckThatComesFreeLaterIsSentAfterTheCrewByTheSameOrder`), dispatch → Status contains `"nincs szabad forwarder"`, processor working, truck not on haul; free it, dispatch again → forwarder `Working`.
  - `ATrailJunctionWithoutRoomLeavesNoHalfCrew`: block every `CanPlaceStack` road-side tile near the junction (plant/keep trees or place buildings as the cut-off test does) → Status contains `"nincs hely felső rakodónak"`, `l.Stacks` empty, processor not `Working`.
  - `AManualTruckOrderToAForestPileStillHauls`: place a pile beside the trail, `l.AssignTimberHaulWork`/`QueueSendVehicle` a truck to it as today → order accepted (`LastTimberHaul.Accepted` or `truck.OnHaul`).
  - `ACrewChainSurvivesSaveAndRestore`: dispatch on the trail felling, run until the forwarder carries cargo, save and restore with the helper used in `ACrewOrderSurvivesTheCommandLogAndSaysWhatIsMissing` / `SavedWorldTransitionTests`, run until `DeliveredTimber > 0`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~CrewDispatchTests"`. Expected: the new tests FAIL (one stack, no forwarder), old ones PASS.
- [ ] **Step 3:** Implement in `CrewDispatch.cs` as specified. If the forwarder order is rejected because the pile is still empty, do not weaken the rule graph: assign it after the processor so `BeingFedWork` sees the feeder; if that is not enough, report it as a ruling.
- [ ] **Step 4:** Run `--filter "FullyQualifiedName~CrewDispatchTests"`. Expected: all PASS.
- [ ] **Step 5:** Commit: `Brigád három szakaszban: nyom melletti vágásnál forwarder hord az erdei rakásról a felső rakodóra`.

### Task 3: Dirt road is the extraction road

**Files:**
- Modify: `ForesTycoon.Simulation/World/Cargo/ForestryLogistics.Machines.cs` (`TravelTimeFactor`, the `RoadSurface.Dirt => .8` literal)
- Modify: `ForesTycoon/App/Viewport.Lodge.cs:637`, `ForesTycoon/App/Viewport.RoadBuffers.cs:81`

- [ ] **Step 1:** Grep callers of `TravelTimeFactor`. For forest machines (the calls in `ForestryLogistics.Machines.cs` and `ForestryLogistics.Navigation.cs`) the dirt paving factor becomes `1`; the truck route-cost caller in `ForestryLogistics.Behaviors.cs` keeps `.8`. Add a `bool machine` parameter rather than a second function.
- [ ] **Step 2:** Labels: button `"Kiszállítóút (földút)"`, surface name `"Kiszállítóút"`. Tuning labels in `GameTuning.cs` stay.
- [ ] **Step 3:** Run `--filter "FullyQualifiedName~Forwarder|FullyQualifiedName~MachineGuide|FullyQualifiedName~Haul"`. Expected: PASS (if a test pinned the old machine speed on dirt, update its number and say so in the commit).
- [ ] **Step 4:** Commit: `Kiszállítóút: a földút az erdei gépnek nem lassabb a közelítőnyomnál`.

### Task 4: Messages say what happens

**Files:**
- Modify: the Kitermelés tooltip in `ForesTycoon/App` (Grep `Kitermelés` there; it mentions the forwarder carrying)
- Modify: `ForesTycoon.Simulation/World/SimulationWorld.CommandWork.cs` (the `SendVehicle` status texts), `ForesTycoon.Simulation/World/Cargo/ForestryLogistics.Orders.cs:71`

- [ ] **Step 1:** Tooltip text: `"A processzor kivágja és a legközelebbi rakásra hordja a fát. Nyom mellől forwarder viszi ki az út melletti felső rakodóra, onnan teherautó az üzembe."`
- [ ] **Step 2:** When a truck is manually ordered to a stack with `!IsRoadLanding`, the order is accepted as before and the success status gets the suffix `" Közelítőnyomon a teherautó lassú és rongálja a nyomot: forwarderrel a felső rakodóig olcsóbb."` Add the assert to `AManualTruckOrderToAForestPileStillHauls`.
- [ ] **Step 3:** Run `--filter "FullyQualifiedName~CrewDispatchTests"`. Expected: PASS.
- [ ] **Step 4:** Commit: `Üzenetek: a súgó a valódi láncot írja le, a nyomra küldött teherautó figyelmeztetést kap`.

### Task 5: The processor can be sent to a mill

**Files:**
- Modify: `ForesTycoon.Simulation/World/Cargo/ForestryLogistics.Machines.cs` (`ForestMachine`, `Working`, the Deliver branch, the Unloading branch, `UnloadStep`, `Release`)
- Modify: `ForesTycoon.Simulation/World/SimulationWorld.CommandWork.cs` (`SendVehicle`, harvester branch)
- Modify: `ForesTycoon.Simulation/World/Persistence/WorldCheckpointData.cs`, `LogisticsCheckpoint.cs` (`ForestMachineCheckpoint`)
- Modify: `ForesTycoon.Simulation/World/Cargo/ForestryLogistics.Orders.cs` (`CheckProcessorStackWork` preview)
- Test: `ForesTycoon.Tests/CrewDispatchTests.cs`

**Interfaces:**
- Produces: `internal int MillTile = -1` on `ForestMachine` (harvester only; saved as a defaulted, omittable checkpoint parameter).
- Produces: `internal IEnumerable<int> AssignProcessorToMillWork(ForestMachine machine, int millTile, WorkResult<bool> result)`.
- Changes: `Working` is true for a harvester when `Target != null || MillTile >= 0`.

Behaviour:
- `SendVehicle` for a harvester whose clicked tile holds no stack but `MillAt(tile)` is a mill that takes wood → `AssignProcessorToMillWork`. The preview (`CheckProcessorStackWork`) returns null for such a tile instead of "Ez nem sarang".
- The order needs a processor path from `OrderOrigin(machine)` to a tile in `DestinationDocks(millTile)` and from there to designated timber; otherwise `ProcessorAccessHint`. On success: `Release(machine); machine.MillTile = millTile; machine.Target = null; HasWork = …; Restart(machine)`; Status `"A processzor az üzembe hordja a fát. 3 m³-es rakománnyal ez drága: rakásról forwarder vagy teherautó olcsóbban viszi."`
- Deliver: with `MillTile >= 0` the path goal is `DestinationDocks(MillTile).Contains`; Unloading calls `UnloadStep(machine, machine.MillTile, dt)`. In `UnloadStep`, when `MillAt(destination) != null` skip the `ProcessorLanding` parking (the machine unloads where it stands) and, when the mill does not accept wood, set `Status = "A processzor az üzemnél vár: az üzem most nem vesz át fát."` and return false.
- `Release` resets `MillTile = -1`.
- Null-safety: Grep `\.Target\b` under `ForesTycoon.Simulation/World/Cargo`, `ForesTycoon/App` and `ForesTycoon/UI`; every harvester use must tolerate `Target == null` when `MillTile >= 0` (in labels show `"→ üzem"`).

- [ ] **Step 1: Failing tests**
  - `AProcessorSentToAMillDeliversItsOwnLoads`: `MarkFelling`, then `world.QueueSendVehicle`-equivalent for the processor with the mill tile (same queue call `Viewport.Orders.cs` uses); assert `processor.Working`, `l.Stacks` empty; run up to two months until `world.DeliveredTimber > 0`.
  - `AProcessorOnAMillOrderSurvivesSaveAndRestore`: save/restore mid-order → `MillTile` equals the mill tile, delivery continues.
  - `AProcessorWaitsAtAMillThatStopsTakingWood`: make the mill non-operational (pattern from `TakesTimber` tests) while the processor is loaded → cargo unchanged, Status contains `"nem vesz át fát"`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~CrewDispatchTests.AProcessor"`. Expected: FAIL ("A processzort egy sarangra küldd").
- [ ] **Step 3:** Implement as specified.
- [ ] **Step 4:** Run `--filter "FullyQualifiedName~CrewDispatchTests|FullyQualifiedName~MachineContact|FullyQualifiedName~Processor|FullyQualifiedName~SavedWorld"`. Expected: PASS (`SavedWorldTransitionTests` is known to fail one random test in batch and pass alone; rerun a single failure alone before treating it as real).
- [ ] **Step 5:** Commit: `A processzor üzembe is hordhat: megy, csak drága`.

---

## Closing checks

- [ ] `dotnet build ForesTycoon.sln -c Release -warnaserror` → 0 warnings, 0 errors.
- [ ] Smoke test on `kettos-gerinc` → exit code 0.
- [ ] Targeted regression: `--filter "(FullyQualifiedName~Fleet|FullyQualifiedName~Timber|FullyQualifiedName~Forwarder|FullyQualifiedName~Processor|FullyQualifiedName~Haul|FullyQualifiedName~Machine|FullyQualifiedName~Landing|FullyQualifiedName~Stack|FullyQualifiedName~CrewDispatch)&Category!=Slow"` → all PASS.
- [ ] Report to the user, in Hungarian: what changed, what was not checked on screen, and that round 2 (costs visible) is next.
