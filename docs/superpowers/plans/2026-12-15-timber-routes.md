# Timber routes implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal** — Author valid missions and operate repeatable, load-aware A–B timber routes with multiple trucks.

**Architecture** — Keep the authoritative simulation, commands, sliced path searches and vehicle steering. Derive line membership from truck orders. Persist only state affecting continued decisions.

**Tech stack** — .NET 8, C#, xUnit, existing ImGui tools.

**Spec** — [Jóváhagyott terv](../specs/2026-12-15-timber-routes-design.md) and [editor audit](../../editor-review-2026-12-15.hu.md).

## Global Constraints

- Keep old saves, individual orders, rail, forwarders, custom policies and industrial accounting. No additional dependencies or parallel simulation.
- Use the existing UI language. Use the same rule and routing code in preview and execution.
- Paths below use World for ForesTycoon.Simulation/World, game for ForesTycoon and tests for ForesTycoon.Tests.
- Run each named test group before and after each implementation via `dotnet test ForesTycoon.Tests -c Release --filter "FullyQualifiedName~Group"`. Expect the new cases to fail first and every case to pass afterwards.

## Review Focus

- Renaming a stock after assigning a goal must prevent publication but allow draft repair.
- An empty stack can receive new stock. A closed road must not destroy wood mid-load.
- A busy truck must keep its own repeat setting when a group order partly fails.
- A dock shared by two entrances and a short gap between narrow sections must not admit incompatible rigs.
- Restoring during an avoidance manoeuvre must preserve priority, position and cargo.

### Task 1: Reliable project checks

**Files** — World/SimulationWorld.{Missions,RuleProject}.cs, ForesTycoon.Rules/RuleFormula.cs, ForesTycoon.Editor.Core/EditorSceneCommands.Authoring.cs, ForesTycoon.Editor/{MissionEditorView,MapEditorView.Structures,EditorWorldPreviewProbe}.cs, ForesTycoon.Desktop/Diagnostics/RoadTrafficTrack.cs, tests/{MissionTests,EstateGoalTests,ProjectWorkflowTests}.cs.

**Interfaces** — Use SimulationWorld.MissionMetrics, project.Dynamics.Stocks and a single ValidTarget(string metric, double target). Keep MissionStatus(goals) diagnostics.

- [ ] Reproduce four invalid goals in MissionTests, including a removed stock. Assert.Throws<InvalidDataException> on project validation, retain a repairable draft, valid stock and negative balance.
- [ ] Run MissionTests and EstateGoalTests. Confirm validation fails to catch the examples.
- [ ] Share target checks with metric edits, validate references for publication and export. Label sandbox actions, make the silent preview test independent of audio, align the demo goal with aggregate receipts.
- [ ] Run MissionTests, EstateGoalTests, ProjectWorkflowTests and validate five scenes. Expect success.
- [ ] Commit the checked project pipeline.

### Task 2: Legal cargo and independent return

**Files** — World/Cargo/ForestryLogistics.{Behaviors,Navigation,Fleet,Orders}.cs, World/Cargo/{TimberHaul,IndustryFreight}.cs, World/Vehicles/VehicleSystem.cs, tests/ManagementInvestmentTests.cs.

**Interfaces** — Extend TruckJourneyWork and its TruckJourney result with float Load. Feed explicit cargo to TruckPathWork. Expose planned load in TimberHaulPreview and bound the existing loader.

- [ ] Add ManagementInvestmentTests with 22 m³ at 147, mill 195. Assert.Equal(new[]{10f,10f,2f}, loads) under a 10 m³ limit. Cover 22 unrestricted, deny-all, empty stock and revalidation.
- [ ] Run the new test and observe the 22 m³ violation.
- [ ] Check empty approach, largest legal positive cargo (exact then tenths), empty return and changed permissions using the same sliced path queries. Share route replacement geometry and dock checks. Bound withdrawal and departure, preserve custom rules, value and grades.
- [ ] Run ManagementInvestmentTests, FleetTests, TimberHaulTests and TransportNetworkTests. Check no missing or duplicated stock.
- [ ] Commit legal journeys.

### Task 3: Shared A–B assignments

**Files** — World/Cargo/TimberHaul.cs, game/App/Viewport.TimberHaul.cs, game/UI/{TimberHaulDraft,DepotPanel}.cs, tests/TimberHaulTests.cs.

**Interfaces** — Group existing FleetTruck assignments by source and canonical destination. Use Task 2 previews, HaulInService(TimberHaulOrder) and existing world commands.

- [ ] Cover reassignment, a busy third truck and first truck recalled. Assert.True(logistics.HaulInService(order)) while a replacement is active and assert the busy truck keeps its repeat setting.
- [ ] Run TimberHaulTests and confirm loss of service.
- [ ] Offer direct routes and optional extra trucks, per-truck results, repeat, quantities, estimated trips, group recall and map focus. Keep the processor and first truck atomic.
- [ ] Run TimberHaulTests and FleetTests. Expect success with old individual orders.
- [ ] Commit shared assignments.

### Task 4: Fair single track and docks

**Files** — World/Vehicles/VehicleSystem.Traffic.cs, World/Vehicles/VehicleSystem.cs, World/Cargo/ForestryLogistics.Fleet.cs, tests/RoadTrafficTests.cs.

**Interfaces** — PlanTraffic() uses the existing TrafficLimit and a terrain classification callback. Record reason, tile, blocking vehicle and waiting time on the vehicle.

- [ ] In RoadTrafficTests assert one oncoming rig waits before narrow entry and both eventually leave. Check a short intermediate gap, same dock and blocked exit.
- [ ] Run RoadTrafficTests and confirm conflicting entry.
- [ ] Allocate narrow runs and bays from one traffic snapshot. Use elapsed wait then stable ID, protect exits and retain the bend and crossing rules.
- [ ] Run RoadTrafficTests and RoadTrafficTrackTests, including the 12-truck crossing.
- [ ] Commit traffic arbitration.

### Task 5: Bypasses and road upgrades

**Files** — World/Vehicles/{VehicleSystem.Traffic,VehicleRoadRoute}.cs, World/Cargo/ForestryLogistics.Navigation.cs, World/RoadNetworkPlan.cs, game/UI/DepotPanel.cs, tests/{RoadTrafficTests,TransportNetworkTests,RoadNetworkPlanTests}.cs.

**Interfaces** — Consume Task 4 blockage state in RefreshTruckNavigationWork and Task 2 route replacement. Use existing road preview and steering.

- [ ] Assert a stationary breakdown on a wide straight is passed only with clear opposing space. Assert a bypass lowers waiting and a severed route conserves cargo.
- [ ] Run the new cases and confirm the stopped queue.
- [ ] Reserve passing space through re-entry, steering with LaneSample. Compare valid alternatives after 5 s using normalized delays, 10 s cooldown and 15% benefit. Show location and route improvement in existing map and road tools.
- [ ] Run RoadTrafficTests, TransportNetworkTests and RoadNetworkPlanTests. Check continuity and no forced construction.
- [ ] Commit avoidance and rerouting.

### Task 6: Persistence and sustained traffic

**Files** — World checkpoint capture and restore, tests/{RoadTrafficTests,RoadTrafficTrackTests,ManagementInvestmentTests}.cs and ForesTycoon.Diagnostics/TrafficRuleBenchmark.cs.

**Interfaces** — Persist Task 2 load and Task 4–5 decisions in vehicle state with legacy defaults. Rebuild derived indices.

- [ ] Compare uninterrupted and restored loading, waiting and passing. Assert.Equal on route and positions and Assert.InRange(Math.Abs(balance), 0, .01) on cubic metres.
- [ ] Run regression cases, reproduce lost state.
- [ ] Save and restore non-derived fields, verify replay and old snapshots. Measure p95 tick, waiting, re-plans and delivered volume for 3, 12 and 40 vehicles.
- [ ] Run the checkpoint and traffic cases and compare the measurements.
- [ ] Commit persistence and measurement.

## Final verification

Run `dotnet build ForesTycoon.sln -c Release -warnaserror`, the complete Release tests, editor coverage, smoke checks, rule audit and `git diff --check`. Record any limitation of the actual measurements.
