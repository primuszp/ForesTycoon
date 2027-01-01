# Gazda a szimulációban Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [x]`) syntax for tracking.

**Goal:** Minden telephelynek, gépnek, rakodónak, vágásnak és saját üzemnek legyen gazdája, külön pénzzel és fejlődési fával, úgy, hogy egy birtokkal semmi ne változzon.

**Architecture:** A `ForestryLogistics` egy `Estates` listát kap; a 0. a játékos. A pénz, a fejlődési fa és az állapotsor az éppen cselekvő birtoké (`Acting`), ezért a mai `Balance`, `Income`, `Expenses`, `CanAfford`, `Status` hívások változatlanul maradnak. A parancs végrehajtása és a gépek léptetése előtt állítjuk be; két munkaszelet között mindig a játékos az `Acting`, így a felület sosem lát idegen pénzt.

**Tech Stack:** C# / .NET 8, xUnit.

**Spec:** docs/superpowers/specs/2027-01-01-konkurens-erdeszet-design.md (1. lépés)

## Global Constraints

- A játékban semmi sem változik: nincs új gomb, a mai tesztek módosítás nélkül átmennek.
- Régi mentés és parancsnapló betöltődik; a hiányzó gazda a játékos (0).
- Ágon: `konkurens-erdeszet`; commit angolul, társszerző nélkül; push és beolvasztás nincs.
- Erdészház, erdőrészlet, vadkerítés, vadgazdálkodás, kisvasút és tűzoltó ebben a kiadásban csak a játékosé.

## Review Focus

- Egy félbehagyott képkocka közben olvasott egyenleg: mindig a játékosé.
- Rivális gépének üzenete („megjavítva”, „elakadt”) nem írja felül a játékos állapotsorát.
- Két cég rakodója egymás mellett: a teherautó és a brigád csak a sajátját látja.
- Idegen gép vagy üzem azonosítójával adott parancs: elutasítás, pénzmozgás nélkül.
- Mentés két birtokkal, betöltés, folytatás: ugyanaz az eredmény.

---

### Task 1: Birtok és saját pénz

**Files:** Create `ForesTycoon.Simulation/World/Estate.cs`, `ForesTycoon.Tests/EstateTests.cs`; Modify `SimulationWorld.cs`, `.State.cs`, `.Development.cs`, `.Missions.cs`, `.Tick.cs`, `.CommandWork.cs`, `.Publication.cs`, `Cargo/ForestryLogistics.cs`, `Cargo/ForestryLogistics.Stacks.cs`, `.Machines.cs`, `.Fleet.cs`, `Cargo/IndustryFreight.cs`.

**Interfaces — Produces:**
- `sealed class Estate(int number, string name)`: `Number`, `Name`, `Income`, `RunningCosts`, `Expenses`, `Delivered`, `Career`, `Status`, `TrailRefusal`.
- `ForestryLogistics.Estates : List<Estate>`, `Acting : Estate`, `Act(int estate)`.
- `SimulationWorld.FoundEstate(string name, double funds) : int`.

- [x] Teszt `EachEstateHasItsOwnMoney`: második birtok 3 000 eFt-tal; `Act(1)` alatt `Balance == 3000`, `CanAfford(4000 + hitelkeret)` hamis, a játékosé közben változatlan; `Status` külön.
- [x] Megvalósítás. `DeliveredTimber`: a játékosé a `timberCargo` számlálója, a riválisé `Estate.Delivered`.
- [x] Commit: "Give money, deeds and messages to an estate".

### Task 2: Gazda az elemeken és a mentésben

**Files:** Modify `Cargo/*` (`Depot`, `HarvestSite`, `TimberStack`, `Sawmill`), `Persistence/WorldCheckpointData.cs`, `Persistence/LogisticsCheckpoint.cs`, `Persistence/SimulationWorld.Checkpoint.cs`.

**Interfaces — Produces:** `int Estate` mind a négy elemen (alap 0, létrehozáskor `Acting.Number`); `ForestMachine.Estate` és `FleetTruck.Estate` a telephelyéé; `EstateCheckpoint(Name, Income, RunningCosts, Expenses, Delivered, Status, Career)` a `LogisticsCheckpoint.Estates` mezőben, csak ha van rivális.

- [x] Teszt `OwnersSurviveASave`: két birtok, a másodiké telephely + rakodó + üzem; mentés, betöltés; a gazdák, a pénz és a megnyitott elemek egyeznek; egy birtokkal a mentés szövegében nincs `"Estate"`.
- [x] Megvalósítás, commit: "Record who owns depots, landings, fellings and plants".

### Task 3: A parancs viszi a kiadóját

**Files:** Modify `Persistence/WorldSaveData.cs` (`WorldCommandRecord.Estate = 0`), `Persistence/WorldCommandFactory.cs`, `SimulationWorld.cs` (`Enqueue`), `SimulationWorld.CommandWork.cs`; Create `Commands/EstateOrder.cs`.

**Interfaces — Produces:** `sealed record EstateOrder(IWorldCommand Order, int Estate) : IWorldCommand`; `Enqueue` az `Acting` birtokét csomagolja, ha az nem a játékos; `ForeignOrder(command, record) : string`, egyetlen kapu a végrehajtás elején.

- [x] Teszt `NobodyOrdersAnothersThings`: idegen gép hazaküldése, teherautó idegen rakodóra, üzem ellátása, vásárlás idegen telephelyre, rakodógép idegen rakodóra, buldózer idegen telephelyre: mind elutasítva, pénz és elemek változatlanok.
- [x] Teszt `AnOrderSurvivesTheLogWithItsEstate`: record → factory → ugyanaz a birtok.
- [x] Megvalósítás, commit: "Let every order carry the estate that gives it".

### Task 4: Mindenki a sajátját keresi

**Files:** Modify `Cargo/CrewDispatch.cs`, `.SkidderPlan.cs`, `.Construction.cs`, `.Demolition.cs`, `.Fleet.cs`, `.Machines.cs`, `ForestIndustryProduction.cs`, `IndustryFreight.cs`, `HaulLedger.cs`, `ForestAccess.cs`, `SimulationWorld.Development.cs`, `SimulationWorld.cs` (`DepotPrice`).

**Interfaces — Consumes:** `Acting`, `int Estate`. **Produces:** `bool Mine(int estate)`.

- [x] Teszt `ACrewUsesItsOwnEstatesThingsOnly`: mindkét birtoknak egy rakodója és egy teherautója van egymás mellett; a játékos brigádparancsa a saját kocsiját a saját rakodójára küldi; a rivális saját üzeme nem kap a játékos fájából.
- [x] Teszt `TheFirstDepotOfEachEstateIsFree`.
- [x] Megvalósítás, commit: "Search machines, landings and plants within the acting estate".

### Task 5: Gépi erdész bármelyik birtokra

**Files:** Modify `SimulationWorld/../ComputerForester.cs`; Test `ComputerForesterTests.cs`.

**Interfaces — Produces:** `ComputerForester(SimulationWorld world, int estate = 0)`.

- [x] Teszt `TwoForestersWorkSideBySide` (Slow): Pályafutás pálya, második birtok telephellyel, vonszolóval és teherautóval; mindkettő elad fát; egyetlen gép sem dolgozik idegen vágásban, rakodón vagy üzemben; a közben készült mentésből folytatva is így marad.
- [x] Megvalósítás, commit: "Let the computer forester run any estate".

### Task 6: Ellenőrzés

- [x] Teljes tesztkészlet; a bukók külön futtatva is.
- [x] Egyedüli pályafutás-próba 3 órán át: azonos a mai eredménnyel (286,8 → a `main` mai értéke, 273,7 m³ a 12. évben).
- [x] Build- és mérési fájlok törlése.

## Eltérések a tervtől és ami a következő lépésekre marad

- Az útfenntartást az fizeti, aki elrendelte (`RoadMaintenanceState.Estate`); ez nem volt a tervben, de nélküle a rivális útjait a játékos fizette volna.
- A `FoundEstate` telephelyet és induló gépeket is ad; a 3. lépés versenypályája ezt használhatja.
- A felület listái (gépek, üzemek, teendők, `ForestYearSurvey`) még minden gépet mutatnak: a 3. lépésben kell a játékoséra szűrni őket.
- A rivális alapítása nem parancs, ezért csak ellenőrzőpontos mentésből állítható vissza (a játék mindig ilyet ír).
