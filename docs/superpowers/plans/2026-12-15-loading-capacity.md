# Loading capacity implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal** — More delivered timber from additional trucks and a legible way to diagnose, expand and measure a landing.

**Architecture** — Keep one road network, reservation pass, route scorer, receipt path and renderer. Feed the HUD from completed simulation ticks.

**Tech Stack** — .NET 8, C#, xUnit, OpenTK and ImGui.

**Spec** — [Jóváhagyott terv](../specs/2026-12-15-loading-capacity-design.md)

## Global Constraints

- No new dependencies. Preserve custom rules, cargo bands, trailer motion, industry, commands, editor and snapshot import. Keep Hungarian UI.
- World = ForesTycoon.Simulation/World, tests = ForesTycoon.Tests, game = ForesTycoon.
- Run each group with `dotnet test ForesTycoon.Tests -c Release --filter FullyQualifiedName~RoadTraffic` or the named fixture. Run benchmarks with `dotnet run --project ForesTycoon.Diagnostics -c Release -- --haul-benchmark`.

## Review Focus

- A short link may need exclusive passage even after the loading tile clears.
- A waiting empty rig must let delivery through, including a forwarder.
- Two approaches may lead to one bay. Road pricing or occupancy can change after preview.
- A departing truck cannot create negative receipts. Selection and zoom cannot advance time.
- Checkpoint during a queue must preserve priority, grades and money.

### Task 1 — Release usable approaches

**Files** — World/Vehicles/VehicleSystem.{RightOfWay,Traffic}.cs, tests/RoadTraffic{Track,}Tests.cs.

**Interfaces** — Keep ReserveRoadSpace() and the common per-tile requests.

- [ ] Add a short approach case with `Assert.True(second.CargoAmount > 0)` before the first rig returns. Preserve the existing adjacent crossing and opposing convoy cases.
- [ ] Run RoadTraffic tests, expect premature waiting.
- [ ] Gate entry on actual clearance, including the first safe stopping point past turns, retaining right of way and priority.
- [ ] Run RoadTraffic tests and unchanged control. Both mills must progress after tick 900.
- [ ] Commit the reservation fix.

### Task 2 — Choose available access and build it

**Files** — World/Cargo/ForestryLogistics.{Navigation,Fleet,Machines}.cs, World/Vehicles/VehicleSystem.RightOfWay.cs, World/RoadNetworkPlan.cs, game/App/Viewport.{RoadBuffers,TimberHaul}.cs, tests/{RoadNetworkPlan,RoadTrafficTrack,Fleet}Tests.cs.

**Interfaces** — Use DestinationDocks(int), TruckJourneyWork, RerouteTruckWork, RoadNetworkPlan.Inspect and QueueRoadPath. Expose candidates by endpoint and whether adding a bay.

- [ ] Test simultaneous demands, `Assert.NotEqual(first.Route[0], second.Route[0])` on independent bays. Check same tile remains exclusive. Test empty and full exchange with a forwarder, stale road estimate and cancellation.
- [ ] Observe contention and missing preview in focused tests.
- [ ] Share access scoring and final physical arbitration. Keep permitted load first, penalize committed approaches, switch active routes at 15% advantage after 5 s with 10 s cooldown. Preserve a displaced empty truck's order.
- [ ] Use existing road tool with endpoint candidates, projected access and cost, confirmation and revalidation. Test the groups above plus TimberHaulTests.
- [ ] Commit access and construction.

### Task 3 — Prove throughput

**Files** — ForesTycoon.Desktop/Diagnostics/RoadTrafficTrack.cs, ForesTycoon.Diagnostics/TrafficRuleBenchmark.cs, tests/RoadTrafficTrackTests.cs.

**Interfaces** — Extend the same Create/AddTraffic fixture with road upgrades and RunHauls comparison.

- [ ] Add `Assert.True(upgraded12 >= Math.Max(upgraded3, original12) + 25)` over 1800 ticks, with 1000 m³ added per stack. Assert both mills progress.
- [ ] Confirm the original layout misses the target.
- [ ] Build real connections, record wait reasons, reroutes, simultaneous loading and per-mill deliveries for 3/12/40. Resolve any remaining bottleneck in shared movement.
- [ ] Run benchmark and tests. Preserve 264.44 m³ control within 0.01 m³.
- [ ] Commit reproducible evidence.

### Task 4 — Render and compare

**Files** — World/SimulationWorld.Tick.cs, World/Cargo/ForestryLogistics.Fleet.cs, game/UI/DepotPanel.cs, game/App/Viewport.TimberHaul.cs, game/Terrain/Render/Terrain.{OrderOverlay,RoadRender}.cs, tests/TimberHaulTests.cs.

**Interfaces** — Shared A–B membership and selected route samples at tick publication. Reuse DrawHauls, BuildTimberHaulOverlay and DrawOrderOverlay.

- [ ] Test `Assert.Equal(1800, window.Samples)`, no negative receipts on recall, scope and queue counts.
- [ ] Run TimberHaulTests, expect missing data.
- [ ] Connect selection, network and estate views, accurate labels and obstacle focus, adjacent 1800-step windows. Draw road material details, loading equipment, legible vehicles, arrows and hatched queues using shared visible geometry.
- [ ] Run tests and inspect 1280 × 720 and 1920 × 1080 captures and render cost.
- [ ] Commit presentation.

### Task 5 — Save and long run

**Files** — World/Persistence/{WorldSaveData,WorldCheckpointData,LogisticsCheckpoint}.cs, tests/RoadTrafficTrackTests.cs, ForesTycoon.Diagnostics/TrafficRuleBenchmark.cs.

**Interfaces** — Existing Save/Load, runtime rules and checkpoint defaults.

- [ ] Test snapshot import, rejection of earlier replay tails, `Assert.Equal(original.DeliveredTimber, restored.DeliveredTimber)` and positions, priority, fuel and income across waiting and loading.
- [ ] Verify missing state or version fails first.
- [ ] Persist only new non-derived decisions and bump simulation rules.
- [ ] Run 7200 steps with 40 rigs and 2000 m³ extra per stack. Require balance error ≤ 0.01 m³, full Release tests, editor and road smoke checks, independent review.
- [ ] Commit verified results.
