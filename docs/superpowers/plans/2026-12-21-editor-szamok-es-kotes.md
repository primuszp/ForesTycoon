# Szabályok oldal 4b: Számok, módosítottak, készletábra, objektumkötés – Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Szabályok oldal (4a) kártyáján egy szám átírható a gráf megnyitása nélkül, a lista „csak módosított” szűrőt kap, a módosított elem jelet és „Alap” gombot kap, a készlet kis ábrát kap, az objektumkötés pedig a kártya menüjéből indul.

**Architecture:** Két új, ImGui-mentes Editor.Core egység készül. A `RuleDefaults` a szállított projekttel (`RuleProject.CreateDefault()`) hasonlítja össze az elemeket, és visszaállítja őket. A `RuleNumbers` egy elem számait sorolja fel és írja át a meglévő, visszavonható parancsokon át. A nézet csak ezeket rajzolja. A `RuleItem` egy `Modified` mezőt kap, a `RuleIndex.Filter` egy „csak módosított” kapcsolót.

**Tech Stack:** C# / .NET 8, ImGui.NET, xUnit.

**Spec:** `docs/editor-review-2026-12-20.hu.md` – „Szabályok” szakasz (ábra a 145–170. sor körül), „Közös keret” (sárga pont, „alap” gomb), 6. fejezet 4. lépés.

## Global Constraints

- A mentett formátum nem változik; a régi fájlok betöltődnek.
- `ForesTycoon.Editor.Core` nem hivatkozhat ImGui-ra, GL-re vagy a hostra.
- Minden felirat magyar. A betűkészlet csak a 0x20–0x17F, 0x2000–0x206F és 0x2190–0x21FF tartományt tölti be: „→”, „…”, „●” nincs benne, a „•” (U+2022) igen; ikon helyett szöveg.
- Nincs új függőség; a gráfmotorok maradnak.
- Minden szerkesztés a meglévő, visszavonható parancsokon megy át (`RuleInfluenceEditor.EditTerm`, `RuleBookEditor.EditEffect`, `BehaviorGraphEditor.EditNode`, `EditorTuning.Set`), így egy lépésben visszavonható, és magától alkalmazódik a tesztvilágban.
- Teszteléshez csak célzott `--filter`; a teljes, kb. 20 perces csomag nem fut.
- Spec: „Alapértéktől eltérő elem mindenhol ugyanazt a sárga pontot és »alap« gombot kapja.”
- Spec: „a »Számok« a szabály saját állandóit és hangolható értékeit sorolja fel, névvel és egységgel.”
- Spec: „Egyedi objektumhoz kötés: előbb objektumválasztás, utána másolat. A típusszabály érintetlen marad.”
- Spec: „Készletnél kis ábra: beáramlás → készlet → kiáramlás, alatta »Mi olvassa?«.”

## Review Focus

1. Egy szám átírása a Számokban egy visszavonással visszaáll, és a tesztvilágban azonnal hat.
2. A szállított projektben nem szereplő elem (új szabály, objektumos másolat) „módosított”; „Alap” gombot csak az kap, aminek van alapja.
3. Objektumos másolat számainak alapja a típusszabály megfelelő értéke, nem önmaga.
4. Alap nélküli számnál az „Alap” oszlop „—”, és nincs pont.
5. „Csak módosított” bekapcsolva, módosítás nélkül a lista ezt írja: „Nincs módosított szabály.”, és a kártya nem ugrik rejtett elemre.

---

## File Structure

| Fájl | Felelősség |
|---|---|
| `ForesTycoon.Editor.Core/RuleDefaults.cs` (új) | a szállított megfelelő keresése, `Modified`, `CanRestore`, `Restore` |
| `ForesTycoon.Editor.Core/RuleNumbers.cs` (új) | `RuleNumber` rekord, `For`, `Set` |
| `ForesTycoon.Editor.Core/RuleIndex.cs` | `RuleItem.Modified`, `Build` paraméter, `Filter(..., changedOnly)` |
| `ForesTycoon.Editor/RuleListView.cs` | „csak módosított” jelölő, pont a soron |
| `ForesTycoon.Editor/RuleCardPresentation.cs` | `OverviewColumns` (MIBŐL · SZÁMOK · MIRE), `NumbersTable` |
| `ForesTycoon.Editor/RuleWorkspaceView.*.cs`, `RuleBookView.Headers.cs` | fejléc-chip, „Alap”, Áttekintés, „…” menü |
| `ForesTycoon.Editor/DynamicsEditorView.cs` | `StockDiagram` |
| `ForesTycoon.Editor/BehaviorEditorView*.cs` | az `ObjectVariant` elérhető a kártya menüjéből |

---

### Task 1: Szállított alap és „módosított” jelző (Core)

**Files:**
- Create: `ForesTycoon.Editor.Core/RuleDefaults.cs`
- Modify: `ForesTycoon.Editor.Core/RuleIndex.cs`
- Test: `ForesTycoon.Tests/RuleDefaultsTests.cs` (új), `ForesTycoon.Tests/RuleIndexTests.cs`

**Interfaces:**
- Produces:
  - `internal static class RuleDefaults`
    - `internal static bool Modified(EditorDocument document, string key)`
    - `internal static bool CanRestore(EditorDocument document, string key)`
    - `internal static void Restore(EditorDocument document, string key)`
    - `internal static WorldRule? ShippedRule(string id)`
    - `internal static BehaviorGraph? ShippedGraph(BehaviorGraph graph)`
  - `RuleItem(string Key, string Name, RuleKind Kind, int Topic, bool? Enabled, bool Modified = false)`
  - `RuleIndex.Filter(IReadOnlyList<RuleItem> items, RuleKind? kind, string query, bool changedOnly = false)`
  - `RuleIndex.Build(..., Func<string, bool>? numbersChanged = null)`: a negyedik paraméter igaz, ha az elem valamelyik hangolható száma eltér az alapjától (Task 3 adja át).

Szabályok:
- A szállított projektet egy `static Lazy<RuleProject>` tartja (`RuleProject.CreateDefault()`).
- A megfelelő elem:
  - `rule:` → szállított szabály ugyanazzal az `Id`-vel;
  - `behavior:` → szállított gráf ugyanazzal az `Id`-vel; ha nincs, akkor a típusszintű (`ObjectId == null`) gráf ugyanazzal a `(Hook, Kind)` párral;
  - `controllerId:` → szállított vezérlés ugyanazzal az `Id`-vel;
  - `stock:` / `flow:` → szállított készlet / áramlás ugyanazzal az `Id`-vel;
  - `controller:` → nincs.
- `Modified`:
  - `controller:` → hamis;
  - ha nincs megfelelő elem → igaz;
  - objektumhoz kötött gráf vagy vezérlés → mindig igaz;
  - egyébként a `System.Text.Json` szerializált alak különbözik. Szabálynál a `Group` és az `Enabled` mezőt az összevetés előtt a szállítotthoz igazítja: a csoport és a ki-be kapcsolás nem módosítás.
- `CanRestore`:
  - `rule:` → van szállított szabály vagy van `Template`;
  - `behavior:` → van szállított megfelelő;
  - `controllerId:` → igaz (törléssel a típusszabályra vagy a beépített vezérlésre áll vissza);
  - `stock:` / `flow:` → hamis.
- `Restore`:
  - szabály: a szállított szabály mezői az azonosító, a csoport és a futási sorrend megtartásával, a `RestoreVisualRule` mintájára, egy `History.Execute` lépésben; ha nincs szállított, akkor `RestoreVisualRule`;
  - gráf: `Behaviors.Graphs.RestoreDefault(hook, kind, objectId)`;
  - vezérlés: `Behaviors.Controllers.RestoreDefault(kind, objectId)`.

- [ ] **Step 1: Write the failing tests**

```csharp
// RuleDefaultsTests
[Fact] public void AShippedRuleIsUnmodifiedUntilEdited()
{   var d = Shipped(); var rule = d.Rules[0];
    Assert.False(RuleDefaults.Modified(d, "rule:" + rule.Id));
    d.RuleBook.Edit(rule, r => r.Description += "x");
    Assert.True(RuleDefaults.Modified(d, "rule:" + rule.Id)); }
[Fact] public void GroupAndSwitchAreNotModifications()
{   var d = Shipped(); var rule = d.Rules[0];
    d.RuleBook.MoveToGroup(rule, "Saját"); d.RuleBook.Edit(rule, r => r.Enabled = !r.Enabled);
    Assert.False(RuleDefaults.Modified(d, "rule:" + rule.Id)); }
[Fact] public void ANewItemIsModifiedAndHasNoDefault()
{   var d = Shipped(); var created = d.RuleBook.CreateEmpty(/* a meglévő üres-szabály parancs */);
    Assert.True(RuleDefaults.Modified(d, "rule:" + created.Id));
    Assert.False(RuleDefaults.CanRestore(d, "rule:" + created.Id)); }
[Fact] public void RestoringAnEditedRuleUndoesInOneStep()
{   var d = Shipped(); var rule = d.Rules[0]; string before = rule.Description;
    d.RuleBook.Edit(rule, r => r.Description = "x");
    RuleDefaults.Restore(d, "rule:" + rule.Id);
    Assert.Equal(before, d.Rules[0].Description);
    d.History.Undo(); Assert.Equal("x", d.Rules[0].Description); }
[Fact] public void AnObjectCopyIsModifiedAndItsDefaultIsTheTypeGraph()
{   var d = Shipped(); var type = d.Behaviors.Draft.Graphs.First(g => g.ObjectId == null && RuleIndex.Listed(g));
    var copy = d.Behaviors.Graphs.CopyForObject(type, 7);
    Assert.True(RuleDefaults.Modified(d, "behavior:" + copy.Id));
    Assert.Equal(type.Hook, RuleDefaults.ShippedGraph(copy)!.Hook); }

// RuleIndexTests
[Fact] public void ChangedOnlyKeepsModifiedItems()
{   var items = new[] { new RuleItem("rule:a", "A", RuleKind.Change, 0, true, true), new RuleItem("rule:b", "B", RuleKind.Change, 0, true) };
    Assert.Equal(new[] { "rule:a" }, RuleIndex.Filter(items, null, "", true).Select(i => i.Key)); }
```

`Shipped()`: `var d = new EditorDocument(); d.Load(RuleProject.CreateDefault()); return d;`. Az üres-szabály és a visszavonás parancsának pontos nevét a végrehajtó a `RuleBookEditor`-ból és az `EditorDocument.History`-ból veszi.

- [ ] **Step 2: Run, expect compile failure (`RuleDefaults` missing)**

`dotnet test ForesTycoon.Tests -c Release --filter "FullyQualifiedName~RuleDefaults|FullyQualifiedName~RuleIndex"`

- [ ] **Step 3: Implement `RuleDefaults`, `RuleItem.Modified`, the `Build` parameter and `Filter(..., changedOnly)`**

A `Build` a `Modified`-ot így állítja be: `RuleDefaults.Modified(document, key) || (numbersChanged?.Invoke(key) ?? false)`.

- [ ] **Step 4: Run, expect PASS (same filter)**

- [ ] **Step 5: Commit** — `git commit -m "Tell which rules differ from the shipped project"`

---

### Task 2: „Csak módosított”, pont, chip és „Alap” gomb

**Files:**
- Modify: `ForesTycoon.Editor/RuleListView.cs`, `ForesTycoon.Editor/EditorUiState.cs`, `ForesTycoon.Editor/RuleWorkspaceView.Lists.cs`, `ForesTycoon.Editor/RuleWorkspaceView.CommonRules.cs`, `ForesTycoon.Editor/RuleWorkspaceView.ResponseCards.cs`, `ForesTycoon.Editor/RuleBookView.Headers.cs`, `ForesTycoon.Editor/RuleCardPresentation.cs`
- Test: `ForesTycoon.Tests/EditorMaintenanceTests.cs`

**Interfaces:**
- Consumes: `RuleItem.Modified`, `RuleIndex.Filter(..., changedOnly)`, `RuleDefaults.CanRestore`, `RuleDefaults.Restore` (Task 1).
- Produces:
  - `RuleWorkspaceUiState.ChangedOnly` (bool);
  - `RuleCardPresentation.ModifiedChip(bool modified, Action? restore)`: a „módosítva” chip és mellette a „Alap” kis gomb; `restore == null` esetén nincs gomb.

Viselkedés:
- A lista keresője alatt egy jelölő: „Csak módosított”.
- Módosított sor: a sor elején egy `EditorStyle.Selection` színű, 3 px sugarú pont, ugyanúgy, mint a `RuleTuningView.ParameterRow`-ban.
- Ha a szűrő mindent elrejt és van módosítás nélküli elem: „Nincs módosított szabály.”
- A `RulesPage` fallbackje a `changedOnly`-t is figyeli (`RuleIndex.Fallback` kapjon `bool changedOnly` paramétert).
- A kártya fejlécében a meglévő chipek után, csak módosított elemnél: chip „módosítva”, tooltip „Eltér a szállított alapprojekttől.”, mellette „Alap” gomb, ha `CanRestore`. A gomb `RuleDefaults.Restore` után a szokásos alkalmazást hívja (szabálynál `ApplyRuleBook(world, "Alapértelmezett szabály visszaállítva.")`, gráfnál és vezérlésnél ugyanaz, amit a mai „Alap visszaállítása” menüpont hív).
- A „…” menü „Visszaállítás a mintára” és „Alap visszaállítása” pontja megszűnik: a fejléc gombja váltja ki.
- A `RevealSelection` a `ChangedOnly`-t is kikapcsolja, ha az a kijelöltet rejti.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void ChangedOnlyKeepsOnlyTheEditedRuleSelectable()
{   using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
    using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
    var document = Field<EditorDocument>(editor, "document");
    var state = Field<EditorUiState>(editor, "ui").Rules;
    var rule = document.Rules.First(r => !RuleDefaults.Modified(document, "rule:" + r.Id));
    document.RuleBook.Edit(rule, r => r.Description += " (próba)");
    state.CommonSelection = "stock:nincs-ilyen"; state.ChangedOnly = true;
    Invoke(editor, "ShowPage", EditorPage.Rules); Frames(editor, world, ui);
    Assert.True(RuleDefaults.Modified(document, state.CommonSelection!)); }
[Fact] public void OpeningAnUntouchedRuleClearsChangedOnly()
{   using var world = FoundationPersistenceTests.FlatWorld(); var editor = BuiltEditor(world);
    using var ui = new ImGuiController(new GraphicsBackendTests.RecordingUiBackend());
    var document = Field<EditorDocument>(editor, "document");
    var state = Field<EditorUiState>(editor, "ui").Rules; state.ChangedOnly = true;
    int index = document.Rules.ToList().FindIndex(r => !RuleDefaults.Modified(document, "rule:" + r.Id));
    editor.ShowRuleBook(index); Frames(editor, world, ui);
    Assert.False(state.ChangedOnly); }
```

Az első teszt a fallbacket ellenőrzi: a nem létező kijelölés helyére a „csak módosított” szűrő alatt csak módosított elem kerülhet. A tesztvilág szállított projektje más elemeket is módosítottnak láthat (például saját objektummásolatokat), ezért a teszt nem egy konkrét kulcsot vár.

- [ ] **Step 2: Run, expect FAIL** — `--filter "FullyQualifiedName~ChangedOnly"`
- [ ] **Step 3: Implement as described**
- [ ] **Step 4: Run the stage filter (`$W/filter.txt` + `RuleDefaults`), expect PASS; run the smoke test, expect SMOKE-OK**
- [ ] **Step 5: Commit** — `git commit -m "Mark modified rules, filter them and restore one from its card"`

---

### Task 3: Számok az Áttekintésben

**Files:**
- Create: `ForesTycoon.Editor.Core/RuleNumbers.cs`
- Modify: `ForesTycoon.Editor/RuleCardPresentation.cs`, `ForesTycoon.Editor/RuleBookView.Headers.cs`, `ForesTycoon.Editor/RuleWorkspaceView.CommonRules.cs`, `ForesTycoon.Editor/RuleWorkspaceModel.cs` (`RuleWorkshopModel.cs`), `ForesTycoon.Editor/RuleEditorView.Rules.cs`
- Test: `ForesTycoon.Tests/RuleNumbersTests.cs` (új), `ForesTycoon.Tests/EditorMaintenanceTests.cs`

**Interfaces:**
- Consumes: `RuleDefaults.ShippedRule`, `RuleDefaults.ShippedGraph` (Task 1).
- Produces:
  - `internal sealed record RuleNumber(string Id, string Name, double Value, double Default, string Unit, double Min, double Max)`; `Default` értéke `double.NaN`, ha nincs alap; `bool Changed => !double.IsNaN(Default) && Value != Default`.
  - `RuleNumbers.For(EditorDocument document, string key, IEnumerable<string> catalogRules) -> IReadOnlyList<RuleNumber>`
  - `RuleNumbers.Set(EditorDocument document, string key, string numberId, double value)`
  - `RuleWorkshopModel.CatalogRules(string key, EditorDocument document) -> IReadOnlyList<string>`: gráfnál a `HookBelongsTo` szerinti katalógusszabályok azonosítói; szabálynál a katalógusszabály ugyanazzal az `Id`-vel, ha van; egyébként üres.
  - `RuleCardPresentation.OverviewColumns(string[] reads, Action numbers, string targets)`

A számok sorrendben, azonosítóval:

| Fajta | Szám | Id | Név | Egység | Alap |
|---|---|---|---|---|---|
| szabály | minden hatás minden kapcsolatának `Amount`-ja, ha `AmountField` üres | `term:{e}:{t}` | a kapcsolat `Name`-je | a cél mező egysége (ugyanaz, amit a gráf-felügyelő „Mennyiség” mezője kiír) | a szállított szabály ugyanazon indexű kapcsolata, ha a cél ugyanaz |
| szabály | `approach` hatás `ApproachPerYear`-je | `approach:{e}` | „Közelítés / év” | „/ év” | szállított, ugyanazon index |
| gráf | minden `Constant` csomópont, amely be van kötve (`ResponseRuleDescription.ConnectedNodes`) | `node:{nodeId}` | a csomópont `Name`-je, üresen „Állandó érték” | `""` | `ShippedGraph` ugyanazon `Id`-jű csomópontja |
| szabály, gráf | `GameTuning.Specs`, amelynek `Rule`-ja a `catalogRules`-ban van, és nem `Presentation` | `tuning:{spec.Id}` | `spec.Name` | `spec.Unit` | `spec.Default` |

- Vezérlésnek, készletnek és áramlásnak nincs Számok listája. A készlet számai a saját űrlapjában maradnak.
- `Set` a megfelelő parancsot hívja: `Influences.EditTerm`, `RuleBook.EditEffect`, `Behaviors.Graphs.EditNode`, `Tuning.Set`. Az értéket `[Min, Max]`-ra szorítja, ha `Max > Min`.
- A `Build`-nek átadott `numbersChanged` predikátum: `key => RuleNumbers.For(document, key, CatalogRules(key, document)).Any(n => n.Id.StartsWith("tuning:") && n.Changed)`.

A nézet:
- Az Áttekintés tetején egy háromoszlopos táblázat (`ImGuiTableFlags.SizingStretchProp`), fejléc nélkül, a fejlécsor muted nagybetűs: „MIBŐL” · „SZÁMOK” · „MIRE”.
  - Bal oszlop: a `CardFacts.Reads` elemei soronként.
  - Középső: a számok táblája: név, mező (`EditorFields.Number` a meglévő `TuningInput` mintájára, egységgel), az alapérték muted szöveggel vagy „—”, és eltérésnél a pont meg egy „alap” kis gomb (`Set(..., Default)`).
  - Jobb oszlop: `CardFacts.Targets`.
- Üres számlistánál a középső oszlop: „Nincs saját száma.”
- A meglévő „A szabály szövegesen” mondatok és a „Mikor fut, mire hat, ki használja?” összecsukható rész alatta marad.
- A szerkesztés befejezésekor a szokásos alkalmazás fut, ugyanaz, amit a gráf-felügyelő hív.

- [ ] **Step 1: Write the failing tests**

```csharp
// RuleNumbersTests
[Fact] public void ARuleListsItsTermAmountsWithTheirShippedDefaults()
{   var d = Shipped(); var rule = d.Rules.First(r => r.Effects.Any(e => e.Influence?.Terms.Any(t => t.AmountField.Length == 0) == true));
    var n = RuleNumbers.For(d, "rule:" + rule.Id, Array.Empty<string>()).First(x => x.Id.StartsWith("term:"));
    Assert.False(n.Changed);
    RuleNumbers.Set(d, "rule:" + rule.Id, n.Id, n.Value + 1);
    Assert.True(RuleNumbers.For(d, "rule:" + rule.Id, Array.Empty<string>()).Single(x => x.Id == n.Id).Changed);
    d.History.Undo();
    Assert.False(RuleNumbers.For(d, "rule:" + rule.Id, Array.Empty<string>()).Single(x => x.Id == n.Id).Changed); }
[Fact] public void AGraphListsItsConnectedConstants() { /* első gráf, amelyben van bekötött Constant: a szám megjelenik node:-dal, Set után a csomópont Value-ja az új érték */ }
[Fact] public void TuningNumbersComeFromTheCatalogRule()
{   var spec = GameTuning.Specs.First(s => !s.Presentation);
    var d = Shipped(); var rule = d.Rules[0];
    var n = RuleNumbers.For(d, "rule:" + rule.Id, new[] { spec.Rule }).Single(x => x.Id == "tuning:" + spec.Id);
    Assert.Equal(spec.Default, n.Default); Assert.Equal(spec.Unit, n.Unit); }
[Fact] public void ANewRulesNumbersHaveNoDefault() { /* üres szabály egy kapcsolattal: Default NaN, Changed false */ }

// EditorMaintenanceTests
[Fact] public void TheOverviewShowsNumbersWithoutOpeningTheGraph()
{   /* ShowRuleBook(i) egy kapcsolatos szabállyal, RuleCardTab = Overview, két frame:
       nincs kivétel, és a card Anchors tartalmazza a "number:" + n.Id kulcsot */ }
```

A nézet minden szám mezőjéhez `cards.Anchors["number:" + id]`-t ír, ezt használja a teszt és a smoke-teszt.

- [ ] **Step 2: Run, expect compile failure** — `--filter "FullyQualifiedName~RuleNumbers|FullyQualifiedName~TheOverviewShowsNumbers"`
- [ ] **Step 3: Implement `RuleNumbers`, `CatalogRules`, the `numbersChanged` hookup and `OverviewColumns`**
- [ ] **Step 4: Run the same filter, then the stage filter, expect PASS; smoke test SMOKE-OK; add a smoke capture `rule-overview-numbers` (rule-book rule, Áttekintés tab)**
- [ ] **Step 5: Commit** — `git commit -m "Edit a rule's numbers from its overview"`

---

### Task 4: Készletábra és „Mi olvassa?”

**Files:**
- Modify: `ForesTycoon.Editor/DynamicsEditorView.cs`, `ForesTycoon.Editor.Core/DynamicsEditorState.cs` (csak ha a lenti lekérdezés hiányzik)
- Test: `ForesTycoon.Tests/EditorMaintenanceTests.cs`

**Interfaces:**
- Consumes: `DynamicsEditorState.StockConsumers(stock)` (meglévő).
- Produces: `DynamicsEditorView.StockDiagram(DynamicStock stock)` (private), és `internal static (string[] In, string[] Out) StockFlows(DynamicsModel model, string stockId)`: a befelé és kifelé áramlások neve, forrásnévvel („Környezet” az üres végpont).

Viselkedés:
- A készlet űrlapja fölött, a régi „Kapcsolódó áramlások:” szöveges lista helyén három dobozt rajzol egy sorban, `ImDrawList`-tel: bal oldalon a beáramlások (soronként „{forrás}: {áramlás}”), középen a készlet neve és a világbeli értéke, jobb oldalon a kiáramlások.
  - A dobozokat nyilak kötik össze; a nyílfej háromszög `AddTriangleFilled`-del, mert a „→” jel nincs a betűkészletben.
  - Üres oldal: „nincs”.
  - Minden áramlásnév kattintható, és `ShowCommonRule("flow:" + id)`-t hív, amit a nézet egy `Action<string> open` delegáltként kap meg.
- Alatta: „Mi olvassa?” cím, és a `StockConsumers` listája; üresen „Semmi nem olvassa.”
- A „Készlet törlése” gomb és a tiltott állapot magyarázata marad.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact] public void StockFlowsSplitIntoInAndOut()
{   var model = new DynamicsModel { Stocks = { new() { Id = "s", Name = "S" } },
        Flows = { new() { Id = "a", Name = "Be", From = "", To = "s" }, new() { Id = "b", Name = "Ki", From = "s", To = "" } } };
    var (into, outOf) = DynamicsEditorView.StockFlows(model, "s");
    Assert.Equal(new[] { "Környezet: Be" }, into); Assert.Equal(new[] { "Környezet: Ki" }, outOf); }
```

Kifelé áramlásnál a „forrás” helyén a célkészlet neve áll. A modell- és típusneveket a végrehajtó a `DynamicsModel`-ből veszi.

- [ ] **Step 2: Run, expect FAIL** — `--filter "FullyQualifiedName~StockFlowsSplitIntoInAndOut"`
- [ ] **Step 3: Implement `StockFlows` and `StockDiagram`**
- [ ] **Step 4: Run the stage filter, expect PASS; smoke test SMOKE-OK; inspect `common-stock.png`**
- [ ] **Step 5: Commit** — `git commit -m "Draw a stock's inflows, outflows and readers"`

---

### Task 5: Objektumkötés a kártya menüjéből; dokumentáció

**Files:**
- Modify: `ForesTycoon.Editor/BehaviorEditorView.cs`, `ForesTycoon.Editor/BehaviorEditorView.Controllers.cs`, `ForesTycoon.Editor/RuleWorkspaceView.CommonRules.cs`, `ForesTycoon.Editor/RuleWorkspaceView.ResponseCards.cs`, `docs/editor-review-2026-12-20.hu.md`
- Test: `ForesTycoon.Tests/EditorMaintenanceTests.cs`, `ForesTycoon.Tests/ArchitectureTests.cs`

**Interfaces:**
- Produces:
  - `BehaviorEditorView.RequestObjectVariant()`: a következő frame-ben megnyitja az „object-variant” popupot a kártyán belül;
  - `BehaviorEditorView.DrawObjectVariant(GameWorld world, BehaviorGraph graph)` és `DrawObjectVariant(GameWorld world, BehaviorController controller)`: a meglévő `ObjectVariant` popup a kiválasztás utáni másolással (`CopyForObject`, majd `OpenRule`).

Viselkedés:
- A kártya „…” menüje új pontot kap: „Saját változat egy objektumhoz…”. Objektumhoz kötött elemnél ugyanez: „Másolat másik objektumhoz…”. Csak `hook.SupportsObjects` gráfnál és minden vezérlésnél jelenik meg.
  - A menüpont csak kérést állít; a popupot a kártya rajzolása nyitja meg ugyanazon az ID-szinten, ahol a popup rajzolódik, ugyanúgy, ahogy a 4a `OpenSettings` / `RuleSettingsForm` párosa.
- Objektumhoz kötött elem fejlécében egy sor: „Ehhez kötve: {fajta} #{id}. Csak erre az objektumra érvényes, a többi a típusszabályt követi.” Mellette egy kis gomb: „Vissza a típusszabályra”, amely a meglévő törlést hívja (gráf: `RestoreDefault`, vezérlés: `controllers.Delete`), majd a típuselemre navigál.
- A gráf-felügyelőből és a vezérlés-felügyelőből a „Saját változat…” / „Másolat másik objektumhoz…” gomb és a „Törlés, vissza a típusszabályra” gomb kikerül: egy hely marad.
- Dokumentáció: a review 6. fejezet 4. lépésénél a 4a megjegyzés után: ` · **4b kész** (Számok, csak módosított, alap gomb, készletábra, objektumkötés)`. A fejléc állapotsorában a „4b” kerüljön a kész szakaszok közé.

- [ ] **Step 1: Write the failing tests**

```csharp
// ArchitectureTests
[Fact] public void ObjectVariantsAreMadeInOnePlace() =>
    Assert.Single(EditorSources(), f => File.ReadAllText(f).Contains("\"Saját változat egy objektumhoz…\""));
// EditorMaintenanceTests
[Fact] public void AnObjectCopyLeavesTheTypeRuleUntouched()
{   /* a típusgráf JSON-ja a CopyForObject előtt és után azonos; a copy ObjectId-ja a választott,
       és a kijelölés "behavior:" + copy.Id; a "Vissza a típusszabályra" után a másolat eltűnik,
       a kijelölés a típusgráf */ }
```

A „Saját változat egy objektumhoz…” felirat most a `BehaviorEditorView.cs` 297. sorában, egy feltételes kifejezésben áll. A végrehajtás után egyetlen fájlban szerepelhet.

- [ ] **Step 2: Run, expect FAIL** — `--filter "FullyQualifiedName~ObjectVariantsAreMadeInOnePlace|FullyQualifiedName~AnObjectCopyLeavesTheTypeRuleUntouched"`
- [ ] **Step 3: Implement as described; update the review doc**
- [ ] **Step 4: Run the stage filter plus the new tests, expect PASS; smoke test SMOKE-OK**
- [ ] **Step 5: Commit** — `git commit -m "Bind a rule to one object from its card"`

---

## Final checks

- Build: `dotnet build -c Release` → 0 warning, 0 error.
- Stage filter: `$W/filter.txt` (a 4a szűrője) + `FullyQualifiedName~RuleDefaults|FullyQualifiedName~RuleNumbers|FullyQualifiedName~ObjectVariantsAreMadeInOnePlace` → mind zöld.
- Smoke test: `dotnet run --project ForesTycoon.Editor -c Release --no-build -- --smoke-test` → kilépési kód 0. Átnézendő képek: `rule-overview-numbers.png`, `common-stock.png`, `world-rules.png`.
