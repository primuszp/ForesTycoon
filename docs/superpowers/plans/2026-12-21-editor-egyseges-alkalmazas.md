# Egységes alkalmazás és közös figyelmeztető sáv – megvalósítási terv

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Minden befejezett módosítás magától a tesztvilágba kerül. Ha újraépítés kell vagy hiba van, egyetlen közös sárga sáv mondja meg és végzi el. A játékba csak az „Alkalmazás a játékban” gomb visz.

**Architecture:** Egy új, ImGui nélküli `PreviewSync` osztály (Editor.Core) tartja számon, melyik dokumentumrevíziót kapta meg a tesztvilág, melyiket utasította el, és milyen hibával. Minden tesztvilág-alkalmazás (`ApplyProject`, a pályaépítés befejezése, a közzététel) ide jelent. A képkocka végén egyetlen `SyncPreview` alkalmaz, ha a szerkesztés befejeződött. Ma ezt a `RuleWorkspaceView` függő változása, a `RefreshLook` és öt kézi gomb végzi. A sáv és az állapotjelző ugyanebből az állapotból rajzol.

**Tech Stack:** C#/.NET 8, ImGui.NET, xUnit.

**Spec:** `docs/editor-review-2026-12-20.hu.md`
- 4. rész, „Négy elv” 4. pont.
- „Közös keret”: a sárga sáv és az állapotsor.
- 6. rész, 3. lépés.

## Global Constraints

- A mentett formátum nem változik, a régi fájlok megnyílnak.
- Az `ForesTycoon.Editor.Core` nem hivatkozhat ImGui-ra, GL-re vagy a hostra.
- A felület szövegei magyarok.
- Nincs új függőség.
- Csak célzott `--filter` teszteket futtatunk. A teljes, kb. 20 perces tesztsort nem.
- A commitok nem kapnak Claude Co-Authored-By sort. Push és merge csak kérésre történik.
- Ág: `editor-3-alkalmazas`, a helyi `main`-ből.

## Review Focus

1. **Számmező húzása.** Húzás közben nincs alkalmazás és nincs revízió-hashelés képkockánként. Elengedéskor pontosan egy alkalmazás fut. Teszt: 1. feladat, `WhileEditingTheStateIsReadWithoutHashing`.
2. **Elutasított módosítás.** Nem próbálja újra minden képkockán, a hiba olvasható marad. Javítás után magától alkalmazódik. Teszt: 2. feladat, `ARejectedChangeWaitsUntilItIsRepaired`.
3. **Módosítás pályaépítés közben.** Az épülő világra nem alkalmaz. A kész világ megkapja az építés indulása utáni módosításokat is. Teszt: a meglévő `AColourChangedDuringABuildIsAppliedAfterwards`, átnevezett hívással.
4. **Visszavonás az alkalmazott állapotra.** Nem kér új alkalmazást, mert a tartalom ugyanaz. Teszt: 1. feladat, `ReturningToTheAppliedContentIsCurrent`.
5. **„Alkalmazás a játékban” tesztvilág-hibával.** Az állapotjelző nem mondhatja, hogy „naprakész”. Teszt: 2. feladat, `APublishWhoseTestWorldFailedIsNotCurrent`.

---

### Task 1: `PreviewSync` – mit kér még a tesztvilág

**Files:**
- Create: `ForesTycoon.Editor.Core/PreviewSync.cs`
- Test: `ForesTycoon.Tests/PreviewSyncTests.cs`

**Interfaces:**
- Produces:
  ```csharp
  internal enum PreviewNeed { None, Apply, Building, Rebuild, Failed }
  internal sealed class PreviewSync
  {
      internal string? Error { get; }                       // az utolsó elutasítás üzenete; Applied törli
      internal void Applied(long version, string revision);
      internal void Rejected(long version, string revision, string error);
      internal void Reset();                                 // új projekt: semmi sincs alkalmazva
      internal bool Due(long version, Func<string> revision);   // nem aktuális és nem az elutasított tartalom
      internal PreviewNeed Need(bool building, bool mapCurrent, bool idle, long version, Func<string> revision);
      internal static (string Text, string? Action)? Banner(PreviewNeed need, string? error);
  }
  ```
- Szabályok:
  - A `revision` drága, mert JSON-hash. Csak akkor hívható, ha `version` eltér a legutóbb ellenőrzöttől. Az eredmény verziónként gyorsítótárazódik.
  - A `Need` sorrendje: `building` → `Building`; `!mapCurrent` → `Rebuild`. Ha `!idle`: `version == appliedVersion` esetén `None`, különben `Apply`, a `revision` hívása nélkül. Ha `idle`: aktuális tartalom → `None`; az elutasított tartalom → `Failed`; különben `Apply`.

- [ ] **Step 1: Write the failing tests** (`PreviewSyncTests`, `[Fact]` mind)

```csharp
NothingIsAppliedAtFirst:            Need(false, true, true, 1, () => "a") == PreviewNeed.Apply; Due(1, () => "a") == true
AppliedContentStaysCurrentWhenOnlyTheVersionMoves:
    Applied(1, "a"); Need(false, true, true, 2, () => "a") == None; Due(2, () => "a") == false
ReturningToTheAppliedContentIsCurrent:
    Applied(1, "a"); Due(2, () => "b") == true; Need(false, true, true, 3, () => "a") == None
ARejectedRevisionIsNotDueUntilItChanges:
    Rejected(1, "b", "hiba"); Due(1, () => "b") == false; Need(false, true, true, 1, () => "b") == Failed; Error == "hiba";
    Due(2, () => "c") == true; Applied(2, "c"); Error == null
BuildingAndAStaleMapComeFirst:
    Applied(1, "a"); Need(true, false, true, 1, () => "a") == Building; Need(false, false, true, 1, () => "a") == Rebuild
WhileEditingTheStateIsReadWithoutHashing:
    int calls = 0; Applied(1, "a");
    Need(false, true, false, 2, () => { calls++; return "a"; }) == Apply; calls == 0;
    Need(false, true, false, 1, () => { calls++; return "a"; }) == None; calls == 0
TheRevisionIsHashedOncePerVersion:
    int calls = 0; Func<string> r = () => { calls++; return "x"; };
    Need(false, true, true, 5, r); Due(5, r); Need(false, true, true, 5, r); calls == 1
ResetForgetsWhatWasApplied:         Applied(1, "a"); Reset(); Due(1, () => "a") == true
TheBannerSpeaksOnlyWhenThereIsSomethingToDo:
    Banner(None, null) == null; Banner(Apply, null) == null;
    Banner(Building, null) == ("A tesztvilág épül…", null);
    Banner(Rebuild, null) == ("A tesztvilág régebbi a pályánál. A festéshez és a módosítások kipróbálásához építsd újra.", "Újraépítés");
    Banner(Failed, "Ismeretlen mező: x") == ("A tesztvilág nem vette át a módosítást: Ismeretlen mező: x", "Ugrás oda")
```

- [ ] **Step 2: Run, verify it fails**

Run: `dotnet test ForesTycoon.Tests --filter "FullyQualifiedName~PreviewSyncTests"`
Expected: FAIL to compile, because `PreviewSync` is not defined.

- [ ] **Step 3: Implement `PreviewSync` in `ForesTycoon.Editor.Core/PreviewSync.cs`**

Fields:
- `long appliedVersion = -1`, `checkedVersion = -1`.
- `string? applied, rejected, checkedRevision`.

Add `#nullable enable`. The `Banner` texts are exactly as in the tests.

- [ ] **Step 4: Run, verify it passes**

Run: the same filter. Expected: PASS 9/9.

- [ ] **Step 5: Commit** – `git commit -m "Track what the test world still needs from the edited document"`

---

### Task 2: Egyetlen alkalmazási út a tesztvilágba

**Files:**
- Modify:
  - `ForesTycoon.Editor/RuleEditorView.Project.cs`: `ApplyProject`, `ApplyWorkflowResult`, the `LoadProject` reset.
  - `ForesTycoon.Editor/RuleEditorView.World.cs`: `RequestPreviewBuild`, `RefreshPreviewBuild`, `RefreshLook` → `SyncPreview`, `statusCache`.
  - `ForesTycoon.Editor/RuleEditorView.Shell.cs`: the frame loop and the status chip.
  - `ForesTycoon.Editor/RuleWorkspaceView.cs`, `RuleWorkspaceView.CommonRules.cs`, `RuleWorkspaceView.Lists.cs`, `RuleWorkspaceView.ResponseCards.cs`: remove `pendingCommonChange`, `rejectedRevision`, `FlushChanges` and `ApplyPending`.
  - `ForesTycoon.Editor/RuleBookView.cs` context: the `pendingCommonChange` callback parameter goes away.
- Test: `ForesTycoon.Tests/EditorMaintenanceTests.cs`

**Interfaces:**
- Consumes: Task 1 `PreviewSync`.
- Produces, private in `RuleEditorView`, tests reach them by reflection:
  - `PreviewSync preview` field.
  - `void SyncPreview(GameWorld world)`. It applies when `PreviewCurrent() && !world.BoundaryPending && preview.Due(document.Version, document.Revision)`.
  - `EditorPage? failedPage` field: the `ui.Page` at the moment of the rejection, for Task 3.
- Behaviour:
  - **`ApplyProject(world, publish: false)`.** After `MarkDocumentChanged`, wrap the `workflow.ApplyPreview` call:
    - On success: `preview.Applied(document.Version, document.Revision())`.
    - On an `Expected` exception: `preview.Rejected(...)` with `e.Message`, set `failedPage = ui.Page`, then rethrow. Today's callers keep their `Try`.
  - **`publish: true`.** `Published` with `PreviewError == null` counts as `Applied`; with a `PreviewError` it counts as `Rejected`.
  - **Pályaépítés.**
    - `RequestPreviewBuild` stores `document.Revision()` and `document.Version` in `previewBuild`, in place of the `Look` member.
    - A successful `RefreshPreviewBuild` calls `preview.Applied` with those stored values.
    - Delete `appliedLook` and `rejectedLook`. `PreviewLookKey` stays only if something else still reads it; otherwise remove it from `EditorDocument` too.
  - **`LoadProject`** calls `preview.Reset(); failedPage = null;`.
  - **Képkocka.** `ruleWorkspace.FlushChanges(world)` and `RefreshLook(world)` are both replaced by one `SyncPreview(world)`. It runs after `TrackHistory`, under today's `RefreshLook` guard: `!history.IsEditing && stroke.Count == 0 && no popup open`, and no item active and the mouse up.
  - **Üzenet.** After a successful automatic apply, the message is `history.UndoSummary + " · a tesztvilágban él"` when `UndoSummary` is not empty; otherwise the message stays as it was. On a rejection the message becomes the error.
  - **`statusCache.WorldCurrent`** becomes `preview.Need(building, PreviewCurrent(), idle: true, document.Version, document.Revision) == PreviewNeed.None`.
  - **Állapotjelző szövege `Need` szerint:**

    | Need | Szöveg |
    |---|---|
    | None | „tesztvilág naprakész” |
    | Apply | „tesztvilág: alkalmazásra vár” |
    | Building | „tesztvilág épül” |
    | Rebuild | „tesztvilág: újraépítés kell” |
    | Failed | „tesztvilág: hiba” |

    The chip is no longer clickable, because the action moves to the banner in Task 3. Colours: Good for None, Bad for Failed, Info otherwise.

- [ ] **Step 1: Write the failing tests** (`EditorMaintenanceTests`)
  - Rename the calls in `AColourReachesTheTestWorldWithoutARebuild` and `AColourChangedDuringABuildIsAppliedAfterwards` from `"RefreshLook"` to `"SyncPreview"`. Their assertions stay as they are.
  - Replace `ARejectedCommonRuleStaysPendingUntilItIsRepaired` with:

```csharp
[Fact] ARejectedChangeWaitsUntilItIsRepaired:
    world + BuiltEditor; document, graph, output as today; Edit(graph, g => g.Output = "missing");
    Invoke(editor, "SyncPreview", world); var sync = Field<PreviewSync>(editor, "preview");
    Assert.NotNull(sync.Error); Set(editor, "message", "más üzenet"); Invoke(editor, "SyncPreview", world);
    Assert.Equal("más üzenet", Field<string>(editor, "message"));          // nem próbálja újra
    Edit(graph, g => { g.Output = output; g.Name = "Javítva"; }); Invoke(editor, "SyncPreview", world); world.ExecutePendingCommands();
    Assert.Null(sync.Error); Assert.Contains(world.RuleProjectDocument.Behaviors.Graphs, g => g.Name == "Javítva");
[Fact] AnEditedNumberReachesTheTestWorldWithoutAnApplyButton:
    BuiltEditor; document.History.Edit("szám", () => document.Tuning.Set("DieselPrice", 0.95));
    Invoke(editor, "SyncPreview", world); world.ExecutePendingCommands(); Assert.Equal(0.95, world.Tuning[Tune.DieselPrice]);
    Invoke(editor, "SyncPreview", world); Assert.False(world.HasQueuedOrRunningCommands);
[Fact] APublishWhoseTestWorldFailedIsNotCurrent:
    BuiltEditor; make the preview fail as in ARejectedChange…; Invoke(editor, "ApplyWorkflowResult",
        new ProjectOperation(ProjectOperationKind.Published, PreviewError: new InvalidOperationException("x")));
    Assert.Equal(PreviewNeed.Failed, sync.Need(false, true, true, document.Version, document.Revision));
```

`BuiltEditor` already exists. `EditorTuning.Set(string key, double value)` takes the tuning key without the `tuning.` prefix (`"DieselPrice"`); if the spec key differs, use `Tune.DieselPrice`'s key and ledger it.

- [ ] **Step 2: Run, verify it fails**

Run: `dotnet test ForesTycoon.Tests --filter "FullyQualifiedName~EditorMaintenanceTests"`
Expected: the new and renamed tests FAIL, because there is no `SyncPreview` or `preview` member.

- [ ] **Step 3: Implement the behaviour above.** Removing the `RuleWorkspaceView` members leaves its callers. `ShowCommonRule`, `+ Készlet`, `+ Áramlás` and the response cards only drop their `pendingCommonChange = true`. Their edits already raise `document.Version` through `Behaviors.Changing` and `Dynamics.Changing`.

- [ ] **Step 4: Run, verify it passes**

Run: `dotnet test ForesTycoon.Tests --filter "FullyQualifiedName~EditorMaintenance|FullyQualifiedName~PreviewSync|FullyQualifiedName~EditorState|FullyQualifiedName~FullRuleEditor"`
Expected: PASS.

- [ ] **Step 5: Commit** – `git commit -m "Apply every finished edit to the test world through one path"`

---

### Task 3: A közös figyelmeztető sáv

**Files:**
- Modify:
  - `ForesTycoon.Editor/RuleEditorView.Shell.cs`: `PreviewBanner(world)` after `PageHeader` in `PageBody`.
  - `ForesTycoon.Editor/MapEditorView.cs`: delete the map's own banner at lines 135–138. Keep `current` for the painting guard.
  - `ForesTycoon.Editor/BiomeEditorView.cs`: delete the „Tesztvilág építése a pályából” button.
- Test: `ForesTycoon.Tests/EditorMaintenanceTests.cs`

**Interfaces:**
- Consumes:
  - `PreviewSync.Banner(need, error)`.
  - `RuleEditorView.preview` and `failedPage` from Task 2.
- Produces: `private void PreviewBanner(GameWorld world)`. It draws nothing when `Banner` is null. Otherwise:
  - An amber, full-width, framed row: `EditorStyle.Text(HudTheme.AmberAccent, "⚠ " + text)`, and the button right-aligned.
  - `Újraépítés` → `ApplyScenario(world, "")`.
  - `Ugrás oda` → `Show(failedPage ?? ui.Page)`. The button appears only when `failedPage != ui.Page`.
  - With `assetError != null` and Need `None`, the same row shows „Egy modell vagy hang hiányzik: {assetError}” with `Ugrás oda` → `Show(EditorPage.Parameters)`, and it selects the „Animációk és hangok” tab. If the tab cannot be opened from outside, record a ruling and navigate to the page only.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact] TheBannerAppearsOnEveryPageOnlyWhenTheTestWorldNeedsSomething:
    BuiltEditor + RecordingUiBackend frames as in EveryListAndDetailPageDrawsEvenWhenTheDetailStopsEarly;
    on EditorPage.Soils and EditorPage.Rules: draw 2 frames; Assert.DoesNotContain("régebbi a pályánál", Field<string>(editor, "bannerForTest") ?? "");
    edit the map without rebuilding (document.Scene.EditWorld(s => s.Seed++)); draw 2 frames on both pages;
    Assert.Contains("régebbi a pályánál", Field<string>(editor, "bannerForTest"));
```

`bannerForTest` is the banner text drawn in the last frame. Ruling allowed: if a recording field is unwanted, read the text through `PreviewSync.Banner` plus a `Need` call instead.

- [ ] **Step 2: Run, verify it fails.** Run: `--filter "FullyQualifiedName~TheBannerAppears"`. Expected: FAIL.

- [ ] **Step 3: Implement `PreviewBanner`** and delete the two page-local banners.

- [ ] **Step 4: Run, verify it passes**

Run:
- The Task 2 filter plus `|FullyQualifiedName~TheBannerAppears`.
- `dotnet run --project ForesTycoon -c Release -- --smoke-test` in the background.

Expected:
- Tests PASS.
- The smoke test exits 0.
- In `world-map-structures.png` the amber banner sits under the page title, not inside the map.

- [ ] **Step 5: Commit** – `git commit -m "Show one banner for every page when the test world needs a rebuild or failed"`

---

### Task 4: A kézi alkalmazás gombjai és számlálói megszűnnek

**Files:**
- Modify:
  - `ForesTycoon.Editor/TuningEditorView.cs`:
    - Remove the „Paraméterek alkalmazása” button.
    - Remove the `VehiclesTab` apply lambda.
    - Line 89 `Try(ApplyProject)` keeps only its message.
  - `ForesTycoon.Editor/VehicleGeometryView.cs` and `VehicleGeometryView.Context.cs`:
    - Remove the „N módosítás még nincs alkalmazva” text, the „Alkalmazás a tesztvilágban” button and the `Unapplied` context member.
    - Keep the tooltip about the axle layout as plain help next to the tabs.
  - `ForesTycoon.Editor/PresentationEditorView.cs`: remove the „Kötések alkalmazása a tesztvilágban” button.
  - `ForesTycoon.Editor/RuleTuningView.cs`:
    - Remove the „· N még nincs alkalmazva” text and the `UnappliedTuning` member.
    - Change the reset tooltip to „A listában látható hangolt értékeket visszaállítja az alapértékre.”
  - `ForesTycoon.Editor/CurrentRulesView.cs` and `ForesTycoon.Editor.Core/RuleCatalogSession.cs`: remove `UnappliedTuning`.
  - `ForesTycoon.Editor/RuleEditorSmokeTest.cs`: remove the two `UnappliedTuning` checks. The `world.Tuning` value checks next to them stay.
  - `ForesTycoon.Editor/SpeciesEditorView.cs`, `TreeShapeEditorView.cs` and `MapEditorView.cs`:
    - Replace each `if (Try(() => ApplyProject(world, false))) message = X;` with `message = X;`.
    - Rewrite any X that promises the test world already has the change. „a tesztvilág fái már ezzel nőnek” becomes „{név} módosítva.”
- Test: `ForesTycoon.Tests/EditorArchitectureTests.cs`

**Interfaces:**
- Consumes: Task 2 `SyncPreview`, which now applies these edits at the end of the same frame.
- Unchanged:
  - `RuleBookView.ApplyRuleBook` and `BehaviorEditorView.ApplyProject`: the 4. szakasz rewrites these pages. They already report through `ApplyProject`, and so through `PreviewSync`.
  - `RuleEditorView.History.ApplyHistory`, `AddSpring` and `ApplyEditsForTest`: these need the apply inside the call.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact] NoPageHasItsOwnTestWorldApplyButton:
    foreach *.cs under ForesTycoon.Editor (not bin/obj), text must not contain any of:
    "még nincs alkalmazva", "Paraméterek alkalmazása", "Kötések alkalmazása a tesztvilágban",
    "\"Alkalmazás a tesztvilágban\"", "alkalmazni külön kell", "UnappliedTuning"
```

Locate the editor folder the way the existing source-scanning tests in `EditorArchitectureTests` do.

- [ ] **Step 2: Run, verify it fails** (`--filter "FullyQualifiedName~NoPageHasItsOwn"`). Expected: FAIL, naming the first file and text.

- [ ] **Step 3: Make the edits listed above.**

- [ ] **Step 4: Run, verify it passes**

Run:
- The stage filter: `"FullyQualifiedName~Editor|FullyQualifiedName~RuleWorkshop|FullyQualifiedName~RuleFieldAnalysis|FullyQualifiedName~BehaviorAuthoring|FullyQualifiedName~CanvasZoom|FullyQualifiedName~ResponseRuleCard|FullyQualifiedName~SystemModel|FullyQualifiedName~NativeProcessHook|FullyQualifiedName~FullRuleEditor|FullyQualifiedName~PreviewSync"`.
- `dotnet build -c Release`.
- `--smoke-test`.

Expected:
- All tests PASS.
- The build has 0 warnings.
- The smoke test exits 0. Of the captures, only the pages that lost a button or gained the banner differ: map, biomes, parameters, vehicles. Look at each.

- [ ] **Step 5: Mark it done in the review** (`docs/editor-review-2026-12-20.hu.md`)
  - The header should say the 3. szakasz is done.
  - At the end of item 3 in section 6, add „ · **kész**”.

- [ ] **Step 6: Commit** – `git commit -m "Drop the per-page apply buttons now that edits apply themselves"`

---

## Nem része ennek a szakasznak

- „A visszavonás gombja kiírja, mit von vissza”: a gomb tooltipje már mutatja, a felirat a 4. szakasz keretmunkája.
- A sárga pont és az „alap” gomb mindenhol: a 6. szakasz.
- A szabálykönyv saját hibajelzése (`ruleBookError`): a 4. szakasz Szabályok oldala váltja ki.
