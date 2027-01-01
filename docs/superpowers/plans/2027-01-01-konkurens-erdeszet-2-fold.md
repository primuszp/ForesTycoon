# Földrészletek és földvásárlás Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A „Verseny – a Kettős-gerinc” pályán a birtok 8×8 csempés földrészletekből áll, és az állami föld megvehető; egyedül, rivális nélkül játszható.

**Architecture:** `LandRegister` a részletek gazdáját tartja (−1 az állam, különben a birtok száma), a `ForestryLogistics.Land` mezőben; `null` = nincs nyilvántartás, minden a játékosé, mint eddig. A parancsokat egy helyen, az `EstateOrder.cs` mellett álló `LandRefusal` szűri; a határon átlógó erdőmunka a saját csempékre szűkül. A felület a meglévő részlet-rajzolóval (`CompartmentPlate`) rajzol.

**Tech Stack:** C# / .NET 8, xUnit, ImGui.

**Spec:** docs/superpowers/specs/2027-01-01-konkurens-erdeszet-design.md (2. lépés)

## Global Constraints

- A Pályafutás, a többi pálya és a régi mentések változatlanok.
- Részlet: 8×8 csempe. Ár: a rajta álló fa nyers rönkára (a fafaj alapára, piaci szorzó nélkül), legalább 500 eFt, 10 eFt-ra kerekítve.
- Fakitermelés, ültetés, ápolás, épület, kisvasút, csatorna, tereprendezés, buldózer: csak saját földön. Út, közelítőnyom, kitérő, rakodó: állami földön is, idegenen soha.
- Az út nyomvonalán kivágott állami fa az államé marad.
- Új járműmodell nincs. Ágon: `foldvasarlas`; push és beolvasztás nincs.

## Review Focus

- Téglalap vagy erdőrészlet, amely átlóg a határon: a saját része dolgozik, a többi érintetlen.
- Két gyors kattintás a „Megveszem” gombra: egyszer fizet.
- Mentés vásárlás után, betöltés: ugyanaz a határ.
- Régi pálya: a Birtokok gomb nem jelenik meg.
- Épület, amelynek csak a sarka lóg át: elutasítás, pénz nélkül.

---

### Task 1: Nyilvántartás, vásárlás, kapu, mentés

**Files:** Create `ForesTycoon.Simulation/World/LandRegister.cs`, `ForesTycoon.Tests/LandTests.cs`; Modify `Commands/EstateOrder.cs`, `SimulationWorld.CommandWork.cs`, `Cargo/ForestryLogistics*.cs`, `Persistence/*`, `RoadNetworkPlan.cs`, `ForestStand.cs`.

**Interfaces — Produces:** `LandRegister(int columns, int rows)`: `Side`, `State`, `Owners`, `ParcelOf(tile)`, `Owner(tile)`, `Tiles(parcel)`, `Touches(parcel, estate)`; `ForestryLogistics.Land`, `OwnLand(tile)`, `OpenLand(tile)`; `SimulationWorld.LandPrice(parcel)`, `LandProblem(parcel)`, `QueueBuyLand(parcel)`; `WorldCommandKind.BuyLand`; `ForestryActionResult.NotOwnLand`.

- [x] Tesztek: `LandIsBoughtBesideOnesOwnAndPaidOnce`, `WorkStopsAtTheBorder`, `OnlyRoadsAndLandingsLeaveTheEstate`, `TheStateKeepsTheWoodOfItsRoadsides`, `LandSurvivesASaveAndAnOldOneHasNone`.
- [x] Megvalósítás, commit.

### Task 2: Pálya és gépi erdész

**Files:** Create `ForesTycoon/Content/Scenes/verseny.project.json`; Modify `RuleFormula.cs` (`CareerStart.Land : List<int>`), `SimulationWorld.Scenario.cs`, `ComputerForester.cs`, `App/Scenarios.cs`.

- [x] Fa kimérése részletenként. A játékosé: 20, 28, 35, 36 (325 m³, tőára 14 430 eFt). A riválisé lesz: 44, 45, 52, 60 (335 m³, 14 930 eFt), a 3. lépésig állami föld. Eltérés 3%. Az idegen fűrészmalom (27) állami földön áll.
- [x] Tesztek: `TheCompetitionStartsOnAPartOfTheMap`, `TheForesterBuysLandWhenItsOwnIsFelled`.
- [x] Megvalósítás, commit.

### Task 3: Birtokok nézet

**Files:** Create `ForesTycoon/App/Viewport.Land.cs`; Modify `Viewport.Compartments.cs`, `Viewport.Lodge.cs`, `Viewport.cs`, `GameShortcuts`, `GameIcons.cs`, `Viewport.Hud.cs`.

- [x] Saját birtokhatár mindig látszik vékony vonallal; a nézetben minden részlet színezve (saját, állami megvehető, állami távoli), kattintásra kártya: gazda, álló fa, ár, „Megveszem”, vagy az ok, miért nem.
- [x] Képek a futó játékból; 1280×720-on is elfér.

### Task 4: Ellenőrzés

- [x] Teljes tesztkészlet, 6 órás próba a gépi erdésszel az új pályán, takarítás.

## A 3. lépésre marad

- A rivális kiinduló földje (44, 45, 52, 60) és a telephelye a saját földjén; `FoundEstate` ma nem nézi, kié a hely.
- Az út tervezője csak a parancs kiadásakor szól, hogy idegen földre vezet; a húzás közbeni jelzést a rivális pályára kerülésekor kell megcsinálni.
