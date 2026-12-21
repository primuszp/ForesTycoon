# Egy Szabályok oldal (4a) – megvalósítási terv

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Szabályok, Összefüggések, Folyamatkapcsolatok, Munkaciklusok, Készletek és áramlások és a Szabálytár oldal helyett egyetlen Szabályok oldal legyen. Az oldalon egy lista van, téma szerint csoportosítva, és mind a négy fajtához (változtat, számol, géplépés, készlet) ugyanaz a kártya tartozik Áttekintés · Gráf · Próba füllel. A beállítások egyetlen űrlapon szerkeszthetők (K4), és egy „+ Új” menü kezeli a létrehozást.

**Architecture:**
- Egy ImGui nélküli `RuleIndex` (Editor.Core) a dokumentumból sorokat épít minden fajtához. Egy sor: kulcs, név, fajta, téma, bekapcsolt állapot.
- A `RuleWorkspaceView` egyetlen lista-részletek oldalt rajzol ebből a listából.
- A részletek területét egy közös kártyakeret adja, a füleken belül a mai nézetek futnak változatlanul: `InfluenceArea`, `DrawRuleCalculation`, `ResponseRuleCard`, `ProcessRuleCard`, `BehaviorEditorView`, `DynamicsEditorView`, `RuleLibraryView`.
- A kijelölés egyetlen kulcs: `ui.Rules.CommonSelection`. A szabálykönyv szabályai a `"rule:<id>"` kulcsot kapják.

**Tech Stack:** C#/.NET 8, ImGui.NET, xUnit.

**Spec:** `docs/editor-review-2026-12-20.hu.md`
- 4. rész: „Tizennyolc oldalból tizenegy” és „Szabályok”.
- 3. rész: K4.
- 6. rész: 4. lépés.

## Global Constraints

- A mentett formátum nem változik, a régi fájlok megnyílnak.
- Az `ForesTycoon.Editor.Core` nem hivatkozhat ImGui-ra, GL-re vagy a hostra.
- A felület szövegei magyarok.
- Nincs új függőség.
- A gráfmotorok maradnak: hatásgráf, számítási gráf, állapotábra.
- Csak célzott `--filter` teszteket futtatunk. A teljes, kb. 20 perces tesztsort nem.
- A commitok nem kapnak Claude Co-Authored-By sort. Push és merge csak kérésre történik.
- Ág: `editor-4a-szabalyok`, a helyi `main`-ből.

## Ebből a tervből kimarad, a 4b-be kerül

- Az Áttekintés „Számok” oszlopa: a szabály saját állandói és hangolható értékei, név és egység szerint, helyben szerkeszthetően. Ugyanide a MIBŐL / MIRE hivatkozások.
- A „csak módosított” szűrő, mert ehhez fajtánként kell „eltér az alaptól” lekérdezés.
- A készlet kis ábrája (beáramlás → készlet → kiáramlás) és a „Mi olvassa?”.
- Egyedi objektumhoz kötés: előbb objektumválasztás, utána másolat.
- Az állapotábrán a feltétel szövege a nyílon, és az Illesztés gomb minden gráfon.

Az Objektumok, a Rendszertérkép és a Mezőhasználat oldal az 5. szakaszig marad (Kapcsolatok).

## Review Focus

1. **Máshonnan nyitott szabály.** Ha a rendszertérképről, az objektumokból, a mezőhasználatból, a szabálytárból vagy egy gráf hivatkozásáról nyitsz meg egy szabályt, a Szabályok oldalra kell jutnod, a szabálynak kijelölve és láthatóan kell állnia. Ez akkor is igaz, ha a fajtaszűrő vagy a keresés épp elrejtené. Teszt: 2. feladat, `OpeningARuleFromElsewhereShowsItEvenWhenTheFilterHidesIt`.
2. **A kijelölt elem törlése vagy visszavonása.** Szabály, készlet vagy áramlás eltűnésekor a kijelölés az első látható elemre esik, összeomlás nélkül. Teszt: 2. feladat, `RemovingTheSelectedItemFallsBackToTheFirstVisibleOne`.
3. **Üres projekt.** Szabály nélkül a lista ezt írja: „Még nincs szabály. Az „+ Új” gombbal kezdhetsz.” A kártya helyén ugyanez áll. Teszt: 1. feladat, `AnEmptyDocumentHasNoItems`, és a 2. feladat rajzolási tesztje.
4. **Üres vagy csak szóközből álló név a Beállításokban.** A név nem változik, a mező alatt piros szöveg jelzi: „A név nem lehet üres.” Teszt: 4. feladat, `TheSettingsFormRejectsAnEmptyName`.
5. **Kulcsütközés.** Egy szabály, egy gráf és egy készlet azonos azonosítóval sem keveredik össze a listában, mert a kulcsok előtagja eltér (`rule:`, `behavior:`, `stock:`). Teszt: 1. feladat, `KeysOfDifferentKindsNeverCollide`.

---

### Task 1: `RuleIndex` – egy lista minden szabályfajtához

**Files:**
- Create: `ForesTycoon.Editor.Core/RuleIndex.cs`
- Test: `ForesTycoon.Tests/RuleIndexTests.cs`

**Interfaces:**
- Produces:
  ```csharp
  internal enum RuleKind { Change, Calculate, Machine, Stock }   // változtat, számol, géplépés, készlet
  internal sealed record RuleItem(string Key, string Name, RuleKind Kind, int Topic, bool? Enabled);
  internal static class RuleIndex
  {
      internal static readonly string[] KindLabels = { "Változtat", "Számol", "Géplépés", "Készlet" };
      internal static IReadOnlyList<RuleItem> Build(EditorDocument document, Func<BehaviorGraph, int?> graphTopic);
      internal static IReadOnlyList<RuleItem> Filter(IReadOnlyList<RuleItem> items, RuleKind? kind, string query);
      internal static int ScopeTopic(string scope);
  }
  ```
- Sorok:
  - Szabálykönyv-szabály (`document.Rules`): kulcs `rule:<Id>`, fajta `Change`, `Enabled` = `rule.Enabled`.
  - Viselkedésgráf (`document.Behaviors.Draft.Graphs`): kulcs `behavior:<Id>`, fajta `Calculate`, `Enabled` = `!graph.Disabled`.
    - Ugyanazok a gráfok kerülnek a listába, amelyeket ma az Összefüggések és a Folyamatkapcsolatok mutat. A `tuning.*` hookok közül csak azok, amelyekben van nem Native csomópont, mint ma a `ProcessGraphs()`-ban. Ezt a szűrőt át kell hozni ide.
  - Munkaciklus (`document.Behaviors.Draft.Controllers`): kulcs `controllerId:<Id>`, fajta `Machine`, `Enabled` null. A név a mai `RuleWorkspaceView.BoundName` szabálya szerint készül; a függvényt át kell hozni ide `RuleIndex.BoundName` néven.
    - Minden hiányzó gépfajtához (forwarder, processor, truck, ahogy ma a `ControllerList` „Új munkaciklus” része dönti el) egy `controller:<kind>` sor jön létre. A neve a gép neve + „ · beépített vezérlés”.
  - Készlet és áramlás: kulcs `stock:<Id>` és `flow:<Id>`, fajta `Stock`, `Enabled` null.
- Téma (0–6, a `system-model.json` `subsystems` sorrendjében):
  1. Ha `document.Authoring.Entries` tartalmaz bejegyzést az elem azonosítójára (`rule.Id`, `graph.Id`, `"stock."+id`, `"flow."+id`), annak `Topic`-ja.
  2. Különben gráfnál a `graphTopic(graph) ?? 5`, munkaciklusnál 2, készletnél és áramlásnál 5.
  3. Szabálynál a `ScopeTopic(rule.Scope)`, a hatókör azonosítójának szótöve szerint:

     | Szótő | Téma |
     |---|---|
     | `tree`, `stand`, `forest`, `animal`, `wild` | 0 |
     | `tile`, `soil`, `water`, `weather` | 1 |
     | `road`, `vehicle`, `machine`, `track` | 3 |
     | `mill`, `industry`, `market` | 4 |
     | egyéb | 5 |

     A `RuleEngine.Scopes` valódi azonosítóit végig kell nézni, és az eltérést rulingként rögzíteni.
- `Filter`:
  - `kind == null` esetén minden fajta marad.
  - A `query` kis- és nagybetűtől függetlenül illeszkedik a névre, a kulcsra és a fajta címkéjére.
  - A sorrend marad.
- `Build` rendezése: téma, azon belül név szerint, `StringComparer.CurrentCulture` alapján.

- [ ] **Step 1: Write the failing tests** (`RuleIndexTests`)

```csharp
EveryKindGetsARow:
    document with one WorldRule "r1" (Scope "tile"), one pure behavior graph, one controller, one stock "s", one flow "f";
    Build(document, _ => 0) has keys "rule:r1", "behavior:<id>", "controllerId:<id>", "stock:s", "flow:f" with kinds Change, Calculate, Machine, Stock, Stock
AnEmptyDocumentHasNoItems:
    a fresh EditorDocument with no rules, graphs, controllers, stocks →
    Build(...).Where(i => !i.Key.StartsWith("controller:")) is empty
KeysOfDifferentKindsNeverCollide:
    rule, graph and stock all with Id "x" → three items, three distinct keys
AnAuthoredTopicWinsOverTheDerivedOne:
    Authoring.Entries["r1"] = new RulePresentation { Topic = 4 } → item "rule:r1".Topic == 4
ScopesFallIntoTopics:
    ScopeTopic("tree") == 0; ScopeTopic("tile") == 1; ScopeTopic("vehicle") == 3; ScopeTopic("zzz") == 5
FilterKeepsOrderAndMatchesNameKeyAndKind:
    Filter(items, RuleKind.Stock, "") only Stock items in the same order;
    Filter(items, null, "SZÁMOL") == all Calculate items; Filter(items, null, "r1") contains "rule:r1"
AMissingMachineGetsABuiltInRow:
    document without a truck controller → an item with Key "controller:truck", Kind Machine
```

Build the document the way the existing `EditorStateTests` or `EditorAuthoringCommandTests` do, through `EditorDocument.Load(RuleProject)`.

- [ ] **Step 2: Run, verify it fails**

Run: `dotnet test ForesTycoon.Tests -c Release --filter "FullyQualifiedName~RuleIndexTests"`
Expected: compile error, `RuleIndex` is not defined.

- [ ] **Step 3: Implement `RuleIndex`.** The kind- and machine-dependent rules move here as they are: `ProcessGraphs`, `BoundName`, and the missing-machine check. Their old callers in `RuleWorkspaceView` call `RuleIndex` from now on. The test `AnObjectVariantIsToldApartFromItsTypeRule` keeps its name and calls `RuleIndex.BoundName`.

- [ ] **Step 4: Run, verify it passes.** Run: the same filter plus `|FullyQualifiedName~AnObjectVariantIsToldApart`. Expected: PASS.

- [ ] **Step 5: Commit** – `git commit -m "Index every kind of rule in one list"`

---

### Task 2: Egy oldal, egy lista, egy kijelölés

**Files:**
- Create: `ForesTycoon.Editor/RuleListView.cs`, the list: kind tabs, search, topic groups, rows.
- Modify:
  - `ForesTycoon.Editor/EditorUiState.cs`:
    - Remove `Responses`, `Processes`, `Controllers`, `Stocks` and `Library` from `EditorPage`.
    - Add `RuleKind? KindFilter` to `RuleWorkspaceUiState`.
    - `LastCommon` goes away.
  - `ForesTycoon.Editor/RuleWorkspaceView.cs`, `RuleWorkspaceView.Lists.cs` and `RuleWorkspaceView.CommonRules.cs`:
    - `Draw` on the Rules page calls one `RulesPage(world)`.
    - `CommonListPage`, `ResponseList`, `ProcessList`, `ControllerList`, `StockList` and `CommonPage` are deleted.
    - `ShowCommonRule(key)` always goes to `EditorPage.Rules`.
  - `ForesTycoon.Editor/RuleBookView.RuleBook.cs` and `RuleBookView.RuleGroups.cs`:
    - The rule book's own list (`GroupedRuleList`, `RuleGroupsToolbar`) leaves the page.
    - The detail is drawn by `DrawRuleDetail(world, WorldRule rule)`, which today's `Draw` calls after its list.
    - `ShowRuleBook(index)` sets `CommonSelection = "rule:" + id`.
  - `ForesTycoon.Editor/RuleEditorView.Shell.cs`:
    - The sidebar loses the five entries.
    - The Szabályok help text becomes: „Minden szabály egy listában: változtat, számol, géplépés, készlet; téma szerint.”
    - The Szabályok badge counts `RuleIndex.Build(...).Count`, without the `controller:` rows.
    - The `listPage` branch of `ShowPage` goes away.
  - Every navigation caller listed under „2. Sidebar and navigation” of the Explore map: `RuleEditorView.Project.cs:54-62` and `:197`, `RuleLibraryView`, `BehaviorEditorView.OpenRule`, `RuleCatalogInspectorView`, `RuleOverviewView`, `RuleObjectBrowserView`. Each keeps its key and lands on the Rules page through `ShowCommonRule`.
  - `ForesTycoon.Editor/RuleEditorSmokeTest.cs`: replace `EditorPage.Responses` and the others with `EditorPage.Rules`. Capture names stay.
- Test: `ForesTycoon.Tests/EditorMaintenanceTests.cs`

**Interfaces:**
- Consumes: Task 1 `RuleIndex.Build`, `Filter`, `KindLabels`.
- Produces:
  - `RuleWorkspaceView.ShowCommonRule(string key)`:
    - Selects the key.
    - Clears `ui.Rules.KindFilter` and `ui.Rules.CommonFilter` if the item would be hidden.
    - Sets `ScrollRuleCard`.
    - Navigates to Rules.
  - Private `RuleWorkspaceView.RulesPage(GameWorld world)`:
    - Uses `EditorStyle.ListDetail("rule-list", "rule-card", RuleCardWidgets.ListWidth, list, detail)`.
    - The list is `RuleListView.Draw`.
    - The detail is `DrawCommonSelection(world)`, extended with the `rule:` prefix → `book.DrawRuleDetail`.
    - When the selection is missing from the index, it falls back to the first visible item, or null.
  - `RuleListView`, in this order:
    1. The „+ Új ▾” button, a placeholder that Task 5 fills.
    2. A search field bound to `ui.Rules.CommonFilter`.
    3. Tabs: `"Mind"` plus `RuleIndex.KindLabels`, bound to `KindFilter`.
    4. Topics as `ImGui.CollapsingHeader`, named after the `RuleWorkshopModel.Topics` labels and open by default. An empty topic is not drawn.
    5. Rows via `RuleCardWidgets.Entry(...)`:
       - A kind prefix in a muted colour: „↻” Változtat, „ƒ” Számol, „⚙” Géplépés, „▤” Készlet. If the font has no such glyph, a ruling replaces it with a one-letter tag: V, Sz, G, K.
       - The on/off toggle only where `Enabled != null`.
       - Toggling `rule:` uses the existing rule-book command. Toggling `behavior:` uses today's `RequestResponseAvailability`.
  - Under a `rule:` row whose `WorldRule.Group` is not empty, the author group appears as a muted subheading inside the topic, so the groups are not lost. The group is edited in the Task 4 form.

- [ ] **Step 1: Write the failing tests** (`EditorMaintenanceTests`, using the `BuiltEditor` and frame helpers that already exist)

```csharp
OneRulesPageListsEveryKind:
    draw EditorPage.Rules 2 frames; var items = RuleIndex.Build(document, _ => 0);
    Assert.Contains(items, i => i.Kind == RuleKind.Change); ... Calculate, Machine, Stock (the default project has all four)
    Assert.False(Enum.IsDefined(typeof(EditorPage), "Responses"))   // the old pages are gone
OpeningARuleFromElsewhereShowsItEvenWhenTheFilterHidesIt:
    ui.Rules.KindFilter = RuleKind.Stock; ui.Rules.CommonFilter = "nincs ilyen";
    Invoke(workspace, "ShowCommonRule", "behavior:" + someGraphId);
    Assert.Equal(EditorPage.Rules, ui.Page); Assert.Null(ui.Rules.KindFilter); Assert.Equal("", ui.Rules.CommonFilter);
    Assert.Equal("behavior:" + someGraphId, ui.Rules.CommonSelection)
RemovingTheSelectedItemFallsBackToTheFirstVisibleOne:
    select "stock:" + id of a created stock; delete it through the dynamics model; draw 2 frames;
    Assert.NotEqual("stock:" + id, ui.Rules.CommonSelection); no exception
TheRuleBookOpensThroughTheSameSelection:
    editor.ShowRuleBook(0) → ui.Rules.CommonSelection == "rule:" + document.Rules[0].Id and ui.Page == Rules
```

- [ ] **Step 2: Run, verify it fails**

Run: `--filter "FullyQualifiedName~OneRulesPage|FullyQualifiedName~OpeningARuleFromElsewhere|FullyQualifiedName~RemovingTheSelectedItem|FullyQualifiedName~TheRuleBookOpensThrough"`
Expected: FAIL. Either compile errors (`KindFilter`) or assertion failures.

- [ ] **Step 3: Implement the steps above.** Delete the old code; do not keep it parallel. The old `RuleBookView.Draw` list layout and `CommonListPage` both go away.

- [ ] **Step 4: Run, verify it passes**

Run:
- The Step 2 filter.
- The stage filter: `"FullyQualifiedName~Editor|FullyQualifiedName~RuleWorkshop|FullyQualifiedName~RuleFieldAnalysis|FullyQualifiedName~BehaviorAuthoring|FullyQualifiedName~CanvasZoom|FullyQualifiedName~ResponseRuleCard|FullyQualifiedName~SystemModel|FullyQualifiedName~NativeProcessHook|FullyQualifiedName~FullRuleEditor|FullyQualifiedName~PreviewSync|FullyQualifiedName~RuleIndex|FullyQualifiedName~NoEditorPageHasItsOwn|FullyQualifiedName~ProjectWorkflow|FullyQualifiedName~RuleBookEditor|FullyQualifiedName~RuleInfluenceEditor"`.

Expected: PASS.

- [ ] **Step 5: Commit** – `git commit -m "Show every rule kind on one Rules page with one list and selection"`

---

### Task 3: A közös kártya: fejléc, Áttekintés · Gráf · Próba, ⋯ menü

**Files:**
- Create: `ForesTycoon.Editor/RuleCardView.cs`, the card frame.
- Modify:
  - `ForesTycoon.Editor/RuleBookView.Influences.cs`: the `InfluenceArea` tabs go away, see the mapping below.
  - `ForesTycoon.Editor/RuleBookView.Headers.cs`: the `RuleHeader` buttons move into the ⋯ menu.
  - `ForesTycoon.Editor/RuleWorkspaceView.ResponseCards.cs`: the facts move into Áttekintés.
  - `ForesTycoon.Editor/RuleCardPresentation.cs`.
  - `ForesTycoon.Editor/EditorUiState.cs`: the values of `RuleCardTab`.
- Test: `ForesTycoon.Tests/EditorMaintenanceTests.cs`

**Interfaces:**
- Consumes: Task 2 `DrawCommonSelection`, `RuleItem`.
- Produces:
  ```csharp
  internal enum RuleCardTab { Overview, Graph, Trial }
  internal sealed class RuleCardView
  {
      internal void Draw(RuleItem item, Action overview, Action graph, Action? trial, IReadOnlyList<(string Label, Action Run)> menu);
  }
  ```
- Fejléc:
  - Első sor: a név Title fonttal; mellette a fajta címkéje (Muted); ha az `Enabled` nem null, egy „● be” vagy „○ ki” kapcsoló; jobbra a „⋯” gomb, amely felugró menüt nyit.
  - Második sor: a hatókör olvasható neve és az ütemezés. Szabálynál a mai `ObjectDisplay` és `ScheduleHelp` szövegét használja, gráfnál a hookot és a fajtát.
- Fülek (`EditorStyle.Tabs`): „Áttekintés”, „Gráf”, „Próba”. A „Próba” fül csak akkor látszik, ha `trial != null`. A kiválasztott fül fajtánként marad meg.
- Fajtánként:

  | Fajta | Áttekintés | Gráf | Próba |
  |---|---|---|---|
  | `rule:` | a leírás mondata, alatta `WorldRuleFacts`; ez a mai „Leírás” fül tartalma | `InfluenceArea` a mai „Kapcsolatok” tartalmával, vagy `DrawRuleCalculation`, a ma is használt döntés szerint | a mai „Próba” fül (`InfluencePreviewArea` / `PassagePreviewArea` + `StumpComparisonArea`) |
  | `behavior:` | `RuleCardPresentation.FactsTable`, amit ma a `ResponseRuleCard` vagy a `ProcessRuleCard` rajzol | `behaviors.DrawEmbedded(world)` | nincs |
  | `controllerId:` | egy mondat a gép nevével és az állapotok számával | `DrawEmbedded` | nincs |
  | `controller:` | „A gép a beépített vezérléssel dolgozik.” | a mai `DrawControllerKind(kind)` kiindulási választása | nincs |
  | `stock:` / `flow:` | `dynamicsEditor.DrawSelected` | nincs | nincs |

  - A `behavior:` sornál a kikapcsolás-választó (`off.confirm` / `off.cancel` horgonyok) a fejléc kapcsolójához kerül, ugyanazokkal a horgonykulcsokkal.
  - A `stock:` / `flow:` sornál a Gráf fül helyén a kártyán csak az Áttekintés fül marad.
- ⋯ menü fajtánként:
  - `rule:`: „Beállítások…” (4. feladat), „Másolat”, „Visszaállítás a mintára” (csak ha van minta), „Sablonként mentés”, „Törlés”.
  - `behavior:`: „Sablonként mentés”, „Alap visszaállítása”.
  - `controllerId:`: „Sablonként mentés”.
  - `stock:` / `flow:`: „Törlés”.

  Mindegyik a mai parancsot hívja.

- [ ] **Step 1: Write the failing tests**

```csharp
EveryRuleKindDrawsInTheCommonCard:
    for one item of each RuleKind (from RuleIndex.Build): ShowCommonRule(item.Key); for tab in {Overview, Graph, Trial}: set the card tab, draw 2 frames;
    no exception; Assert.Equal(item.Key, ui.Rules.CommonSelection)
TheRuleBookTabsAreTheCardTabs:
    Assert.Equal(new[] { "Overview", "Graph", "Trial" }, Enum.GetNames<RuleCardTab>())
```

- [ ] **Step 2: Run, verify it fails.** Expected: compile error, `RuleCardTab` is not an enum.

- [ ] **Step 3: Implement `RuleCardView`** and wire it into `DrawCommonSelection`. The `InfluenceArea` tab bar is deleted. Its four bodies are called from the card as the mapping says.

- [ ] **Step 4: Run, verify it passes**

Run: the Task 2 stage filter plus `|FullyQualifiedName~EveryRuleKindDrawsInTheCommonCard|FullyQualifiedName~TheRuleBookTabsAreTheCardTabs`, then `dotnet run --project ForesTycoon.Editor -c Release -- --smoke-test`.

Expected:
- Tests PASS.
- The smoke test passes.
- Look at the `world-rulebook`, `common-water-response`, `common-stock` and `response-card-off` captures: the card header and the three tabs are in place.

- [ ] **Step 5: Commit** – `git commit -m "Give every rule kind the same card with Overview, Graph and Trial"`

---

### Task 4: Egy beállítás-űrlap és egy hatásmód-választó (K4)

**Files:**
- Create: `ForesTycoon.Editor/RuleSettingsForm.cs`.
- Modify:
  - `ForesTycoon.Editor/RuleBookView.Influences.cs`:
    - `RuleSettings` is removed.
    - The mode radio group becomes the shared field.
  - `ForesTycoon.Editor/RuleBookView.Calculation.cs`:
    - The name, scope and schedule fields at `:42-48` go away.
    - The mode combo at `:64-69` becomes the shared field.
- Test: `ForesTycoon.Tests/ArchitectureTests.cs` and `ForesTycoon.Tests/EditorMaintenanceTests.cs`.

**Interfaces:**
- Produces:
  - `RuleSettingsForm.Draw(WorldRule rule)`. It is a modal, opened by the „Beállítások…” item of the ⋯ menu, titled „Szabály beállításai”, with these fields in order:
    1. **Név.** An empty or whitespace-only name is not saved, and the error under the field reads exactly „A név nem lehet üres.”
    2. **Hatókör.** Today's `RuleSettings` filter (`Entity != null && (writable || actions)`), with `ObjectDisplay` labels and its help tooltip. A change goes through `SetRuleScope`.
    3. **Ütemezés.** `DrawSchedule`.
    4. **Csoport.** A text field that writes `WorldRule.Group` through the existing `ruleBook.MoveToGroup`.
    5. **Saját mezők.** `DrawCustomFields`.
    6. **Feltétel.** Today's „Feltétel és számítási csomópontok szerkesztése” button, which switches the card's Gráf tab to the calculation view.

    Closing: a „Bezárás” button.
  - `RuleBookView.EffectModeField(WorldRule rule, RuleEffect effect)`. This one radio row is used by both the graph inspector and the calculation view.
    - The modes are `set`, `add`, `approach`, `flow`, plus `action` for an action effect.
    - Labels: the four labels on today's graph inspector, plus „Művelet”.
    - It calls `influenceEditor.SetMode` and keeps today's `ArgumentException` catch.

- [ ] **Step 1: Write the failing tests**

```csharp
ArchitectureTests.RuleNameScopeAndScheduleAreEditedInOnePlace:
    over ForesTycoon.Editor/*.cs: the strings "##rule-name", "##rule-scope", "Ütemezés" may only occur in RuleSettingsForm.cs (and DrawSchedule's own file)
ArchitectureTests.TheEffectModeHasOneEditor:
    "SetMode(" occurs in exactly one file of ForesTycoon.Editor: RuleBookView.Influences.cs (EffectModeField)
EditorMaintenanceTests.TheSettingsFormRejectsAnEmptyName:
    rule = document.Rules[0]; string before = rule.Name;
    Invoke(book, "TryRename", rule, "   ") returns false; Assert.Equal(before, document.Rules[0].Name)
```

`TryRename(WorldRule rule, string name) -> bool` is a private helper of the form that the name field calls. Before writing the first test, check the existing ID names of the name and scope fields in the code. If they differ, use the real IDs and ledger it.

- [ ] **Step 2: Run, verify it fails.** Expected: both scan tests FAIL, naming `RuleBookView.Calculation.cs`; `TryRename` is missing.

- [ ] **Step 3: Implement the form and the shared mode field.** Delete the duplicates.

- [ ] **Step 4: Run, verify it passes.** Run: the Task 3 filter plus the three new tests. Expected: PASS.

- [ ] **Step 5: Commit** – `git commit -m "Edit a rule's settings in one form and its effect mode in one field"`

---

### Task 5: „+ Új” menü, sablontár, és a régi oldalak nyomainak eltakarítása

**Files:**
- Modify:
  - `ForesTycoon.Editor/RuleListView.cs`: the „+ Új ▾” menu.
  - `ForesTycoon.Editor/RuleLibraryView.cs`: it opens from the menu under the `library` key.
  - `ForesTycoon.Editor/BehaviorEditorView.Controllers.cs`: the built-in work-cycle text.
  - `ForesTycoon.Editor/RuleEditorSmokeTest.cs`: a `rule-new-menu` capture with the menu open.
  - `docs/editor-review-2026-12-20.hu.md`: stage 4a is done.
- Test: `ForesTycoon.Tests/EditorMaintenanceTests.cs` and `ForesTycoon.Tests/ArchitectureTests.cs`.

**Interfaces:**
- Produces: `RuleListView.NewMenuItems`, a `static readonly string[]`. Its exact values, in this order, with each item calling today's command:
  1. „Üres szabály” → `ruleBook.CreateEmpty()`.
  2. „Szabály mintából ›” → a submenu, today's `RuleEngine.StarterRules()` → `AddStarterRule`.
  3. „Folyamatkapcsolat ›” → a submenu over `WorldBehaviorPolicy.Hooks` without `tuning`, today's `behaviors.SelectHook(hook)`.
  4. „Munkaciklus ›” → a submenu over the missing machine kinds, which selects the `controller:<kind>` key.
  5. „Készlet” → `CreateStock()`.
  6. „Áramlás” → `CreateFlow()`, disabled when there is no stock.
  7. „Sablontár és sablon importálása…” → `ShowCommonRule("library")`.

  Every creation is its own click, and afterwards the new item is selected.
- `RuleLibraryView` keeps its content. Its heading reads „Sablontár”, with this sentence under it: „Sablonból kötést a célfolyamat megnevezésével hozhatsz létre; importálás és exportálás lent.”

- [ ] **Step 1: Write the failing tests**

```csharp
EditorMaintenanceTests.TheNewMenuOffersEveryKindOnce:
    Assert.Equal(new[] { "Üres szabály", "Szabály mintából ›", "Folyamatkapcsolat ›", "Munkaciklus ›", "Készlet", "Áramlás",
        "Sablontár és sablon importálása…" }, RuleListView.NewMenuItems)
ArchitectureTests.TheOldRulePagesLeftNoTrace:
    over ForesTycoon.Editor/*.cs (not bin/obj): none of "EditorPage.Responses", "EditorPage.Processes", "EditorPage.Controllers",
    "EditorPage.Stocks", "EditorPage.Library", "LastCommon", "CommonListPage", "GroupedRuleList", "\"Összefüggések\"",
    "\"Folyamatkapcsolatok\"", "\"Munkaciklusok\"", "\"Készletek és áramlások\"" occurs
```

- [ ] **Step 2: Run, verify it fails.** Expected: FAIL, because the list is missing and `"Összefüggések"` or the like is still in the code.

- [ ] **Step 3: Implement.** Remove the remaining references.

- [ ] **Step 4: Run, verify it passes**

Run:
- The stage filter plus all new test names.
- `dotnet build -c Release`.
- `--smoke-test`.

Expected:
- All PASS.
- The build has 0 warnings.
- The smoke test passes.
- Look at `rule-new-menu`, `world-rules`, `workshop-library`, `controller-none` (or its new place) and `new-stock`.

- [ ] **Step 5: Mark it in the review**

At the end of step 4 in section 6, add: „ · **4a kész** (egy oldal, közös kártya, egy űrlap, + Új); a Számok, a készletábra és az objektumkötés a 4b-ben”.

- [ ] **Step 6: Commit** – `git commit -m "Create every rule kind from one menu and drop the old rule pages"`
