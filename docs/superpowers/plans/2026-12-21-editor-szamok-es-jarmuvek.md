# 6a. szakasz: Számok, Hang és animáció, Járművek — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Minden játékszámnak egy helye legyen: a Számok oldal (az Utak és burkolatok mátrixszal együtt), külön Hang és animáció oldal, és járművenként szétválasztott Járművek oldal, ahol minden szám mellett látszik, mi használja.

**Architecture:** Egy statikus `NumberPlaces` dönti el minden számról, melyik oldalon szerkeszthető; a lista, a navigáció (`OpenNumber`) és a keresés ezt kérdezi. Az `EditorPage.Surfaces` megszűnik, a mátrix a Számok oldal első témája lesz. A `RuleUsage` (5. szakasz) kap egy `NumberOverride` lekérdezést; a számsor ebből és a meglévő `NumberUsers`-ből rajzolja a „Használja” oszlopot.

**Tech Stack:** C#/.NET 8, ImGui.NET, xUnit.

**Spec:** `docs/editor-review-2026-12-20.hu.md` — „Négy elv”, „Tizennyolc oldalból tizenegy”, „### Számok”, „### Járművek”. A 6. szakasz többi része: 6b Térkép, 6c típusoldalak és Küldetések, 6d Próba (külön tervek).

## Global Constraints

- A mentett formátum nem változik (RuleProject, jelenetfájl).
- `ForesTycoon.Editor.Core` nem hivatkozhat ImGui-ra, GL-re vagy a hosztra; új Core fájl `#nullable enable`-lel kezdődik.
- A `ForesTycoon.Editor` projektben nincs nullable környezet: referencia típusra nem kerül `?` (CS8632).
- Minden felületi szöveg magyar. A betűkészletből hiányzik a „●”, „▾”, „⋯”; a „…”, „•”, „→”, „›” használható.
- Nincs új függőség. Az oldalkontextusok delegátumot kapnak, nem `EditorDocument`-et vagy `RuleEditorView`-t.
- Alapértéktől eltérő elem mindenhol ugyanazt a pontot és „alap” gombot kapja (`EditorStyle.Selection` pont, `EditorStyle.QuietButton("alap##…")`).
- A teljes (~20 perces) tesztsort nem futtatjuk; célzott `--filter` futások.

## Review Focus

1. Egy kulcs, amely a mátrix több oszlopában szerepel (`RoadRepairShare`, `RollingDirt`): egyszer szerkeszthető, a többi cella „= {oszlop}” szöveget mutat, az ImGui-azonosítók nem ütköznek.
2. Egy szám, amelyet kikapcsolt gráf írna felül: nem jelöljük felülírtnak.
3. A tűzoltóautó kiválasztásakor nincs geometriafül, és nem dob kivételt a profil (`GeometryProfile` csak 0–2-re hívódik).
4. Egy jármű- vagy géprészletszámra (`machine.processor`) nyíló „Megnyitás” vagy keresési találat a megfelelő járműre és az „Üzemi adatok” fülre visz, nem az elsőre.
5. A hiányzó hang sávjának „Ugrás oda” gombja az új Hang és animáció oldalra visz.

---

### Task 1: Egy hely minden számnak; a Számok oldal a mátrixszal

**Files:**
- Create: `ForesTycoon.Editor/NumberPlaces.cs`
- Modify: `ForesTycoon.Editor/EditorUiState.cs` (az `EditorPage.Surfaces` törlése), `ForesTycoon.Editor/RuleEditorView.Shell.cs` (navigáció, oldalváltó), `ForesTycoon.Editor/TuningEditorView.cs`, `ForesTycoon.Editor/RuleTuningView.cs`, `ForesTycoon.Editor/RuleEditorView.Rules.cs` (`OpenNumber`), `ForesTycoon.Editor/RuleEditorSmokeTest.cs`, minden `EditorPage.Surfaces` hivatkozás
- Test: `ForesTycoon.Tests/EditorTuningInputTests.cs`, `ForesTycoon.Tests/EditorMaintenanceTests.cs`

**Interfaces:**
- Produces:
  - `internal static class NumberPlaces { internal static EditorPage Page(string rule, string key); internal static bool InRoadMatrix(string key); }`
  - `Page`: `EditorPage.Vehicles`, ha a szabály `vehicle.` vagy `machine.` kezdetű, és a kulcs nincs a mátrixban; minden más `EditorPage.Parameters` (az `upkeep.*` is).
  - `InRoadMatrix(key) => TuningEditorView.SurfaceKeys.Contains(key)`.
  - `TuningEditorView.IsVehicleRule` megszűnik; helyette `NumberPlaces.Page`.

- [ ] **Step 1: Write the failing tests**

`EditorTuningInputTests`:

```csharp
[Fact]
public void EveryNumberHasOnePlace()
{
    Assert.False(Enum.IsDefined(typeof(EditorPage), "Surfaces"));
    foreach (string key in TuningEditorView.SurfaceKeys) {
        var spec = GameTuning.Spec(key);
        Assert.NotNull(spec);
        Assert.Equal(EditorPage.Parameters, NumberPlaces.Page(spec.Rule, key));
    }
    var upkeep = GameTuning.Specs.First(s => s.Rule.StartsWith("upkeep.", StringComparison.Ordinal));
    Assert.Equal(EditorPage.Parameters, NumberPlaces.Page(upkeep.Rule, upkeep.Id));
    var processor = GameTuning.Specs.First(s => s.Rule == "machine.processor");
    Assert.Equal(EditorPage.Vehicles, NumberPlaces.Page(processor.Rule, processor.Id));
}
```

`EditorMaintenanceTests`: rewrite `AVehicleNumberOpensOnTheVehiclesPage` so it takes a road-matrix number (`TuningEditorView.SurfaceKeys.First()`) through `OpenNumber` and asserts `EditorPage.Parameters`. Remove the `ShowPresentation` / `parameterTab` lines (Task 3 deletes them).

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet test ForesTycoon.Tests -c Release --filter "FullyQualifiedName~EveryNumberHasOnePlace|FullyQualifiedName~AVehicleNumberOpensOnTheVehiclesPage"`
Expected: compile error: `NumberPlaces` does not exist.

- [ ] **Step 3: Implement**

- `NumberPlaces` as in Interfaces.
- Navigation:
  - The groups become „Világ”, „Játék”, „Szabályok”, „Ellenőrzés”.
  - „Utak és burkolatok” leaves the nav.
  - `EditorPage.Parameters` gets the label „Számok” and the help text „Minden hangolható szám téma szerint, az utak burkolatmátrixával.”
- `TuningEditorView.ParametersTab` draws two things:
  - first the road matrix (the old `SurfacesTab` body without its own panel) in an `ImGui.CollapsingHeader("Utak és burkolatok", DefaultOpen)`;
  - under it, `currentRules.DrawTuning(world, rule => NumberPlaces.Page(rule, "") == EditorPage.Parameters)`.
- `RuleTuningView.Draw`'s `Match` drops every parameter for which `NumberPlaces.InRoadMatrix(p.Key)` holds. A road number therefore lives only in the matrix.
- Matrix cells:
  - a key already drawn earlier in the same row shows `EditorStyle.Text(HudTheme.Muted, "= " + that column's name)`;
  - a changed cell gets the selection dot;
  - the „Hol hat” column of a row with a change gets an „alap##row” button that resets that row's keys.
- The intro text no longer names the dirt-road rule. In its place goes a `QuietButton("Útkopás szabálya ›")`, which opens the catalog rule writing `road.condition`: `currentRules.OpenUser("catalog:" + id)`, where `id` comes from the first engine writer in `currentRules.Usage().Field("road.condition")`. If there is none, the button is not drawn.
- `OpenNumber(id)` uses `NumberPlaces.Page(spec.Rule, spec.Id)` instead of `IsVehicleRule`.
- Redirect every `EditorPage.Surfaces` reference: the smoke capture `world-types-surfaces` opens `EditorPage.Parameters`.

- [ ] **Step 4: Run the tests, build, smoke**

Run: `dotnet build -c Release`, then the Step 2 filter plus `EverySurfaceRowNamesExistingParameters`, then the smoke test.
Expected: 0 warnings, 0 errors; the tests pass; SMOKE-OK. On `world-types-surfaces.png`, the Számok page shows the matrix open at the top with the number list under it.

- [ ] **Step 5: Commit** — `git commit -m "Give every game number one place: Számok with the road matrix"`

### Task 2: „Használja” és gráffelülírás minden számnál

**Files:**
- Modify: `ForesTycoon.Editor.Core/RuleUsage.cs`, `ForesTycoon.Editor/RuleTuningView.cs`, `ForesTycoon.Editor/CurrentRulesView.cs` (passing the delegates)
- Test: `ForesTycoon.Tests/RuleUsageTests.cs`

**Interfaces:**
- Consumes: `RuleUsage.NumberUsers(string tuningId)`, `CurrentRulesView.Usage`, `CurrentRulesView.OpenUser`.
- Produces: `internal RuleUser? NumberOverride(string tuningId)`. It returns the first draft graph with `Hook == "tuning." + tuningId && !Disabled`, as `RuleUser("behavior:" + graph.Id, graph name, UserKind.Graph, true)`; with no such graph it returns `null`. The key format matches the `behavior:` keys `RuleUsage` already makes for graphs, so `OpenUser` opens it.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void AGraphOnANumberOverridesItOnlyWhileEnabled()
{
    var d = RuleDefaultsTests.Shipped();
    var spec = GameTuning.Specs.First(s => !s.Presentation);
    Assert.Null(Usage(d).NumberOverride(spec.Id));
    var graph = RuleProject.DefaultGraph(WorldBehaviorPolicy.Hooks.First(h => h.Id == "tuning." + spec.Id));
    d.Behaviors.Draft.Graphs.Add(graph);
    Assert.Equal(UserKind.Graph, Usage(d).NumberOverride(spec.Id)!.Kind);
    graph.Disabled = true;
    Assert.Null(Usage(d).NumberOverride(spec.Id));
}
```

- [ ] **Step 2: Run it** — `--filter "FullyQualifiedName~AGraphOnANumberOverrides"`. Expected: compile error (no `NumberOverride`).

- [ ] **Step 3: Implement**

- Add `NumberOverride` to `RuleUsage`. In `Build`, collect `overrides[tuningId]` over **all** draft graphs, not only `RuleIndex.Listed` ones.
- `RuleTuningView` gets two more constructor delegates: `Func<RuleUsage> usage, Action<string> openUser`. `CurrentRulesView` passes `() => Usage?.Invoke(), k => OpenUser?.Invoke(k)`.
- `BeginParameterTable` gets a „Használja” column (stretch 1.2). In `ParameterRow`, that column holds:
  - when `NumberOverride(p.Key)` is set: a `HudTheme.AmberAccent` SmallButton `"felülírja: " + UserLabel(u) + " ›"`, which calls `openUser`;
  - then a SmallButton for each `NumberUsers(p.Key)` user, `UserLabel(u) + "##" + p.Key + u.Key`, which calls `openUser`.
- When the usage is `null` (no catalog yet), the column stays empty.

- [ ] **Step 4: Run the test, build, smoke** — Expected: the test passes; 0/0; on `world-parameters.png` every row has a „Játék · …” button.

- [ ] **Step 5: Commit** — `git commit -m "Show who uses each number and which graph overrides it"`

### Task 3: Hang és animáció külön oldalon

**Files:**
- Modify: `ForesTycoon.Editor/EditorUiState.cs`, `ForesTycoon.Editor/RuleEditorView.Shell.cs`, `ForesTycoon.Editor/TuningEditorView.cs`, `ForesTycoon.Editor/RuleEditorView.Rules.cs`, `ForesTycoon.Editor/RuleEditorSmokeTest.cs`
- Test: `ForesTycoon.Tests/EditorMaintenanceTests.cs`

**Interfaces:**
- Produces:
  - `EditorPage.Presentation`, added after `Parameters`;
  - `TuningEditorView.PresentationTab(GameWorld)`.
  - `ShowPresentation`, `ShowNumbers` and `parameterTab` are removed.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void AMissingSoundJumpsToTheSoundPage()
{
    using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
    using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
    var state = Field<EditorUiState>(editor, "ui");
    Invoke(editor, "ShowPresentationProblem");
    Assert.Equal(EditorPage.Presentation, state.Page);
}
```

`ShowPresentationProblem()` is the method the banner's „Ugrás oda” calls when there is an asset error: `ShowPage(EditorPage.Presentation)`.

- [ ] **Step 2: Run it** — Expected: compile error (`EditorPage.Presentation`).

- [ ] **Step 3: Implement**

- Add a nav entry in the „Játék” group after Számok: `new(EditorPage.Presentation, "Hang és animáció", GameIcon.Graphics, "A modellek animációi és a játék hangjai: kötés, előnézet, hangerő.")`.
- `PageBody`: `case EditorPage.Presentation: tuningEditor.PresentationTab(world)`. It draws `presentationEditor.Draw(world)` inside its own panel.
- `ParametersTab` loses its tab strip.
- The banner's asset branch sets `target = EditorPage.Presentation` and its action calls `ShowPresentationProblem()`.
- Add the smoke capture `world-presentation`.

- [ ] **Step 4: Run the test, build, smoke** — Expected: it passes, plus `AMissingSoundBlocksPublishingButNotTheTestWorld`; 0/0; SMOKE-OK; `world-presentation.png` shows the presentation editor with no tab strip.

- [ ] **Step 5: Commit** — `git commit -m "Give sound and animation their own page"`

### Task 4: Járművenként szétválasztott Járművek oldal

**Files:**
- Modify: `ForesTycoon.Editor/NumberPlaces.cs`, `ForesTycoon.Editor/VehicleGeometryView.cs`, `ForesTycoon.Editor/TuningEditorView.cs`, `ForesTycoon.Editor/RuleEditorView.Rules.cs` (`OpenNumber`), `ForesTycoon.Editor/RuleEditorSmokeTest.cs`
- Test: `ForesTycoon.Tests/EditorTuningInputTests.cs`, `ForesTycoon.Tests/EditorMaintenanceTests.cs`

**Interfaces:**
- Consumes: `NumberPlaces.Page`, `CurrentRulesView.Usage`, `OpenUser`.
- Produces:
  - `internal static int? NumberPlaces.VehicleKind(string rule)`:
    - 0 (Tehergépkocsi): `vehicle.*` except `vehicle.fireTruck`;
    - 1 (Forwarder): `machine.forwarder`, `machine.geometry.forwarder`, `machine.logTransfer`;
    - 2 (Processzor): `machine.processor`, `machine.geometry.processor`;
    - 3 (Tűzoltóautó): `vehicle.fireTruck`;
    - `machine.movement` and `vehicle.modelBinding`: `null` (shared by every vehicle);
    - anything else: `null`.
  - `internal static string[] NumberPlaces.VehicleAgents = { "truck", "forwarder", "processor", null }`.
  - `VehicleGeometryView.GeometryKinds` gets a fourth entry, „Tűzoltóautó”.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact]
public void EveryVehicleNumberBelongsToOneVehicleOrToAll()
{
    Assert.Equal(3, NumberPlaces.VehicleKind("vehicle.fireTruck"));
    Assert.Equal(2, NumberPlaces.VehicleKind("machine.processor"));
    Assert.Equal(0, NumberPlaces.VehicleKind("vehicle.mass"));
    Assert.Null(NumberPlaces.VehicleKind("machine.movement"));
}
```

`EditorMaintenanceTests`:

```csharp
[Fact]
public void AMachineNumberOpensItsOwnVehicle()
{
    using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
    using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
    var state = Field<EditorUiState>(editor, "ui");
    var spec = GameTuning.Specs.First(s => s.Rule == "machine.processor");
    Invoke(editor, "OpenNumber", spec.Id); Frames(editor, world, ui);
    Assert.Equal((EditorPage.Vehicles, 2, VehicleGeometryView.GeometryOperatingTab), (state.Page, state.Vehicles.Kind, state.Vehicles.Tab));
    state.Vehicles.Kind = 3; Frames(editor, world, ui);   // the fire truck has only operating data
    Assert.Equal(VehicleGeometryView.GeometryOperatingTab, state.Vehicles.Tab);
}

[Fact]
public void LoadingAVehicleTemplateIsOneUndoStep()
{
    // Load a geometry template through the Layout tab's template call (the same call its button makes),
    // then assert document.History has exactly one more entry and one Undo restores every key.
}
```

For `LoadingAVehicleTemplateIsOneUndoStep`, the implementer names the method the template button calls in `VehicleGeometryView.Layout.cs`. If it has no callable method, the implementer pulls one out (`ApplyTemplate(int)`).

- [ ] **Step 2: Run them** — Expected: compile error (`VehicleKind`); after a stub, the assertions fail.

- [ ] **Step 3: Implement**

- `NumberPlaces.VehicleKind` and `VehicleAgents` as in Interfaces.
- `TuningEditorView.VehiclesTab`'s operating filter:
  - `rule => NumberPlaces.Page(rule, "") == EditorPage.Vehicles && (NumberPlaces.VehicleKind(rule) ?? kind) == kind`;
  - geometry and modelBinding rules are excluded;
  - `machine.movement` therefore shows for every machine (kind 1 and 2) and for the truck.
- Kind 3:
  - `DrawGeometryHeader` shows only the „Üzemi adatok” tab;
  - `DrawVehicleWorkspace` forces `geometryTab = GeometryOperatingTab` before it draws.
- Under the header, a line `"Munkaciklus és szabályok:"`:
  - SmallButtons over `Usage().ForObject(VehicleAgents[kind])` where the kind is `Machine` or `Graph`;
  - each calls `OpenUser`;
  - kind 3 and an empty list show no line.
- `GeometryFieldLabel` and `GeometryChoice`: a changed value gets an `alap##{key}` QuietButton on the same line, which calls `SetGeometry(key, p.Default)`.
- `OpenNumber`: on the Vehicles page, set `ui.Vehicles.Kind = VehicleKind(spec.Rule) ?? ui.Vehicles.Kind`, and `Tab` to the geometry tab (`GeometryLayoutTab`) for geometry and modelBinding, otherwise to `GeometryOperatingTab`.
- If the template load proves to be several undo steps, wrap it in a single named `document.History` command the way other gestures do (find the existing batching call in `EditorHistoryService`).
- Add the smoke captures `vehicle-operating-0` … `vehicle-operating-3`.

- [ ] **Step 4: Run the tests, build, smoke** — Expected: they pass; 0/0; SMOKE-OK. `vehicle-operating-3.png` shows the fire truck with only operating data. `vehicle-operating-0.png` shows the work-cycle line.

- [ ] **Step 5: Commit** — `git commit -m "Split the vehicle page by vehicle, with the fire truck and work-cycle links"`

## Final checks

- `dotnet build -c Release`: 0 warnings, 0 errors.
- Stage filter: `EditorTuningInput|GameTuning|RuleUsage|EditorMaintenance|ArchitectureTests|EditorSearch|VehiclePathStudy|RigPresentation|PresentationBinding|EditorEngineReview`. Expected: all pass.
- Smoke: SMOKE-OK. Look at `world-types-surfaces.png`, `world-parameters.png`, `world-presentation.png` and `vehicle-operating-{0,3}.png`.
- `docs/editor-review-2026-12-20.hu.md`: the status line and stage 6 mark 6a as done („6a kész: Számok, Hang és animáció, Járművek”).
