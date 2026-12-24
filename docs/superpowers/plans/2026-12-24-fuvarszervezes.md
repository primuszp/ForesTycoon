# Fuvarszervezés Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Járművenkénti és vonalankénti éves mérleg, a gyűjtőlánc próbája és jelölése, feltártság és fuvareredmény az évzárón, torlódásjel a terepen.

**Architecture:** A `FleetTruck` és a `RailLine` egy `HaulLedger` értéket visz; a meglévő könyvelési pontok oda is írnak, az erdőév fordulója átlépteti. A felület (gépudvar-panel, évzáró, terepi címke) csak olvas.

**Tech Stack:** C# / .NET 8, xUnit, ImGui.NET.

**Spec:** `docs/superpowers/specs/2026-12-24-fuvarszervezes-design.md`

## Global Constraints

- Új mentésmező csak elhagyható (`JsonIgnore(Condition = WhenWritingDefault)`), a rekord végén, alapértékkel.
- Könyvelés a `ForesTycoon.Simulation`-ben, felület a `ForesTycoon/UI` és `ForesTycoon/App` alatt; `ArchitectureTests` zöld.
- A teljes tesztkészlet nem fut; csak `dotnet test ForesTycoon.Tests -c Release --filter "FullyQualifiedName~<osztály>"`.
- Zárásként `dotnet build ForesTycoon.sln -c Release -warnaserror` és `dotnet run --project ForesTycoon -c Release -- --smoke-test` 0-val.
- Commit Co-Authored-By sor nélkül.

## Review Focus

- Régi mentés mérleg nélkül: betölt, a mérleg nulláról indul (1. feladat tesztje).
- Saját üzem (papírgyár), ahol az átvétel nem eladás: az autó a fa könyv szerinti értékét kapja, a birtok bevétele nem nő (1. feladat).
- Sarangról sarangra hordó autó: bevétel 0, `Moved` nő, a listán nem piros (1. és 2. feladat).
- Út nélküli birtok: a feltártság 0, nem NaN (3. feladat tesztje).
- Hazahívott, parkoló autó: a mérlege megmarad a listán (1. feladat).

---

### Task 1: Járatmérleg a szimulációban és a mentésben

**Files:**
- Create: `ForesTycoon.Simulation/World/Cargo/HaulLedger.cs`
- Modify: `ForestryLogistics.Fleet.cs`, `ForestryLogistics.Stacks.cs`, `ForestryLogistics.cs` (`Deliver`), `ForestryLogistics.Railway.cs`, `Persistence/WorldCheckpointData.cs`, `Persistence/LogisticsCheckpoint.cs`, `SimulationWorld.Missions.cs`
- Test: `ForesTycoon.Tests/HaulLedgerTests.cs` (a `FleetTests.Build` mintájára saját kis jelenet, vagy `partial class FleetTests`)

**Interfaces — Produces:**
- `internal record struct HaulLedger(double Earned, double Cost, double Moved, double LastEarned, double LastCost, double LastMoved)` · `Profit`, `LastProfit`, `Closed()`.
- `FleetTruck.Ledger`, `RailLine.Ledger` (mezők).
- `ForestryLogistics.CloseHaulYear()`, `ForestryLogistics.LastHaulProfit` (a teherautók és vonalak `LastProfit` összege).
- `Receive(...)` visszatérése `double`: a könyvelt eladás, saját üzemnél a fa értéke, sarangnál 0.

- [ ] Teszt: `ATruckIsCreditedWhatItsDeliveryEarned` — autó sarangról malomba; `truck.Ledger.Earned == logistics.Income`, `Cost > 0`, `Moved == mill.Received`.
- [ ] Teszt: `TheYearTurnMovesThisYearToLastYear` — `CloseHaulYear()` után `Earned == 0`, `LastEarned` a korábbi.
- [ ] Teszt: `TheLedgerSurvivesASave` — `Capture()` → JSON → `Restore`; és mérleg nélküli `TruckCheckpoint` nulla mérleggel tölt.
- [ ] Megvalósítás; a költség a `ChargeTruckFuel`, a javítás és a szerviz könyvelésénél, a vonatnál az üzemanyagsornál nő.
- [ ] Tesztek zöldek; commit.

### Task 2: Gyűjtőlánc próbája és jelölése; „Járatok eredménye" lista

**Files:**
- Modify: `ForesTycoon/UI/DepotPanel.cs`
- Test: `ForesTycoon.Tests/HaulLedgerTests.cs`

- [ ] Teszt: `ATruckFeedsTheRailStationAndTheTrainTakesItToTheMill` — `TransportMotionTests.Railway` mintájára: második sarang úttal, autó `QueueSendVehicle`/`AssignTruck` a vasúti rakodó sarangjára, vonat az üzembe; `mill.Received > 0`, `line.Ledger.Earned > 0`, az autó `Ledger.Earned == 0` és `Moved > 0`.
- [ ] `DepotPanel.Draw`: „Járatok eredménye" fa; sorok `Profit` szerint csökkenően; autó: `#id · idén {Profit} eFt · tavaly {LastProfit} eFt · {Moved} m³`; csak sarangra hordó autó: `gyűjtőjárat · költség {Cost} eFt`; veszteséges sor `HudTheme.Bad`. A munkára küldés célsarangja mellé `· kisvasút → üzem`, ha `Railways.Exists(r => r.From == target.Tile)`.
- [ ] Commit.

### Task 3: Feltártság és fuvareredmény az évzárón

**Files:**
- Modify: `ForestryLogistics.Overland.cs` (`internal double OpeningDensity()` — fm/ha: hálózati csempék × `MetresPerTile()` / nem vizes csempék területe hektárban; 0, ha nincs szárazföld), `ForesTycoon/App/EstateStakes.cs` (`YearReview` két új mezője a végén), `ForesTycoon/App/Viewport.YearReview.cs`
- Test: `HaulLedgerTests.cs`, `EstateStakesTests.cs` ha a rekord konstruktora ott szerepel

- [ ] Teszt: `OpeningDensityIsRoadMetresPerHectare` — a `FleetTests` jelenet útjára a csempeszámból számolt érték; út nélkül 0.
- [ ] Megvalósítás, két `Row` az évzárón: „Feltártság" `0.# fm/ha`, „Fuvar eredménye" `N0 eFt` (zöld/piros).
- [ ] Commit.

### Task 4: Torlódásjel a terepen

**Files:**
- Modify: `ForesTycoon/App/Viewport.Hud.cs` (a követett fa címkéje mellett, ugyanabban a rajzolási körben)

- [ ] Minden `world.Logistics.Trucks` autóra, ahol `Vehicle?.RoadDelay == true`: `PlaceWorldLabel(v.TrafficTile, $"Fennakadás · {v.TrafficReason} · {v.TrafficWait:0} s", SelectionStyle.Amber, out _)`; csempénként egy címke.
- [ ] Build, smoke-test, commit.
