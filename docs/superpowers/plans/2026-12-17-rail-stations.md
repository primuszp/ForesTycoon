# Rail Stations at Any Facility Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A rail station can be built next to a landing, any industry, the depot (telephely) or a forest compartment. A depot train keeps its plant supplied and takes the plant's product back for sale.

**Architecture:** `RailLine.From/To` stay facility tiles. The facility on the tile gives the role. A stack or a compartment-placed stack is a wood origin. A depot is a supply origin. Any industry is a destination. `RebuildServices` pairs each origin with a destination it can serve. `AdvanceTrain` branches on the origin kind. The depot leg reuses the truck contract rules for purchase cost, storage limit, payout and `InTransit`.

**Tech Stack:** C# .NET 8, xUnit (ForesTycoon.Tests), ImGui HUD.

**Spec:** docs/superpowers/specs/2026-12-17-rail-stations-design.md

## Global Constraints

- Player-facing text is Hungarian.
- Old saves must load unchanged and their wood trains must behave as before. `RailCheckpoint` gets one new optional field, `string Supply`, written only when non-null (`JsonIgnore(WhenWritingNull)`).
- A train carries only supplies the plant `Accepts()`: Labour, Kaolin, Chemicals, Coal or ConstructionMaterials, never Food or Export. It never fills a supply past `industry.storageLimit`, counting `InTransit`.
- `InTransit(mill, cargo)` counts supply on rail trains as well as trucks.
- Train size is `RailService.Capacity` (12) units for supplies and for products.
- Block reservation, barriers and the crossing hold apply to every train unchanged.
- Commits carry no Co-Authored-By trailer and no Claude attribution.
- Tests: run focused filters only (`--filter "FullyQualifiedName~ForestRail"` plus the tests you add). Never run the full suite; keep each run under ~6 minutes.

## Review Focus

1. A depot train standing at a plant whose storage filled while it travelled: it must unload only what fits and must not crash. Tested in Task 3.
2. A plant that is under construction gets ConstructionMaterials first and nothing else until built. Tested in Task 3.
3. A wood train must not pair with a plant that accepts no wood, such as a coal-only power plant. A depot train must pair with it. Tested in Task 2.
4. An old save with a wood train mid-trip loads and continues identically. Tested in Task 4.
5. Trucks and trains supplying the same plant must not overfill it together. Tested in Task 3.

---

### Task 1: Stations next to any facility

**Files:**
- Modify: `ForesTycoon.Simulation/World/Cargo/ForestryLogistics.Track.cs` (`StationTargets`, `PlanStation`)
- Modify: `ForesTycoon.Simulation/World/Cargo/ForestryLogistics.Fleet.cs` (add `DepotAt`)
- Modify: the code that applies a station edit (find where `RailPlan.Edit` with a station is executed) so a compartment station places its stack.
- Test: `ForesTycoon.Tests/ForestRailTests.cs`

**Interfaces:**
- Produces: `internal Depot DepotAt(int tile)`, which returns the depot whose `Footprint` contains `tile`, or null. `StationTargets` returns these, each as the facility's canonical tile:
  - For a free From end: stacks (as today), depots (`Depot.TileId`) and compartment tiles where a stack may be placed.
  - For a free To end: any industry (`MillAt(t).TileId`) that accepts wood, accepts any supply in the allowed list, or is exportable (`Recipe.Exportable`).
- `PlanStation(endpoint, facility)` with a compartment tile yields a plan whose From is that tile. Applying the plan places a stack there first. If the stack cannot be placed, nothing is built and Status is "Ide nem rakható sarang.".
- The no-target message becomes "A pályavég mellé rakodó, telephely, erdőrészlet vagy ipari üzem kell."

- [ ] **Step 1: Write failing tests**
  - `StationCanServeDepot`: a free track end next to the depot gives `PlanStation(end, depotTile).Problem == null` and `.From == depot.TileId`.
  - `StationCanServeAnyIndustry`: a coal-only power plant (Works built, `Recipe.Wood == 0`) is offered as a To target.
  - `CompartmentStationPlacesALanding`: a free end next to a compartment tile. After the plan is built, `StackAt(tile) != null`, and the track's From is that tile.
  - `StationNeedsAFacility`: with no facility next to the end, the problem equals the new message.
- [ ] **Step 2: Run them and see them fail** (`--filter "FullyQualifiedName~ForestRail"`).
- [ ] **Step 3: Implement.** Keep the NearRail junction and crossing checks unchanged. A compartment stack tile must satisfy `CanPlaceStack`, except that the adjacent rail end counts as access in place of a road or trail.
- [ ] **Step 4: Run the rail filter and see it pass.**
- [ ] **Step 5: Commit** with the message "Build rail stations at depots, any industry and forest compartments".

### Task 2: Services pair origins with the plants they can serve

**Files:**
- Modify: `ForesTycoon.Simulation/World/Cargo/ForestryLogistics.RailNetwork.cs` (`RebuildServices`)
- Test: `ForesTycoon.Tests/ForestRailTests.cs`

**Interfaces:**
- Consumes: `DepotAt` (Task 1).
- Produces: `internal bool SuppliesPlant(RailService s) => DepotAt(s.From) != null;`. Task 3 uses it to branch.
- The pairing rule:
  - A stack origin pairs only with receiving ends whose mill accepts wood.
  - A depot origin pairs with any receiving industry end.
  - The service keeps its destination while it is reachable (the existing `mills` and `service.To` logic), and otherwise takes the nearest by `TraceRail`.

- [ ] **Step 1: Failing tests**
  - `WoodTrainSkipsAPlantThatTakesNoWood`: a landing and a coal-only power plant on one track produce no service.
  - `DepotTrainServesAnyPlant`: a depot and the same power plant produce one service with From equal to the depot tile and To equal to the plant tile.
  - `DepotAndLandingShareTheTrunk`: a landing to the sawmill and a depot to the paper mill on a shared trunk produce 2 services with the expected To values, and `SharedRailTile` is true on the trunk.
- [ ] **Step 2: Run and see them fail.**
- [ ] **Step 3: Implement** by filtering the `receiving` goal per origin kind.
- [ ] **Step 4: Run and see them pass**, including all existing ForestRail tests.
- [ ] **Step 5: Commit** with the message "Pair depot trains with any plant and wood trains with wood plants".

### Task 3: Depot trains carry supplies out and products back

**Files:**
- Modify: `ForesTycoon.Simulation/World/Cargo/ForestryLogistics.Railway.cs` (`AdvanceTrain`)
- Modify: `ForesTycoon.Simulation/World/Cargo/ForestryLogistics.RailNetwork.cs` (`RailService`: add `internal IndustrySupply? Supply;`)
- Modify: `ForesTycoon.Simulation/World/Cargo/IndustryFreight.cs` (`InTransit` also counts trains: services with `Supply == cargo`, `To == mill` and `Cargo > 0`)
- Test: `ForesTycoon.Tests/ForestRailTests.cs`

**Interfaces:**
- Consumes: `SuppliesPlant` (Task 2). Existing helpers: `Sawmill.Accepts`, `SupplyLevel`, `Restock`, `Works.MaterialNeeded`, `Output`, `Shipped`, `Payout`, `InTransit`, `Gameplay.Evaluate("industry.storageLimit")` and `Gameplay.Evaluate("industry.purchaseCost", units, (int)cargo)`.
- Behaviour, at the origin with `Cargo == 0`:
  1. Pick the cargo. If `Works.MaterialNeeded > 0`, ConstructionMaterials, at most `MaterialNeeded − InTransit`. Otherwise the accepted supply with the lowest `SupplyLevel + InTransit`; ties go in `IndustrySupply` enum order.
  2. Units = min(Capacity, storageLimit − level − InTransit). Load only if units ≥ 1.
  3. Pay the purchase cost into `RunningCosts` and the mill's `Accounts.Purchases`, set `Value` to that cost, and dwell 1.5.
- At the plant:
  - Restock with only the units that fit now. The rest stays on board and goes back.
  - Then load the product: min(Capacity, `Output − Shipped`), counting it as shipped only on arrival at the depot. Set `Value = Payout(plant, units)` and set `Supply` to null.
  - Return. The return leg follows the same Running/Returning rules as the wood train.
- Back at the depot: add `Income += Value`, `plant.Shipped += Cargo` and `Accounts.Sales`. Leftover supply is dropped. Reset `Cargo` and `Value`.
- A wood service (stack origin) keeps its exact current code path.

- [ ] **Step 1: Failing tests** (use a paper mill or a power plant with `Works` built)
  - `DepotTrainDeliversTheScarcestSupply`: coal 0 and kaolin 5 give a coal delivery. Its purchase cost is charged once.
  - `DepotTrainNeverOverfills`: the level is near the limit. The train carries only the gap, and with no gap it does not leave.
  - `PlantUnderConstructionGetsMaterialsFirst`.
  - `TrainBringsProductBackForSale`: with Output − Shipped ≥ 12, the return leg sells 12 units, and Income rises by `Payout` on arrival.
  - `TrucksAndTrainsDoNotOverfillTogether`: with a train en route, `SupplyIndustryWork` for the same cargo is refused once the train's load fills the store.
  - `StoreFilledDuringTripUnloadsOnlyWhatFits`.
- [ ] **Step 2: Run and see them fail.**
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run the ForestRail filter plus `IndustryFreight` and `ForestIndustry` tests, and see them pass.**
- [ ] **Step 5: Commit** with the message "Run depot trains that supply plants and sell their products".

### Task 4: Save and load

**Files:**
- Modify: `ForesTycoon.Simulation/World/Persistence/WorldCheckpointData.cs` (`RailCheckpoint` gets `[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string Supply = null`)
- Modify: `ForesTycoon.Simulation/World/Cargo/ForestryLogistics.Railway.cs` (capture and restore)
- Modify: `ForesTycoon.Simulation/World/Persistence/LogisticsCheckpoint.cs` if a guard there assumes a stack origin

**Interfaces:**
- Restore accepts `From` as a stack tile or a depot `TileId`, with one train per origin.
- `Supply` must parse to an allowed supply and is only allowed with `Cargo > 0` on a depot service. `Grades` must be default for a depot service.
- A depot service carrying product is `Returning` with `Cargo > 0` and `Supply` null. The guard `(!line.Returning || line.Cargo == 0)` must allow this only for depot services.

- [ ] **Step 1: Failing tests**
  - `DepotTrainSurvivesReloadMidTrip`: once outbound with supply and once returning with product. Reload, and position, cargo, supply and value are equal, and the trip completes.
  - `OldWoodSaveIsByteIdentical`: the save of a wood-only world contains no `"Supply"`.
  - `ForgedSupplyIsRejected`: Supply set on a stack-origin line, or Food, makes the load throw.
- [ ] **Step 2: Run and see them fail.**
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run the ForestRail and WorldLifecycle filters and see them pass.**
- [ ] **Step 5: Commit** with the message "Save depot trains and their cargo".

### Task 5: HUD text

**Files:**
- Modify: `ForesTycoon/App/Viewport.Railway.cs` (empty-state hint at line ~112, `StationName`, `DrawRailService`)
- Modify: `ForesTycoon/UI/TimberHaulDraft.cs` only if it breaks on a depot origin (it filters by `StackAt`)

**Interfaces:**
- Station picker names: "Telephely", the industry `Kind.Label()` and "Erdőrészlet {number}" for a compartment tile before its stack exists.
- The service row for a depot train reads "{supply label} → {plant label}" outbound and "{product} → telephely" returning. Supply labels: Munkaerő, Kaolin, Vegyszer, Szén, Építőanyag.
- The empty-state hint: "Húzd meg a sínpályát. Az egyik végére rakodó, telephely vagy erdőrészlet mellé, a másikra ipari üzem mellé kell állomás."

- [ ] **Step 1:** Implement. These are ImGui strings with no unit test, but build the game (`dotnet build ForesTycoon -c Release`).
- [ ] **Step 2: Commit** with the message "Name depot and compartment stations in the rail HUD".
