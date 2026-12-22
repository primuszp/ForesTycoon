# Rail Network Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Rails in proportion to the one-lane road, barrier-protected level crossings, and a shared rail network with switches and diamonds that trains use safely.

**Architecture:** Built track stays a list of pieces (`RailLine.Tiles` + stations at its ends). The map's `railEdges` union forms the rail graph; a switch is a rail tile with 3 edges, a diamond a straight 4-edge tile. Train services are derived from the graph (landing station → nearest receiving station) and move under tile-run reservation. Level crossings are road tiles that also carry perpendicular rail edges; road traffic stops before a lowered barrier through the existing `VehicleSystem.PlanTraffic` limit mechanism.

**Tech Stack:** C# / .NET, xUnit (`ForesTycoon.Tests`), OpenTK immediate-style batches.

**Spec:** `docs/superpowers/specs/2026-12-17-rail-network-design.md`

## Global Constraints

- All player-facing text Hungarian, same tone as existing toasts/labels.
- Rail formation outer width = road surface width = 0.62 tile (`RoadSurfaceWidthFactor`).
- Barrier down while a train is within 2 tiles of the crossing (either side, along its route); road vehicles stop at `VehicleSystem.StopLine`.
- Network must stay a forest (no loops) — keeps routes unique and reservation deadlock-free.
- Existing saves (single-piece lines with both stations) must load unchanged; checkpoint record shape stays `RailCheckpoint`.
- Commits: no Claude attribution / Co-Authored-By trailer (user rule).
- Test command: `dotnet test ForesTycoon.Tests --filter "FullyQualifiedName~<Class>"`.

## Review Focus

1. A road vehicle broken down on a crossing — the train must stop before the crossing tile (safety over "trains never stop"). Test in Task 3.
2. A road built *across* an existing track (road drawn second) — same right-angle/straight/flat rules as rail drawn across road. Test in Task 2.
3. Demolishing a road through a crossing — rail bed and rail edges survive; demolishing is otherwise unchanged. Test in Task 2.
4. Adding a branch while a train is mid-route — its service keeps position and cargo if its route is unchanged, otherwise it resumes from the landing with its cargo. Test in Task 5.
5. Two trains meeting head-on on a shared single-track trunk — neither enters while the other holds it; both keep delivering over a long run. Test in Task 6.

---

### Task 1: Rail scale matches the road

**Files:**
- Modify: `ForesTycoon/Rendering/Scene/RailwayTrack.cs`, `ForesTycoon/Rendering/Scene/RailwayRenderer.cs`, `ForesTycoon/Terrain/Render/Terrain.RoadRender.cs` (make `RoadSurfaceWidthFactor` `internal`)
- Test: `ForesTycoon.Tests/RailwayRenderingTests.cs`

**Interfaces:** Produces `RailwayTrack.HalfFormation = .31f`, `RailwayTrack.HalfGauge = .1f`.

- [ ] Step 1: test `FormationIsAsWideAsTheRoad`: `Assert.Equal(Terrain.RoadSurfaceWidthFactor, 2 * RailwayTrack.HalfFormation, 3)` and that every geometry vertex of a straight 4-tile track lies within `HalfFormation + .03` tile of the centreline laterally (ignore station/shed boxes: build with `Geometry(true,false,false)`).
- [ ] Step 2: run, expect FAIL (`HalfFormation` missing).
- [ ] Step 3: cross-section values (tile units): crown half .23, shoulder half `HalfFormation` .31, bank toe sample .33 (was .16/.215/.23); fresh-stone bands at ±.16..±.22; sleeper half-length .2 (was .152); `HalfGauge` .1; distance post y .27. Rolling stock: textured scale Y 1.98→2.33; stand-in body/cab y extents ×1.18; timber row spacing ×1.18, stake y .14→.165; wheel y follows `HalfGauge`.
- [ ] Step 4: run class, PASS; run `RailwayRenderingTests`, `EditorRailwayTests` all PASS.
- [ ] Step 5: commit "Widen the rail formation to the road width".

### Task 2: Level crossing on the map

**Files:**
- Modify: `ForesTycoon.Map/Terrain/TerrainMap.Roads.cs`, `ForesTycoon.Simulation/World/Cargo/ForestryLogistics.Track.cs` (`FreeRailTile`), `ForestryLogistics.Railway.cs` (restore guard)
- Test: `ForesTycoon.Tests/ForestRailTests.cs`

**Interfaces:** Produces `TerrainMap.IsLevelCrossing(int id) -> bool` (road and rail edges both present), `TerrainMap.CanCrossRoad(int id, RoadEdge railEdges) -> bool`.

Rule for `CanCrossRoad`: road edges are exactly one straight pair (W|E or S|N in `RoadEdge` terms), rail edges are exactly the perpendicular pair, and the tile's locked surface is flat (all four locked corners equal). The same rule applies when a road step lands on a rail tile (`AnalyzeRoadPlacement` path) with roles swapped.

- [ ] Step 1: tests: `TrackCrossesStraightFlatRoadAtRightAngles` (road 3 tiles along U on flat map, rail stroke along V through the middle: plan has no Problem, after build `IsLevelCrossing(mid)`, `RoadCount` unchanged, save/load keeps it); `TrackCannotRunAlongOrTurnOnARoad` (parallel stroke and stroke that bends on the road tile → Problem, Obstacle = road tile); `RoadCanBeDrawnAcrossTrack` (rail first, then `BuildRoadTilePath` across → crossing); `RoadDemolitionThroughCrossingKeepsTrack`.
- [ ] Step 2: run, FAIL.
- [ ] Step 3: implement; `PlanSurfaces(rail:true)` on a road tile validates with `CanCrossRoad` and keeps the road's locked heights; `FreeRailTile` accepts a network tile only via `CanCrossRoad` (checked per step in `PlanTrack` with the step's edges, so the obstacle message is "Útat csak egyenes, sík szakaszon, derékszögben keresztezhet a sín."); restore guard accepts `IsLevelCrossing` tiles.
- [ ] Step 4: run `ForestRailTests`, `RoadNetworkPlanTests`, `RoadStrokeTests`, PASS.
- [ ] Step 5: commit "Let rails cross straight roads at grade".

### Task 3: Barrier logic and road traffic

**Files:**
- Create: `ForesTycoon.Simulation/World/Cargo/ForestryLogistics.Crossings.cs`
- Modify: `ForesTycoon.Simulation/World/Vehicles/VehicleSystem.Traffic.cs`, `ForesTycoon.Simulation/World/Cargo/ForestTransport.cs` (wiring next to `IsJunction`), `ForestryLogistics.Railway.cs` (`AdvanceTrain`)
- Test: `ForesTycoon.Tests/RoadTrafficTests.cs`, `ForesTycoon.Tests/ForestRailTests.cs`

**Interfaces:**
- Produces `ForestryLogistics.BarrierDown(int tile) -> bool` (any running service has the tile on its route within 2 tiles of `Position`, either direction), `ForestryLogistics.BarrierClosure(int tile) -> float` 0 open … 1 closed, eased at 1/s per tile in `Advance`, kept in `Dictionary<int,float>` (not saved; restarts from `BarrierDown`).
- Produces `VehicleSystem.IsBarrierDown : Func<int,bool>`; in `PlanTraffic`, after headway, for every approach with `From>=0` on a tile where it is true and `Distance >= StopLine - .01`: `Limit(truck, Distance - StopLine, "Sorompó", tile)`. A truck already inside the stop line drives on.
- `AdvanceTrain`: before moving into a crossing tile that holds a stopped/broken vehicle (`terrain.HasMobileObject` or the vehicle system's occupancy for that tile), hold at the previous tile boundary.

- [ ] Step 1: tests: `TruckStopsBeforeLoweredBarrier` (fleet with `IsBarrierDown = t => t == crossing`, truck stops with `TrafficReason == "Sorompó"` before the tile; lifting it lets it pass); `TruckInsideStopLineClearsCrossing`; `BarrierFollowsTrainDistance` (positions 0..end: `BarrierDown` true exactly within 2 tiles); `TrainWaitsForStalledTruckOnCrossing`.
- [ ] Step 2: run, FAIL.
- [ ] Step 3: implement.
- [ ] Step 4: run `RoadTrafficTests`, `RoadTrafficTrackTests`, `ForestRailTests`, PASS.
- [ ] Step 5: commit "Lower barriers for trains and stop road traffic at them".

### Task 4: Crossing visuals

**Files:**
- Modify: `ForesTycoon/Rendering/Scene/RailwayTrack.cs`, `ForesTycoon/Rendering/Scene/RailwayRenderer.cs`
- Test: `ForesTycoon.Tests/RailwayRenderingTests.cs`

**Interfaces:** Consumes `IsLevelCrossing`, `BarrierClosure`. `RailwayTrack` takes crossing tiles into account: no ballast, bank or sleepers on them; rails sit flush at road surface height with dark timber panels between and beside them (±`HalfGauge`±.04).

Per frame in `RailwayRenderer.Draw`, for each crossing tile on a drawn piece: two barrier posts on the road verges (diagonally opposite, right-hand side of each road approach), a red/white striped arm of length .55 tile rotated from vertical (open) to horizontal (closed) by `BarrierClosure`, and a light pair on each post alternating red at 1 Hz while closure > 0 (dark otherwise); St Andrew's cross board on the post.

- [ ] Step 1: test `CrossingTileHasNoBallastAboveRoad`: no vertex of the track mesh within the crossing tile is more than `.012 * tile` above road surface `TryGetRoadSurface`.
- [ ] Step 2: FAIL. Step 3: implement. Step 4: PASS + manual look in the app (crossing, train passing, arms close/open).
- [ ] Step 5: commit "Draw level crossings with barriers and lights".

### Task 5: Shared network — switches, diamonds, services

**Files:**
- Create: `ForesTycoon.Simulation/World/Cargo/ForestryLogistics.RailNetwork.cs`
- Modify: `ForestryLogistics.Railway.cs`, `ForestryLogistics.Track.cs`, `ForesTycoon.Map/Terrain/TerrainMap.Roads.cs`, `Persistence/LogisticsCheckpoint.cs`, `ForesTycoon/App/Viewport.Railway.cs`, `ForesTycoon/Rendering/Scene/RailwayRenderer.cs`, `RailwayTrack.cs`
- Test: `ForesTycoon.Tests/ForestRailTests.cs`

**Model change:**
- `Tracks : List<RailLine>` — every built piece; `RailLine.From`/`To` now mean "station at `Tiles[0]` / `Tiles[^1]`" on that piece. `UnfinishedTracks` and `Railways` are removed as stored lists.
- `Railways : List<RailService>` — derived. `RailService { int From (stack), To (mill), int[] Route; Running, Returning, Position, Value, Delivered, Dwell, Cargo, Grades }` (runtime fields move from `RailLine`). `RebuildServices()` runs after every build/station/restore: for each landing station BFS over rail tiles (`TerrainMap.GetRailNeighbours(int tile, Span<int>) -> int`, from `railEdges`) to the nearest receiving station; keep the previous service object by `From`. If the new `Route` equals the old one keep state; else keep cargo, set `Position = 0`, `Returning = false`.
- `AllTracks` → `Tracks` everywhere (renderer draws pieces; trains drawn from `Railways` using a `RailwayTrack` built for `Route`, cached by route).
- `PlanTrack(start,end,bend)`: start/end may be (a) a free piece end (join, as today), (b) an interior tile of a piece → switch: the tile keeps the piece's straight edges plus one new edge, must be flat-locked, the new stroke starts/ends there, or (c) crossed mid-stroke at right angles on a straight piece tile → diamond. A stroke that would connect two already-connected rail tiles is rejected ("A pálya nem zárható hurokká."). Switch/diamond tiles cannot be station ends.
- Checkpoint: one `RailCheckpoint` per piece; service runtime fields stored on the piece whose `From` is the landing. Old saves are exactly this shape. Restore guard: a tile may appear in several pieces only if it ends up a valid switch or diamond.
- UI: services list in the window ("Rakodó #x → Üzem #y" unchanged); preview label shows "Kitérő" / "Vágánykeresztezés" on junction tiles; station hint unchanged.

- [ ] Step 1: tests: `BranchJoinsMidTrackAsSwitch`, `StrokeAcrossTrackMakesDiamond`, `LoopIsRejected`, `TwoLandingsShareOneMillOverTrunk` (both services exist, routes share trunk tiles), `OldSingleLineSaveLoadsAsService` (existing checkpoint fixture/round-trip), `AddingBranchKeepsRunningTrainState` (Review Focus 4).
- [ ] Step 2: FAIL. Step 3: implement. Step 4: run whole `ForestRailTests`, `EditorRailwayTests`, `RailwayRenderingTests`, `ForestryLogisticsTests`, PASS.
- [ ] Step 5: commit "Turn railways into a shared network with switches and diamonds".

### Task 6: Block reservation on shared track

**Files:**
- Modify: `ForestryLogistics.RailNetwork.cs`, `ForestryLogistics.Railway.cs` (`AdvanceTrain`)
- Test: `ForesTycoon.Tests/ForestRailTests.cs`

**Interfaces:** `Dictionary<int, RailService> railReservations`; a tile is *shared* if it is on more than one service route. Rule (no hold-and-wait, hence deadlock-free on a forest): a train on an exclusive tile about to enter a shared tile must atomically reserve the whole contiguous shared run ahead in its travel direction; if any tile is held by another service it stops at the boundary (`Position` clamped to `i ± .5 ∓ .05`) and shows status "Vár a szabad pályára". Tiles are released once the train's rear (`Position ∓ 1`) has left them. A train that reverses at a shared terminal keeps its run until it is back on exclusive track. Reservations are rebuilt from positions on load (not saved).

- [ ] Step 1: tests: `TrainsNeverShareASharedTile` (two services over one trunk, 20 000 ticks, assert at every tick no shared tile within 1 tile of both trains' positions); `WaitingTrainProceedsAfterRelease`; `BothServicesKeepDelivering` (each `Delivered > 0` after the run, Review Focus 5).
- [ ] Step 2: FAIL. Step 3: implement. Step 4: run all rail test classes + full `dotnet test` once.
- [ ] Step 5: commit "Reserve shared track so trains never meet".
