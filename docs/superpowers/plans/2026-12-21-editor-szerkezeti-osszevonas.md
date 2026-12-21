# 7. szakasz: szerkezeti összevonás — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Egy szabály döntse el, építhető-e egy útvonal; egy visszavonási előzmény legyen; a próbakód ne az éles szerkesztőablakban éljen.

**Architecture:** Három egymástól független rész, külön commitokkal. (K8) A szimuláció ad egy „hol és miért nem építhető” választ útra és nyomra, az editor ezt mutatja. (K1) Az `EditorBuffer` elveszíti a saját előzményét, a visszavonás kizárólag az `EditorDocumentHistory` dolga. (K9) Az `EditorWindow` egyetlen, próbát fogadó kampót kap; a próbák, a smoke és a teljesítménymérés a `ForesTycoon.Diagnostics` projektbe kerülnek.

**Tech Stack:** C#/.NET 8, ImGui.NET, OpenTK, xUnit.

**Spec:** `docs/editor-review-2026-12-20.hu.md`, K1, K8, K9.

## Amit a felmérés kimutatott

- **K8:** az épületeknél (üzem, telephely) és a kisvasútnál az editor már a szimulációt kérdezi. Az útnál és a közelítőnyomnál még nem. Az editor csempénként, egymástól függetlenül vizsgál, ezért két esetben zöldet mutat arra, amit a pálya felépítésekor a játék elutasít:
  1. a kivágott fának nincs szabad saranghely az út mellett;
  2. a közelítőnyom nem ér el utat.
  - A tervben harmadikként szereplő eset (egymást kizáró alapozás) nem valós: az utak a talajt követik, és 1,3 millió vizsgált útvonalon a csempénkénti és a teljes vizsgálat mindig egyezett.
- **K1:** a felület sehol nem hívja a `Behaviors`, `Dynamics` és `Library` saját `Undo`/`Redo` műveletét. Csak tesztek hívják.
- **K9:** az `EditorWindow` öt próbaobjektumot, egy előnézeti próbát és a smoke menetét hordozza. A próbák nagy része már a közös `ForesTycoon.Desktop/Diagnostics` mappában van; a `ForesTycoon.Diagnostics` projekt még nem hivatkozik a szerkesztőre.

## Global Constraints

- A mentett formátum és a szimuláció működése nem változik. A K8 csak új lekérdezést ad.
- A Core-ban nincs ImGui, és új fájlja `#nullable enable` sorral kezdődik. Az Editor projektben nincs nullable környezet.
- Minden felületi szöveg magyar. Nincs új függőség.
- Célzott `--filter` futások párhuzamos csoportokban, a teljes tesztsort nem futtatjuk.
- Tesztet csak akkor törlünk, ha kizárólag a megszűnő helyi előzményt vizsgálta. Minden törölt teszt neve bekerül a commit üzenetébe.

## Review Focus

1. Hosszú útvonal nagy pályán: a vizsgálat nem fut képkockánként újra, ha a kurzor nem mozdult.
2. Gráfcsomópont húzása, majd Ctrl+Z: egyetlen lépés vonódik vissza, a csomópont a helyére kerül.
3. Kivétel egy készlet vagy áramlás módosítása közben: nem marad félig módosított modell.
4. Áramlás egyenletének szerkesztése, majd visszavonás: a kötött gráf és az áramlás rátája ugyanaz az objektum marad.
5. Próbakapcsoló az éles szerkesztőnek adva: érthető „Ismeretlen kapcsoló” hiba, nem csendes indulás.

---

### Task 1: Közös útvonalvizsgálat (K8)

**Files:** Modify `ForesTycoon.Simulation/World/RoadNetworkPlan.cs`, `ForesTycoon.Map/Terrain/TerrainMap.SkidTrails.cs`, `ForesTycoon.Editor/MapEditorView.Structures.cs`. Test: `ForesTycoon.Tests/EditorConstructionTests.cs`.

**Interfaces:** Produces `readonly record struct RouteProblem(int Tile, string Message)` és `static RouteProblem? RoadNetworkPlan.Problem(SimulationWorld world, int from, int to, RoadPaving? paving)`; a `null` burkolat közelítőnyomot jelent, a visszaadott `null` azt, hogy építhető.

- Út: a meglévő `Inspect` eredményéből (`InvalidTile`, `HasLanding`).
- Nyom: a `MarkConnectedSkidTrailPathWork` vizsgáló része külön, a pályát nem módosító lekérdezésbe kerül; a jelölés és a kérdés ugyanazt hívja.
- Az editor az eredményt (kezdet, vég, eszköz, `NavigationVersion`, erdő `EditRevision`) szerint megjegyzi. A hibás csempét pirossal, az okot a súgóban és kattintáskor az üzenetben mutatja.
- A `CanBuildRoadStep` editorbeli hívása megszűnik.

Steps:
- [ ] `TheEditorOffersExactlyTheRoadsTheSimulationBuilds`: lejtős pályán több végpontpár; ahol a válasz `null`, ott a `QueueRoadPath` minden lépést megépít, ahol nem, ott legalább egy hiányzik.
- [ ] `ARoadWithoutALandingIsRefusedWithTheReason`: fás nyomvonal szabad saranghely nélkül → az üzenet a saranghelyet nevezi meg.
- [ ] `ATrailThatReachesNoRoadIsRefused`: egyező válasz a lekérdezéstől és a jelöléstől.
- [ ] Bukás ellenőrzése, megvalósítás, zöld futás, commit.

### Task 2: Az előzmény kikerül a munkapéldányokból (K1)

**Files:** Modify `EditorBuffer.cs`, `BehaviorEditorState.cs`, `DynamicsEditorState.cs`, `EditorDocument.cs`, `EditorAuthoringCommands.cs`, `EditorHistoryService.cs` (mind `ForesTycoon.Editor.Core`), `BehaviorEditorView.cs`, `BehaviorEditorView.Controllers.cs`. Test: `EditorHistoryServiceTests.cs`, `EditorStateTests.cs`, `BehaviorAuthoringTests.cs`, `EditorArchitectureTests.cs`, `EditorSceneCommandsTests.cs`.

**Interfaces:**
- `EditorBuffer<T>`: marad `Value`, `Capture`, `Load`, `Changing`, `Replaced`; a `Remember` neve `Touch` lesz, mert már csak a változást jelzi. Megszűnik: `Undo`, `Redo`, `BeginEdit`, `CommitEdit`, `Execute`, `EditStarted`, `EditFinished`, `historyLimit`.
- `BehaviorEditorState` és `DynamicsEditorState` opcionális `Action<string, Action>? execute` paramétert kap; az `EditorDocument` a `History.Execute`-ot adja át. Ez nevezi el a lépést, és kivételnél ez állítja vissza a modellt. Dokumentum nélkül a módosítás közvetlenül fut.
- Megszűnik: `UndoAuthoring`, `RedoAuthoring`, `Library.Undo`, `Library.Redo`, az egyenlet és az áramlás közötti szerkesztés-továbbítás (`equationEdit`).
- A gráf és a munkaciklus húzása a dokumentum egérgesztusába tartozik; a nézetek saját `layoutEdit` mezője megszűnik.

Steps:
- [ ] Előbb a megőrzendő viselkedés dokumentumszintű tesztjei, a mostani kódon zölden: `ANodeDragIsOneDocumentStep`, `AFailedFlowEditLeavesTheModelUntouched`, `UndoingAnEquationEditKeepsTheBoundGraph`.
- [ ] A helyi `Undo`/`Redo` hívású tesztek átírása `document.History`-ra; a csak a helyi előzményt vizsgálók törlése, névvel a commitban.
- [ ] `OnlyTheDocumentKeepsAHistory`: a Core-ban az `EditorDocumentHistory` az `EditorHistoryService` egyetlen példányosítója. Előbb piros.
- [ ] Megvalósítás, zöld futás, a sorok számának összevetése, commit.

### Task 3: Egy kampó az ablakban (K9)

**Files:** Modify `ForesTycoon.Editor/Program.cs`; Create `ForesTycoon.Editor/EditorWindow.cs`, `ForesTycoon.Editor/IEditorProbe.cs`.

**Interfaces:** Produces `interface IEditorProbe { void Opened(EditorProbeFrame frame); bool Preview(EditorProbeFrame frame); bool Frame(EditorProbeFrame frame); }`, ahol az igaz válasz bezárja az ablakot, és `EditorProbeFrame` az ablak mostani állapota (világ, szerkesztő, előnézet, keretméret). Az `EditorWindow` egyetlen `Probe` tulajdonságot kap a mostani hat helyett.

Steps:
- [ ] Az ablak külön fájlba kerül, változatlan működéssel; smoke; commit.
- [ ] A próbák és a smoke menete a kampó mögé kerül, még a szerkesztő projektben; smoke, `--window-lifecycle-smoke-test`, `--verify-oak-cycle`; commit.

### Task 4: A próbák átköltöznek (K9)

**Files:** Move a `ForesTycoon.Diagnostics/Editor/` mappába: `RuleEditorSmokeTest.cs`, `PresentationBindingsSmokeTest.cs`, `WindowLifecycleSmokeTest.cs`, `EditorMaintenanceBenchmark.cs`, `EditorWorldPreviewProbe.cs` és a kampó megvalósításai. Modify `DiagnosticsProgram.cs`, `ForesTycoon.Diagnostics.csproj`, az Editor és az Editor.Core `InternalsVisibleTo` sorai, `tools/verify-engine.ps1`, `tools/verify-oak-cycle.ps1`, `ForesTycoon.Tests/ArchitectureTests.cs:138`, `docs/rule-editor.md`, `docs/system-dynamics.md`, `docs/render-environments.md`.

- Új hívás: `ForesTycoon.Diagnostics --editor <a régi kapcsoló és paraméterei>`, például `--editor --smoke-test`. A `--editor` azért kell, mert több kapcsoló neve a játéknál is létezik.
- Az éles szerkesztőben marad, mert nem ablakpróba: `--model`, `--project`, `--world`, `--check-editor-coverage`, `--export-forest-year`, `--export-current-rules` és a parancssori projektműveletek.

Steps:
- [ ] `TheEditorWindowCarriesNoDiagnostics`: a `ForesTycoon.Editor` szerelvényben nincs `SmokeTest`, `Benchmark` vagy `Probe` végű osztály (az `IEditorProbe` felület kivétel). Előbb piros.
- [ ] Költöztetés, a szkriptek és a leírások átírása.
- [ ] `--editor --smoke-test`, `--editor --window-lifecycle-smoke-test`, `--editor --presentation-bindings-smoke-test` és a teljes `verify-oak-cycle.ps1` futása; a smoke-képek száma és neve egyezik az áthelyezés előttivel; commit.

### Zárás

- [ ] Célzott tesztek párhuzamos csoportokban, teljes smoke az új helyről.
- [ ] Friss szemű átnézés az egész ágra, javítások, az áttekintő dokumentum állapotsora: 7. szakasz kész.

**Kimarad:** a játék saját ablakának próbái (`ForesTycoon/App/Viewport.Probes.cs`), a `ForTest` nevű segédmetódusok az oldalakon (a smoke-nak kellenek), és minden változás az útépítés szabályaiban.
