# Játékhurok és fejlődési fa: végrehajtási terv

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Teljes játékkör olcsó induló gépekkel, fejlődési fával, működő árakkal és a hozzá tartozó négy képernyővel.

**Architecture:** A fa és a zár a szimulációban él (`DevelopmentTree`, `WorldState.Career`), parancsokon át változik, a mentésben elhagyható mező. A felület ugyanezt olvassa. A két új kocsi a `FleetTruck.Kind` és egy kocsinkénti `TruckGeometry` útján kap saját méretet.

**Tech Stack:** C# / .NET 8, OpenTK, ImGui.NET, xUnit.

**Spec:** `docs/superpowers/specs/2027-01-01-jatekhurok-fejlodes-design.md`

## Global Constraints

- Ág: `jatekhurok-fejlodes`; commit üzenet angolul, társszerző nélkül; feltöltés nincs.
- `Career == null` esetén semmi nem változik: nincs zár, nincs induló pénz.
- Megvásárolt modell fájlja nem kerül a tárolóba.
- A játékos szövegei magyarok; az ábrák nyilainak szára nem rövidebb 16 képpontnál, szöveget semmi nem takar.
- Próba a gépen: `bin\lanc\t.cmd "<szűrő>" <sorok>`; a teljes kör `FullyQualifiedName!~NincsIlyen`.

## Review Focus

- Pénz nélkül, a hitelkereten: a megnyitás visszautasít, és nem von le semmit.
- Ugyanaz az elem kétszer kérve: a második parancs nem von le újra.
- Zárt elem parancsa egyenesen a sorba téve (nem a gombról): a szimuláció utasítja el.
- Mentés megnyitás és fizetés között: visszatöltés után ugyanaz a pénz és ugyanazok az elemek.
- Lebontott saját üzem: a már megnyitott elem nyitva marad.

---

### Task 1: A fa és a pályafutás állapota

**Files:** Create `ForesTycoon.Simulation/World/Development.cs`, `SimulationWorld.Development.cs`, `Commands/DevelopmentCommands.cs`; Modify `SimulationWorld.State.cs`, `WorldSaveData.cs` (új parancsfajta `OpenDevelopment`), `WorldCommandFactory.cs`, `SimulationWorld.CommandWork.cs`, `SimulationWorld.cs` (`Balance`), `WorldCheckpointData.cs`, `SimulationWorld.Checkpoint.cs`; Test `DevelopmentTests.cs`

**Interfaces (Produces):**
- `enum DevelopmentBranch { Felling, Haulage, Yard, Forest, Processing }`, `enum DevelopmentDeed { None, Delivered, Planted, Sawn, Paper }`, `enum DevelopmentState { Open, Ready, Waiting }`
- `sealed record DevelopmentNode(string Id, string Name, DevelopmentBranch Branch, string Parent, DevelopmentDeed Deed, double Target, double Fee, string Text)`
- `static class DevelopmentTree { IReadOnlyList<DevelopmentNode> Nodes; DevelopmentNode Find(string id); string For(FleetVehicleType); string For(ForestIndustry); string For(RoadPaving) }`
- `sealed record Career(double Funds, HashSet<string> Open) { int PlantedTiles }`
- `SimulationWorld`: `Career Career`, `void StartCareer(double funds)`, `bool Opened(string id)`, `string Locked(string id)`, `double DeedValue(DevelopmentNode)`, `DevelopmentState StateOf(DevelopmentNode)`, `DevelopmentNode NextDevelopment()`, `void QueueOpenDevelopment(string id)`

- [ ] Tesztek: az elemek azonosítója egyedi, minden szülő létezik és előbb áll; szabad játékban minden nyitva; induláskor csak a szülő és díj nélküli elemek nyitottak; megnyitás levonja a díjat, kétszer kérve sem vonja le újra; küszöb alatt, szülő nélkül és fedezet nélkül visszautasít; `Balance` tartalmazza az induló pénzt; mentés és visszatöltés megőrzi; `Career` nélküli mentés szabad játék.
- [ ] Futtatás: elbukik (nem fordul). Megvalósítás. Futtatás: átmegy. Commit.

### Task 2: Zárak a parancsokon

**Files:** Modify `SimulationWorld.cs` (vásárlás), `SimulationWorld.CommandWork.cs` (út, parkoló, telephely, erdészház, üzem, vadászati létesítmény, kitérő), `SimulationWorld.Railway.cs`; Test `DevelopmentTests.cs`

- [ ] Tesztek: zárt processzor, makadám, parkoló, második telephely, erdészház, les, vasút, fűrészüzem parancsa nem épít és nem von le; megnyitás után épül; a pályafutásban a fizetés nélküli `PlaceSawmill` visszautasít; az első telephely nem zárt.
- [ ] Megvalósítás `Locked(...)` hívással a fedezet vizsgálata előtt. Futtatás, commit.

### Task 3: Árak

**Files:** Modify `ForesTycoon.Rules/GameRules/default.project.json` (`industry.payout`, `industry.purchaseCost`), `ForestIndustryProduction.cs` (`PlantPrice(ForestIndustry)`), a 20 000-et olvasó helyek, `WorldSaveSerializer.cs` (verzió + átvétel), `Catalog/current-game-rules.json`; Test `IndustryPriceTests.cs`

**Interfaces (Produces):** `double ForestryLogistics.PlantPrice(ForestIndustry kind)`

- [ ] Tesztek: egy adag rönk a fűrészüzemben többet ér, mint a lucfenyő eladási ára (32 × 4); a papír kaolinnal és vegyszerrel a beszerzés levonása után is többet ér, mint adalék nélkül; telephelyi szénnel termelt áram nyeresége kisebb, mint a szén árának kétszerese; `PlantPrice` a táblázat szerint.
- [ ] Megvalósítás, a katalógus újragyártása, a régi árakra épülő tesztek igazítása. Futtatás, commit.

### Task 4: Pályafutás pálya

**Files:** Modify `RuleFormula.cs` (`WorldScenario.Career`), `SimulationWorld.Scenario.cs`, `ForestryLogistics.Fleet.cs` (`StartingFleet`), `App/Scenarios.cs`; Create `Content/Scenes/palyafutas.project.json`; Test `CareerSceneTests.cs`, a pályalistás tesztek bővítése

**Interfaces (Produces):** `CareerStart { double Funds; List<string> Fleet; List<int> Landings }`

- [ ] Tesztek: a pálya betölt hiba nélkül; pontosan az előírt gépek állnak a telephelyen; van rakodógépes rakodó; pénz 3 000, keret 5 000; az induló brigád a pálya erdejéből szállít a malomba és pénzt keres; a többi pályán `Career == null`.
- [ ] Megvalósítás, futtatás, commit.

### Task 5: Portrék

**Files:** Create `ForesTycoon.Diagnostics/PortraitSheet.cs`, `ForesTycoon/UI/Portraits.cs`, `ForesTycoon/Assets/UI/portraits.png`; Modify `ForesTycoon.csproj`, `DiagnosticsProgram.cs`, az `UiImageSheet` bekötése

**Interfaces (Produces):** `enum Portrait`, `Portraits.Draw(ImDrawListPtr, Portrait, NVec2 min, NVec2 size, float alpha)`

- [ ] Teszt: minden `DevelopmentNode`, `FleetVehicleType` és építhető üzem kap portrét a lapon belül. Megvalósítás, kép szemmel ellenőrizve, commit.

### Task 6: Fejlődés ablak és „Következő fejlesztés” kártya

**Files:** Create `ForesTycoon/App/Viewport.Development.cs`, `ForesTycoon/UI/DevelopmentLayout.cs`; Modify `Viewport.Hud.cs`, `Viewport.Lodge.cs` (napló kártya, pénz kijelző), `GameShortcuts.cs`

- [ ] Teszt: az elrendezés 1280×720 és 1920×1080 ablakban átfedés nélkül elfér, minden nyíl szára legalább 16 képpont. Megvalósítás, kép a valódi ablakból, commit.

### Task 7: Gépek ablak képekkel

**Files:** Create `ForesTycoon/App/Viewport.Machines.cs`; Modify `Viewport.Hud.cs`, `UI/DepotPanel.cs`

- [ ] Fülek: Vásárlás, Saját gépek, Rakodók. Kártyánként kép, név, teljesítmény, ár, gomb vagy a hiányzó összeg, zárt elemnél ugrás a fához. Próba a valódi ablakban: vásárlás után nő a flotta és csökken a pénz. Commit.

### Task 8: Építés fülekkel és árakkal

**Files:** Modify `Viewport.Lodge.cs`, `Viewport.Hud.cs`

- [ ] Fülek: Utak és vasút, Telephely és erdészet, Üzemek, Terep és bontás. Az épületek képes kártyán, árral, a zár okával. Gyorsbillentyűk változatlanok, a fül követi az eszközt. Kép, commit.

### Task 9: Ugrás az idényig

**Files:** Create `ForesTycoon/App/SeasonJump.cs`; Modify `Viewport.Lodge.cs`; Test `SeasonJumpTests.cs`

- [ ] Teszt: a célhónap az a legközelebbi hónap, amikor olyan munka nyílik, amely most zárva van; nyitott idényben a következőre ugrik; szünet vagy kézi sebesség megszakítja. Megvalósítás, commit.

### Task 10: Bemérés

**Files:** Create `ForesTycoon.Diagnostics/CareerProbe.cs`

- [ ] A próba a játék saját parancsaival játszik: vág, szállít, megnyit, vásárol; kiírja, mikor nyílt meg az egyes elem 1×-es játékórában. A küszöbök és díjak igazítása 4–6 órára. Commit.

### Task 11: A két új kocsi

**Files:** Modify `ForestryLogistics.Fleet.cs`, `TruckGeometry.cs`, `VehicleSystem*.cs`, `VehicleRenderer.cs`, `TruckParts.cs`, mentés; Test `TruckKindTests.cs`

**Interfaces (Produces):** `enum TruckKind { Crane, Semi, Old, CraneRear }`, `FleetTruck.Kind`, `FleetVehicleType.OldTruck`, `FleetVehicleType.CraneRear`

- [ ] Tesztek: teherbírás 6 és 12 m³; a régi kocsi rakodógép nélküli rakodóra nem küldhető, a hátsódarus igen; mentés megőrzi a fajtát; régi mentés `Craneless` jelzője nyergesként tölt; mindkettő végigvisz egy fordulót a malomig és vissza a helyére. Megvalósítás, kép a mozgásról és a rakodásról, commit.

### Task 12: Teljes ellenőrzés

- [ ] Teljes tesztsor, próbajáték a valódi ablakban képekkel, dokumentáció (README, szállítási lánc), független átnézés, hibák javítása.
