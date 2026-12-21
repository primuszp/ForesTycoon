# Kapcsolatok oldal, keresés mindenben és egy „mi használja” lekérdezés (5. szakasz) – megvalósítási terv

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Rendszertérkép, az Objektumok és a Mezőhasználat egy Kapcsolatok oldallá válik, három füllel és közös kijelöléssel. Mindegyik ugyanabból az egy „mi használja” lekérdezésből (K12) dolgozik. A felső sávba kerül egy „Keresés mindenben… Ctrl+K” mező.

**Architecture:** Az `ForesTycoon.Editor.Core` új `RuleUsage` lekérdezése egyesíti a két forrást: a kézi katalógust (`GameRuleIndex`) és a szabályok mezőelemzését (`RuleFieldAnalysis`). Hozzáveszi a gráfokat, a munkaciklusokat, az áramlásokat és a játékszámokat. Minden használót egy, a Szabályok listán is használt kulccsal azonosít, így minden név kattintható. A `RuleEditorView` verziónként egyszer építi fel, és delegáltként adja tovább az oldalaknak. A keresés szintén Core-ban van (`EditorSearch`), a felület csak megjeleníti és megnyitja a találatot.

**Tech Stack:** C# / .NET 8, ImGui.NET, xUnit.

**Spec:** `docs/editor-review-2026-12-20.hu.md` (a „Kapcsolatok” és a „Közös keret” rész, a K12 sor és a 6. fejezet 5. lépése)

## Global Constraints

- A mentett formátum nem változik. A gráfmotorok maradnak.
- A `ForesTycoon.Editor.Core` nem hivatkozhat ImGui-ra, GL-re vagy a hostra. Az új Core-fájlok `#nullable enable`-lel kezdődnek.
- Az `ForesTycoon.Editor` projektben nincs nullable környezet: ott ne legyen `?` referencia­típuson (CS8632).
- Minden felületi szöveg magyar. Új függőség nincs.
- Az oldalkontextusok nem tartalmazhatnak `EditorDocument`-et vagy `RuleEditorView`-t; delegáltakat (`Func`/`Action`) kapnak.
- A betűkészletben nincs „●”, „▾”, „⋯”. A „…”, a „•” és a „→” használható.
- Csak célzott `--filter` tesztek; a teljes, ~20 perces készlet nem fut.
- Ág: `editor-5-kapcsolatok`, a `main`-ből.

## Review Focus

1. **Csak a katalógus szókincsében létező mező** (pl. `calendar.time`): megjelenik a Mezők fülön, írójaként a játék szabályával, összeomlás nélkül. → `RuleUsageTests.ACatalogOnlyFieldListsTheEngineAsWriter`
2. **Kikapcsolt szabály vagy gráf ugyanarra a mezőre:** „(ki)” jelzéssel listázva, de nem teszi a mezőt „több szabály írja” állapotúvá. → `RuleUsageTests.ADisabledWriterIsListedButNotShared`
3. **Üres, csak szóköz vagy ékezet nélkül beírt keresés:** az üres nem ad találatot és nem nyit listát; a „fak” megtalálja a „Fák …” nevű szabályt. → `EditorSearchTests.AnEmptyQueryFindsNothing`, `EditorSearchTests.AccentsDoNotMatter`
4. **Régi belépési pontok** (`ShowSystemMap`, `ShowObject`, `ShowRuleOverview`, a Szabályok oldal hivatkozásai): a Kapcsolatok oldal megfelelő fülére visznek, nem üres oldalra. → `EditorMaintenanceTests.TheOldRelationEntriesOpenTheirTab`
5. **Enter találat nélkül, Esc:** az Enter nem csinál semmit, az Esc bezárja a listát; a szerkesztett dokumentum nem változik. → `EditorMaintenanceTests.SearchingChangesNothingUntilAHitIsOpened`

---

### Task 1: Egy „mi használja” lekérdezés (K12)

**Files:**
- Create: `ForesTycoon.Editor.Core/RuleUsage.cs`
- Test: `ForesTycoon.Tests/RuleUsageTests.cs`

**Interfaces:**
- Consumes: `RuleFieldAnalysis.Build(RuleSchema, IReadOnlyList<WorldRule>, Func<string,string>)`, `GameRuleCatalog.Rules` (`Reads`, `Writes`, `Id`, `Name`), `RuleFieldCatalog.Objects`, `RuleFieldCatalog.KeyDisplay`, `GameTuning.Specs`, `document.Behaviors.Draft`, `document.Dynamics`, `RuleIndex.Listed(BehaviorGraph)`.
- Produces:
  - `enum UserKind { Rule, Graph, Machine, Flow, Engine }`
  - `record RuleUser(string Key, string Name, UserKind Kind, bool Enabled)`. Kulcsok: `rule:{id}`, `behavior:{id}`, `controllerId:{id}`, `flow:{id}`, `catalog:{id}`. Az első négy a Szabályok lista kulcsa.
  - `record FieldUsage(string Field, string Entity, IReadOnlyList<RuleUser> Writers, IReadOnlyList<RuleUser> Readers, IReadOnlyList<string> Native)`, `bool Shared` = egynél több különböző, bekapcsolt, nem `Engine` író.
  - `sealed class RuleUsage`:
    - `static RuleUsage Build(EditorDocument document, GameRuleCatalog catalog, Func<BehaviorGraph, string[]> catalogRules)`
    - `IReadOnlyList<FieldUsage> Fields`, `FieldUsage? Field(string key)`
    - `IReadOnlyList<RuleUser> NumberUsers(string tuningId)`: a szám katalógusszabálya (`catalog:{spec.Rule}`) és minden gráf, amelynek `catalogRules` listájában szerepel.
    - `IReadOnlyList<RuleUser> ForObject(string entityId)`: minden író és olvasó azokon a mezőkön, amelyek `Entity == entityId`, plus minden gráf és munkaciklus, amelyre `LogisticsRules.Agent(kind) == entityId`, kulcs szerint egyedien.

Kinek mi számít:
- **Szabály:** írói és olvasói a `RuleFieldAnalysis` szerint; a `Native` szövegek is onnan jönnek, változatlanul.
- **Katalógusszabály:** `Writes` → író, `Reads` → olvasó, `UserKind.Engine`, mindig bekapcsolt.
- **Gráf** (csak `RuleIndex.Listed`): a `catalogRules(graph)` szabályainak `Writes` mezőit írja. A `NamedValue` és `Input` csomópontjainak kulcsát olvassa. Bekapcsolt, ha `!graph.Disabled`.
- **Munkaciklus:** azoknak a katalógusszabályoknak a `Writes` mezőit írja, amelyek olvassák a `machine.controllerState` mezőt.
- **Áramlás:** a `stock.{From}` és a `stock.{To}` mezőt írja (az üres végpontot kihagyja), a `Rate` gráf `NamedValue` kulcsait olvassa.

A mezőket pontos szöveg alapján fésüli össze. A két szókincs csak ott találkozik, ahol a név azonos. Ez így szándékos, és a ledgerbe kerül.

- [ ] **Step 1: Write the failing tests** (`RuleUsageTests`, a szállított projekttel: `RuleDefaultsTests.Shipped()`, és katalógusként a `CurrentGameRules.Build()`)

```csharp
[Fact] public void ACatalogOnlyFieldListsTheEngineAsWriter()
{   var usage = Usage();
    var time = usage.Field("calendar.time");
    Assert.NotNull(time);
    Assert.Contains(time.Writers, w => w.Kind == UserKind.Engine && w.Key == "catalog:time.world"); }

[Fact] public void RuleBookWritersAndReadersKeepTheirListKeys()
{   var d = RuleDefaultsTests.Shipped(); var usage = Usage(d);
    var rule = d.Rules.First(r => r.Effects.Count > 0);
    Assert.Contains(usage.Fields, f => f.Writers.Any(w => w.Key == "rule:" + rule.Id && w.Kind == UserKind.Rule)); }

[Fact] public void AGraphWritesWhatItsCatalogRuleWrites()
{   var d = RuleDefaultsTests.Shipped(); var usage = Usage(d);
    var graph = d.Behaviors.Draft.Graphs.First(g => RuleIndex.Listed(g) && RuleWorkshopModel.CatalogRules(g).Length > 0);
    var field = CurrentGameRules.Build().Rules.First(r => r.Id == RuleWorkshopModel.CatalogRules(graph)[0]).Writes[0];
    Assert.Contains(usage.Field(field)!.Writers, w => w.Key == "behavior:" + graph.Id && w.Kind == UserKind.Graph); }

[Fact] public void ADisabledWriterIsListedButNotShared()
{   var d = RuleDefaultsTests.Shipped();
    var rule = d.Rules.First(r => r.Effects.Count > 0);
    bool before = Usage(d).Fields.First(f => f.Writers.Any(w => w.Key == "rule:" + rule.Id)).Shared;
    var copy = d.RuleBook.CreateEmpty();
    d.RuleBook.Edit(copy, r => { r.Scope = rule.Scope; r.Enabled = false; });
    d.RuleBook.EditEffect(copy, 0, e => e.Target = rule.Effects[0].Target);   // a meglévő hatásszerkesztővel
    var field = Usage(d).Fields.First(f => f.Writers.Any(w => w.Key == "rule:" + copy.Id));
    Assert.Contains(field.Writers, w => w.Key == "rule:" + copy.Id && !w.Enabled);
    Assert.Equal(before, field.Shared); }   // a kikapcsolt másik író nem teszi közössé

[Fact] public void ATuningNumberIsUsedByItsCatalogRuleAndItsGraphs()
{   var spec = GameTuning.Specs.First(s => !s.Presentation);
    Assert.Contains(Usage().NumberUsers(spec.Id), u => u.Key == "catalog:" + spec.Rule); }

[Fact] public void TheTruckIsNotWithoutRules()
{   Assert.True(Usage().ForObject("truck").Count >= 3); }
```

A `Usage(d = null)` segéd: `RuleUsage.Build(d ?? RuleDefaultsTests.Shipped(), CurrentGameRules.Build(), RuleWorkshopModel.CatalogRules)`. Ha a `CreateEmpty`/`EditEffect` hívásformája eltér, a meglévő `RuleBookEditor` aláírásait kell követni; az állítások nem változnak.

- [ ] **Step 2:** `dotnet test ForesTycoon.Tests -c Release --filter "FullyQualifiedName~RuleUsage"` → Expected: FAIL (fordítási hiba: nincs `RuleUsage`).
- [ ] **Step 3:** Implement `RuleUsage` in `ForesTycoon.Editor.Core/RuleUsage.cs` the way the Interfaces block says. A mezőket a `RuleFieldAnalysis` sorrendje szerint rendezze: előbb a közösek, aztán objektumnév, aztán mező.
- [ ] **Step 4:** Ugyanaz a parancs → Expected: PASS 6/6. Release build: 0 warning.
- [ ] **Step 5:** Commit: `git commit -m "Ask one question for who uses a field"`

### Task 2: A régi nézetek erre az egy lekérdezésre állnak át

**Files:**
- Modify: `ForesTycoon.Editor/RuleEditorView.Rules.cs` (cache), `RuleEditorView.cs` (delegált), `RuleWorkspaceView.cs` (kontextus), `RuleCatalogInspectorView.cs`, `RuleObjectBrowserView.cs`, `RuleOverviewView.cs`, `RuleObjectBrowserContext.cs`, `CurrentRulesView*.cs` (ahol az inspector a kontextusát kapja)
- Test: `ForesTycoon.Tests/ArchitectureTests.cs`

**Interfaces:**
- Consumes: Task 1 `RuleUsage`.
- Produces:
  - `RuleEditorView.Usage()`: `document.Version` szerint cache-elt `RuleUsage`, a `RuleWorkshopModel.CatalogRules`-szal és a katalógusmunkamenet katalógusával.
  - A `RuleWorkspaceContext`-ben `Func<RuleUsage> Usage`; a `CurrentRulesView` ugyanezt a delegáltat kapja.
  - `Action<string> OpenUser` (a felületen): a `catalog:` kulcs a Kapcsolatok › Térkép fülön jelöli ki a katalógusszabályt, minden más kulcs a `ShowCommonRule`/`ShowRuleBook` útján nyílik meg.

Változások:
- Katalógus-inspector, Bemenetek/Kimenetek: `usage.Field(field)` írói és olvasói (az adott katalógusszabályt kihagyva), név szerint, kattintható.
- Objektumböngésző mezőtáblája: `ír n · olvas m` a `FieldUsage`-ből; a tooltip minden használót felsorol, „(ki)” jelzéssel.
- Mezőhasználat-tábla: az „Írja” és „Olvassa” oszlop minden fajtát mutat. Előtag: Sz (szabály), Gr (gráf), Gc (géplépés), Ár (áramlás), Játék (katalógus). Kattintásra `OpenUser`. A „játék maga számolja” oszlop a `Native` marad.
- A Szabályok oldal `DrawSharedWriters` és `consumers` része a szabálykönyvben marad a `book.FieldUses()`-nál; ez a szabálykönyv saját futási sorrendje, nem a „ki írja” kérdés. Ez ruling.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact] public void WhoWritesAFieldIsAskedInOnePlace()
{   var callers = EditorSources().Where(f => !f.EndsWith("RuleUsage.cs"))
        .Where(f => Regex.IsMatch(File.ReadAllText(f), @"index\.(Writers|Readers)\(|\bRuleFieldAnalysis\.Build\(|\.Writers\(field\)|\.Readers\(field\)"))
        .Select(Path.GetFileName).ToArray();
    Assert.Equal(new[] { "RuleBookEditor.cs" }, callers); }
```

(A `RuleBookEditor.FieldUses()` marad a szabálykönyv sorrendjéhez. Ha az `EditorSources()` nem nézi az `Editor.Core` fájljait, a tesztben a két könyvtár együtt legyen.)

- [ ] **Step 2:** `--filter "FullyQualifiedName~WhoWritesAFieldIsAskedInOnePlace"` → Expected: FAIL; a hiba felsorolja a `RuleCatalogInspectorView.cs`-t és a `RuleObjectBrowserView.cs`-t / `RuleOverviewView.cs`-t.
- [ ] **Step 3:** Kösd be a `Usage()` cache-t és a delegáltakat, és állítsd át a három nézetet a fenti módon.
- [ ] **Step 4:** A teszt PASS; a szakaszszűrő zöld; a smoke rendben. Nézd meg a `world-system-map.png` és a `world-rule-overview.png` képet: a Mezők táblában gráf- és játéksorok is vannak.
- [ ] **Step 5:** Commit: `git commit -m "Show every kind of user from the one usage query"`

### Task 3: Egy Kapcsolatok oldal három füllel

**Files:**
- Modify: `ForesTycoon.Editor/EditorUiState.cs`, `RuleEditorView.Shell.cs`, `RuleWorkspaceView.cs`, `RuleWorkspaceView.Fields.cs`, `RuleEditorSmokeTest.cs`, `docs/editor-review-2026-12-20.hu.md` (állapotsor)
- Create: `ForesTycoon.Editor/RelationsPage.cs` (a `RuleWorkspaceView` partial része)
- Test: `ForesTycoon.Tests/EditorMaintenanceTests.cs`

**Interfaces:**
- Consumes: Task 2 `Usage`, `OpenUser`.
- Produces:
  - `EditorPage.Relations`; az `Objects`, a `SystemMap` és az `Overview` kikerül az enumból.
  - `enum RelationsTab { Map, Objects, Fields }`, `EditorUiState.Relations`, benne `RelationsTab Tab`, `string Field` (közös kijelölés); az objektum kijelölése a meglévő `Rules.SelectedObject`.
  - `ShowRelations(RelationsTab tab)`. A `ShowSystemMap()`, `ShowObject(id)` és `ShowRuleOverview()` megmarad, és ezt hívja a megfelelő füllel.

Felület:
- A navigációban a „Szabályrendszer” csoport: Szabályok, Kapcsolatok. Ikon: `GameIcon.Lightning`. Leírás: „Mi mire hat: rendszertérkép, objektumok és mezők, közös kijelöléssel.” Az „Ellenőrzés” csoportban csak az Esős próba marad.
- Fülek: „Térkép”, „Objektumok”, „Mezők”, a mostani három nézet tartalmával.
- Közös kijelölés:
  - az Objektumok fülön kijelölt objektum a Mezők fülön szűrőként jelenik meg („Csak: {objektumnév} ×”);
  - egy mezőre kattintva bárhol a `Relations.Field` beáll;
  - a Térkép kiemeli azokat a katalógusszabályokat, amelyek ezt a mezőt írják vagy olvassák.
- Az Objektumok kártya új része: „Mi hat rá?”, a `usage.ForObject(id)` felhasználói, kattinthatóan, fajta szerint csoportosítva.
- Térkép-inspector: a játékszámok csak olvashatók, mellettük „Megnyitás” gomb. A gomb a Játékparaméterek oldalra visz, a keresőt a szám nevére állítva (`RuleTuningView.Focus(string text)`).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void TheOldRelationEntriesOpenTheirTab()
{   // BuiltEditor + Frames, mint a többi oldalteszt
    editor.ShowSystemMap(); Frames(...);  Assert.Equal((EditorPage.Relations, RelationsTab.Map), (ui.Page, ui.Relations.Tab));
    editor.ShowObject("truck"); Frames(...); Assert.Equal((EditorPage.Relations, RelationsTab.Objects), (ui.Page, ui.Relations.Tab));
    Assert.Equal("truck", ui.Rules.SelectedObject);
    editor.ShowRuleOverview(); Frames(...); Assert.Equal((EditorPage.Relations, RelationsTab.Fields), (ui.Page, ui.Relations.Tab)); }

[Fact] public void AnObjectChosenOnOneTabFiltersTheFields()
{   editor.ShowObject("truck"); Frames(...);
    editor.ShowRelations(RelationsTab.Fields); Frames(...);
    Assert.All(workspace.VisibleFieldsForTest(), f => Assert.Equal("truck", f.Entity)); }
```

Az `ArchitectureTests.TheOldRulePagesLeftNoTrace` mintájára egy új teszt (`TheRelationPagesAreOne`) ellenőrzi, hogy az editor forrásaiban nincs `EditorPage.SystemMap`, `EditorPage.Objects`, `EditorPage.Overview`, „Rendszertérkép\"” navigációs bejegyzés és „Mezőhasználat\"” navigációs bejegyzés.

- [ ] **Step 2:** `--filter "FullyQualifiedName~TheOldRelationEntriesOpenTheirTab|FullyQualifiedName~AnObjectChosenOnOneTabFiltersTheFields|FullyQualifiedName~TheRelationPagesAreOne"` → Expected: FAIL (fordítási hiba: nincs `EditorPage.Relations`).
- [ ] **Step 3:** Implementáld a fentieket. A smoke-teszt képei: `world-system-map`, `world-objects-tree`, `world-rule-overview` (ugyanazokon a hívásokon át), plus egy új `relations-truck` (Objektumok fül, `truck`). A review-dokumentum állapotsora: „… és az 5. szakasz (Kapcsolatok, keresés, K12) elkészült, a 6–8. szakasz hátravan.” A 6. fejezet 5. lépése után: „ · **kész**”.
- [ ] **Step 4:** A tesztek PASS; a szakaszszűrő zöld; a smoke rendben. Nézd meg a `relations-truck.png` képet: a „Mi hat rá?” rész nem üres.
- [ ] **Step 5:** Commit: `git commit -m "Merge the system map, objects and field usage into Kapcsolatok"`

### Task 4: Keresés mindenben

**Files:**
- Create: `ForesTycoon.Editor.Core/EditorSearch.cs`, `ForesTycoon.Editor/RuleEditorView.Search.cs`
- Modify: `RuleEditorView.Shell.cs` (TopBar)
- Test: `ForesTycoon.Tests/EditorSearchTests.cs`, `EditorMaintenanceTests.cs`

**Interfaces:**
- Consumes: `RuleIndex` elemek (`RuleItems()`), `GameTuning.Specs`, Task 1 `RuleUsage.Fields`, `RuleFieldCatalog.Objects.Entities`, fafajnevek, `RuleFieldCatalog.KeyDisplay`.
- Produces:
  - `record SearchHit(string Label, string Kind, string Target)`. A `Kind` értéke: „Szabály”, „Szám”, „Mező”, „Objektum”, „Fafaj”. A `Target` alakja: a szabálylista kulcsa, `number:{id}`, `field:{key}`, `object:{id}`, `species:{index}`.
  - `static IReadOnlyList<SearchHit> EditorSearch.Find(string query, IEnumerable<SearchHit> all, int limit = 12)`. A keresés kis- és nagybetűre, valamint ékezetre érzéketlen (`NormalizationForm.FormD`, a `NonSpacingMark` elhagyásával). Sorrend: előbb a címke elejére illeszkedő, aztán bármely szóra, aztán a részszöveg-találat. Üres vagy csak szóközből álló kérdésre üres lista.
  - `RuleEditorView.Open(SearchHit hit)`. A szabály a `ShowCommonRule`, illetve a `ShowRuleBook` útján nyílik meg; a szám a Játékparaméterek oldalon, `RuleTuningView.Focus`-szal; a mező a Kapcsolatok › Mezők fülön, `Relations.Field`-del; az objektum a `ShowObject` útján; a fafaj a `Show(EditorPage.Species, index)` útján.

Felület:
- A felső sávban, a jelenetnév és a Vissza gomb között: `InputTextWithHint("##everywhere", "Keresés mindenben… Ctrl+K", …)`, legalább 260 px széles.
- A Ctrl+K erre a mezőre teszi a fókuszt.
- Ha a mezőben szöveg van, alatta legfeljebb 12 találat jelenik meg „{Kind} · {Label}” formában. A fel/le nyíl lépteti a kijelölést, az Enter megnyitja a kijelöltet (alapból az elsőt), az Esc kiüríti és bezárja a listát.
- Megnyitás után a mező kiürül.

- [ ] **Step 1: Write the failing tests**

```csharp
// EditorSearchTests
static readonly SearchHit[] all = { new("Fák növekedése", "Szabály", "rule:a"), new("Útkopás mértéke", "Szám", "number:b"),
    new("Fa · egészség", "Mező", "field:tree.health"), new("Teherautó", "Objektum", "object:truck") };
[Fact] public void AnEmptyQueryFindsNothing() { Assert.Empty(EditorSearch.Find("", all)); Assert.Empty(EditorSearch.Find("   ", all)); }
[Fact] public void AccentsDoNotMatter() => Assert.Equal("rule:a", EditorSearch.Find("fak", all)[0].Target);
[Fact] public void APrefixRanksFirst() => Assert.Equal("object:truck", EditorSearch.Find("teher", all)[0].Target);
[Fact] public void TheLimitHolds() => Assert.Single(EditorSearch.Find("a", all, limit: 1));

// EditorMaintenanceTests
[Fact] public void SearchingChangesNothingUntilAHitIsOpened()
{   long version = document.Version;
    editor.SearchForTest("nincs-ilyen-szo"); Frames(...); editor.SearchKeyForTest(ImGuiKey.Enter); Frames(...);
    Assert.Equal(version, document.Version); Assert.Equal(pageBefore, ui.Page);
    editor.SearchForTest("teherauto"); Frames(...); editor.SearchKeyForTest(ImGuiKey.Enter); Frames(...);
    Assert.Equal(EditorPage.Relations, ui.Page); Assert.Equal("truck", ui.Rules.SelectedObject); }
```

A tesztsegédek (`SearchForTest(string)`, `SearchKeyForTest(ImGuiKey)`) a `RuleEditorView.Search.cs` fájlban vannak, és ugyanazt az állapotot és megnyitási utat hajtják meg, mint a billentyűzet.

- [ ] **Step 2:** `--filter "FullyQualifiedName~EditorSearch|FullyQualifiedName~SearchingChangesNothingUntilAHitIsOpened"` → Expected: FAIL (fordítási hiba).
- [ ] **Step 3:** Implementáld. A találatlista a `RuleItems()`-szel együtt verziónként egyszer épül.
- [ ] **Step 4:** PASS; a szakaszszűrő zöld; a smoke rendben, egy új képpel: `search-everywhere` (beírva: „teher”, a lista nyitva). Nézd meg a képet.
- [ ] **Step 5:** Commit: `git commit -m "Search everything from the top bar"`

## Final checks

- `dotnet build -c Release`: 0 warning, 0 error.
- Szakaszszűrő (a 4b szűrője, kiegészítve ezekkel: `|FullyQualifiedName~RuleUsage|FullyQualifiedName~EditorSearch|FullyQualifiedName~WhoWritesAFieldIsAskedInOnePlace|FullyQualifiedName~TheRelationPagesAreOne|FullyQualifiedName~StockFlowsSplitIntoInAndOut`): minden zöld.
- Smoke: `SMOKE-OK`. Nézd meg a `relations-truck.png`, a `world-rule-overview.png` és a `search-everywhere.png` képet.
