# Timber routes implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [x]`) syntax for tracking.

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

- [x] Reproduce four invalid goals in MissionTests, including a removed stock. Assert.Throws<InvalidDataException> on project validation, retain a repairable draft, valid stock and negative balance.
- [x] Run MissionTests and EstateGoalTests. Confirm validation fails to catch the examples.
- [x] Share target checks with metric edits, validate references for publication and export. Label sandbox actions, make the silent preview test independent of audio, align the demo goal with aggregate receipts.
- [x] Run MissionTests, EstateGoalTests, ProjectWorkflowTests and validate five scenes. Expect success.
- [x] Commit the checked project pipeline.

### Task 2: Legal cargo and independent return

**Files** — World/Cargo/ForestryLogistics.{Behaviors,Navigation,Fleet,Orders}.cs, World/Cargo/{TimberHaul,IndustryFreight}.cs, World/Vehicles/VehicleSystem.cs, tests/ManagementInvestmentTests.cs.

**Interfaces** — Extend TruckJourneyWork and its TruckJourney result with float Load. Feed explicit cargo to TruckPathWork. Expose planned load in TimberHaulPreview and bound the existing loader.

- [x] Add ManagementInvestmentTests with 22 m³ at 147, mill 195. Assert.Equal(new[]{10f,10f,2f}, loads) under a 10 m³ limit. Cover 22 unrestricted, deny-all, empty stock and revalidation.
- [x] Run the new test and observe the 22 m³ violation.
- [x] Check empty approach, largest legal positive cargo (exact then tenths), empty return and changed permissions using the same sliced path queries. Share route replacement geometry and dock checks. Bound withdrawal and departure, preserve custom rules, value and grades.
- [x] Run ManagementInvestmentTests, FleetTests, TimberHaulTests and TransportNetworkTests. Check no missing or duplicated stock.
- [x] Commit legal journeys.

### Task 3: Shared A–B assignments

**Files** — World/Cargo/TimberHaul.cs, game/App/Viewport.TimberHaul.cs, game/UI/{TimberHaulDraft,DepotPanel}.cs, tests/TimberHaulTests.cs.

**Interfaces** — Group existing FleetTruck assignments by source and canonical destination. Use Task 2 previews, HaulInService(TimberHaulOrder) and existing world commands.

- [x] Cover reassignment, a busy third truck and first truck recalled. Assert.True(logistics.HaulInService(order)) while a replacement is active and assert the busy truck keeps its repeat setting.
- [x] Run TimberHaulTests and confirm loss of service.
- [x] Offer direct routes and optional extra trucks, per-truck results, repeat, quantities, estimated trips, group recall and map focus. Keep the processor and first truck atomic.
- [x] Run TimberHaulTests and FleetTests. Expect success with old individual orders.
- [x] Commit shared assignments.

### Task 4: Fair single track and docks

**Files** — World/Vehicles/VehicleSystem.Traffic.cs, World/Vehicles/VehicleSystem.cs, World/Cargo/ForestryLogistics.Fleet.cs, tests/RoadTrafficTests.cs.

**Interfaces** — PlanTraffic() uses the existing TrafficLimit and a terrain classification callback. Record reason, tile, blocking vehicle and waiting time on the vehicle.

- [x] In RoadTrafficTests assert one oncoming rig waits before narrow entry and both eventually leave. Check a short intermediate gap, same dock and blocked exit.
- [x] Run RoadTrafficTests and confirm conflicting entry.
- [x] Allocate narrow runs and bays from one traffic snapshot. Use elapsed wait then stable ID, protect exits and retain the bend and crossing rules.
- [x] Run RoadTrafficTests and RoadTrafficTrackTests, including the 12-truck crossing.
- [x] Commit traffic arbitration.

### Task 5: Bypasses and road upgrades

**Files** — World/Vehicles/{VehicleSystem.Traffic,VehicleRoadRoute}.cs, World/Cargo/ForestryLogistics.Navigation.cs, World/RoadNetworkPlan.cs, game/UI/DepotPanel.cs, tests/{RoadTrafficTests,TransportNetworkTests,RoadNetworkPlanTests}.cs.

**Interfaces** — Consume Task 4 blockage state in RefreshTruckNavigationWork and Task 2 route replacement. Use existing road preview and steering.

- [x] Assert a stationary breakdown on a wide straight is passed only with clear opposing space. Assert a bypass lowers waiting and a severed route conserves cargo.
- [x] Run the new cases and confirm the stopped queue.
- [x] Reserve passing space through re-entry, steering with LaneSample. Compare valid alternatives after 5 s using normalized delays, 10 s cooldown and 15% benefit. Show location and route improvement in existing map and road tools.
- [x] Run RoadTrafficTests, TransportNetworkTests and RoadNetworkPlanTests. Check continuity and no forced construction.
- [x] Commit avoidance and rerouting.

### Task 6: Persistence and sustained traffic

**Files** — World checkpoint capture and restore, tests/{RoadTrafficTests,RoadTrafficTrackTests,ManagementInvestmentTests}.cs and ForesTycoon.Diagnostics/TrafficRuleBenchmark.cs.

**Interfaces** — Persist Task 2 load and Task 4–5 decisions in vehicle state with legacy defaults. Rebuild derived indices.

- [x] Compare uninterrupted and restored loading, waiting and passing. Assert.Equal on route and positions and Assert.InRange(Math.Abs(balance), 0, .01) on cubic metres.
- [x] Run regression cases, reproduce lost state.
- [x] Save and restore non-derived fields, verify replay and old snapshots. Measure p95 tick, waiting, re-plans and delivered volume for 3, 12 and 40 vehicles.
- [x] Run the checkpoint and traffic cases and compare the measurements.
- [x] Commit persistence and measurement.

## Final verification

Run `dotnet build ForesTycoon.sln -c Release -warnaserror`, the complete Release tests, editor coverage, smoke checks, rule audit and `git diff --check`. Record any limitation of the actual measurements.

## Kipróbálás

A **Faanyagfuvar** eszközben válaszd az **A–B járat sarangról** gombot. Jelöld ki a két helyet a térképen vagy a listából. A **Gépek kiválasztása** alatt válassz egy vagy több kamiont. Ellenőrizd a tételt és az **Állandó járat** kapcsolót, majd indítsd el a fuvart. A járatot az áttekintésben lehet kibontani. A **Térképen** gomb a fennakadást vagy a járművet mutatja. A **Mind haza** az adott járat autóit hívja vissza. A rakott autó még leadja a fát.

A járat a ténylegesen hozzárendelt autókat összesíti. Az ott megjelenő átadásból egy hazatért autó korábbi teljesítménye kiesik. A birtok átvételi adatai megmaradnak. A sofőr a teljes lehetséges tételt próbálja elsőként, utána 0,1 m³-es lépésekben keres kisebb, engedélyezett rakományt. A szerkesztett szabályok ennél keskenyebb engedélyezett tartományai kimaradhatnak.

### Próbapálya és mérés

A gyökérkönyvtárból egy Release-fordítás után futtatható.

```powershell
dotnet ForesTycoon.Diagnostics/bin/Release/net8.0/ForesTycoon.Diagnostics.dll --export-traffic-track artifacts/harom-kamion.project.json
dotnet ForesTycoon.Diagnostics/bin/Release/net8.0/ForesTycoon.Diagnostics.dll --haul-benchmark
```

A projektben 80 m³ készlet és friss kitermelés szolgál ki két üzemet. A terheléspróbához mindkét sarang további 1000 m³-t kap. A három flotta ugyanabból a mentésből indul. A mérés 1800 szimulációs lépést fed le, grafika nélkül. A várakozás a járműórák szerinti összeg. Az útvonalváltás a ténylegesen alkalmazott kerülőket számolja.

| Kamion | Lépésidő p95 | Összes várakozás | Útvonalváltás | Üzemi átvétel |
| ---: | ---: | ---: | ---: | ---: |
| 3 | 3,717 ms | 176,3 s | 0 | 264,44 m³ |
| 12 | 0,991 ms | 2336,3 s | 0 | 264,44 m³ |
| 40 | 1,119 ms | 9056,3 s | 0 | 264,44 m³ |

Mindkét üzem kapott fát a mérés második felében is. A rövid rakodói bekötés miatt ezen a pályán a többletkamionok elsősorban a várakozást növelték. A lépésidő egy helyi futás eredménye. A kényszerű kerülőt külön, lezárt útvonalas teszt ellenőrzi.

A 2026. december 15-i Release-változat mind a 2407 tesztje átment. Egy további 7200 lépéses próbában 40 kamionnal, sarangonként 2000 m³ többletkészlettel, az 1300. lépésnél mentettük a világot. Visszatöltés után a teljesített mennyiség, a járműpozíciók és a működési költségek minden lépésben egyeztek. A végső famérleg eltérése abszolút értékben 0,000037 m³ volt. Külön próbában egy 12 m³-t vivő kamion és pótkocsija helyzete kikerülés közben mentve is megegyezett az üzemig.

A `forestycoon-simulation/2026-12-15.1` előtti támogatott pillanatképek betölthetők. A régi szabályverzióhoz tartozó későbbi lépések visszajátszását a motor elutasítja.
