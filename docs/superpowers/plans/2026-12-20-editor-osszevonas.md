# Editor-átalakítás, 2. szakasz: kódösszevonás – megvalósítási terv

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Az editor ismétlődő kódja egy-egy közös elemre fogy (K2, K3, K5–K7, K10, K11), képkockánként nincs JSON-másolat, a kép és a viselkedés pedig változatlan marad. Kivétel a K3: a világtípusok számmezői szándékosan a játékszámok mezőjét kapják.

**Architecture:** A változásfigyelés a szerkesztő-állapotok verziószámára épül (`ForesTycoon.Editor.Core`), nem a modell sorosított másolatára. A közös felületi elemek a meglévő segédosztályokba kerülnek (`EditorStyle`, `WorldEditorWidgets`, `GameIcons`); a tisztán számoló rész (nagyítás, számelfogadás) Core-ban van, ezért ImGui nélkül tesztelhető. Új réteg nem keletkezik; a továbbító rétegek (`RuleBookSession`, `CurrentRulesView.Vehicles`, `WorldTab`, `TypeTab`) megszűnnek.

**Tech Stack:** C# / .NET 8, ImGui.NET, OpenTK, xUnit.

**Spec:** `docs/editor-review-2026-12-20.hu.md`, 3. rész (K2, K3, K5, K6, K7, K10, K11) és 6. rész, 2. lépés.

## Global Constraints

- Csak célzott tesztek: `dotnet test ForesTycoon.Tests -c Release --filter "<osztályok>"`. A teljes, kb. 20 perces csomag nem fut.
- A commitokban nincs Claude `Co-Authored-By` sor. Munkaág: `editor-2-osszevonas`; push csak külön kérésre.
- A mentett projektek és jelenetek formátuma nem változik, a régi fájlok megnyithatók maradnak.
- `ForesTycoon.Editor.Core` nem hivatkozhat ImGui-ra, GL-re vagy a hosztra.
- A felület szövege magyar.
- Új függőség nincs.
- Kész, ha a kép és a viselkedés azonos, és képkockánként nincs JSON-másolat (spec, 6. rész). A K3-ban érintett számmezők kinézete szándékosan változik; értékük, határuk és mentésük nem.

## Review Focus

1. Gráfcsomópont húzása több képkockán át: a változás egyszer kerül a tesztvilágba, a húzás végén, és a fordítási hiba nem villog (1. feladat).
2. A kifejezésszerkesztőben (Szabálykönyv › számítás) egy szerkesztés után a szabály számítása frissül, szerkesztés nélkül viszont nem kér alkalmazást (1. feladat).
3. Talaj- és fafajmező gépeléssel (Ctrl+kattintás) a határon kívüli értékkel: a mező a határra áll, a tesztvilág nem kap érvénytelen talajt (2. feladat).
4. Lista+részletek oldal, ahol a részlet korán kilép (fafaj Megjelenés fül, üres küldetéslista): nem marad nyitott ImGui-panel (3. feladat).
5. Régi projekt, amelyben szabálykönyv-mezők és objektumhoz kötött gráfok vannak: a mezőelemzés és a szabálylisták ugyanazt mutatják a `RuleBookSession` törlése után (6. feladat).

---

### Task 1: Verziószám a JSON-másolat helyett (K2)

**Files:**
- Modify: `ForesTycoon.Editor.Core/BehaviorEditorState.cs`, `ForesTycoon.Editor.Core/DynamicsEditorState.cs`
- Modify: `ForesTycoon.Editor/BehaviorEditorView.cs`, `ForesTycoon.Editor/DynamicsEditorView.cs`
- Modify (olvasók): `ForesTycoon.Editor/RuleEditorView.Shell.cs`, `RuleEditorView.Project.cs`, `RuleWorkspaceView.Lists.cs`, `RuleWorkspaceView.CommonRules.cs`, `RuleWorkspaceView.ResponseCards.cs`, `RuleLibraryView.cs`, `RuleBookView.Calculation.cs`
- Test: `ForesTycoon.Tests/EditorStateTests.cs`

**Interfaces:**
- Produces: `long BehaviorEditorState.Version` és `long DynamicsEditorState.Version` — minden `Changing` és `Replaced` esemény növeli (a húzás `EditorEdit.Apply`-ja is `Changing`-et küld, ezért az elrendezés is számít).
- Produces: `BehaviorEditorView.Version`, `IReadOnlyList<BehaviorGraph> BehaviorEditorView.Graphs`, `IReadOnlyList<BehaviorController> BehaviorEditorView.Controllers`; `DynamicsEditorView.Version`. A két nézet `Document` tulajdonsága megszűnik.

- [ ] **Step 1: Alapképek a változtatás előtt.** `dotnet build ForesTycoon.sln -c Release`, majd `dotnet ForesTycoon.Editor/bin/Release/net8.0/ForesTycoon.Editor.dll --smoke-test`. Várt: kilépési kód 0. Az `artifacts/rule-editor` mappát másold a terv munkaterületére `before/` néven; a 8. feladat ehhez hasonlít.

- [ ] **Step 2: Bukó tesztek** az `EditorStateTests`-be:

```csharp
[Fact] public void EveryBehaviorEditIncludingALayoutDragAdvancesTheVersion()
{
    var (state, _) = Equation(); long start = state.Version;
    using (var drag = state.BeginEdit("elrendezés")) { drag.Apply(() => state.Draft.Graphs[0].Nodes[0].X += 5); drag.Commit(); }
    long dragged = state.Version; Assert.True(dragged > start);
    Assert.True(state.Undo()); Assert.True(state.Version > dragged);
    long undone = state.Version; state.LoadDraft(state.Capture()); Assert.True(state.Version > undone);
}

[Fact] public void ValidationIsReusedUntilTheDraftChanges()
{
    var (state, _) = Equation(); state.Validate(); var first = state.Compiled;
    state.Validate(); Assert.Same(first, state.Compiled);
    using (var drag = state.BeginEdit("elrendezés")) { drag.Apply(() => state.Draft.Graphs[0].Nodes[0].X += 5); drag.Commit(); }
    state.Validate(); Assert.NotSame(first, state.Compiled);
}

[Fact] public void StockAndEquationEditsAdvanceTheDynamicsVersion()
{
    var state = Dynamics(); long start = state.Version;
    state.EditStock(state.Stocks[0], s => s.Initial = 4); long stock = state.Version; Assert.True(stock > start);
    state.Equation.Remember(); state.Equation.Draft.Graphs[0].Nodes[0].Value = 3; Assert.True(state.Version > stock);
}

[Fact] public void RuleViewsHandOutNoDraftCopies()
{
    const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    Assert.Null(typeof(BehaviorEditorView).GetProperty("Document", all));
    Assert.Null(typeof(DynamicsEditorView).GetProperty("Document", all));
}
```

A fájl meglévő segédjei: `Dynamics()` egy készlettel és egy áramlással betöltött `DynamicsEditorState`-et, `Equation()` ennek egyenlet-állapotát (`BehaviorEditorState`) adja. A `using` mellé kell a `System.Reflection`.

- [ ] **Step 3:** `--filter "EditorStateTests"`. Várt: fordítási hiba vagy bukás a négy új teszten (`Version` nem létezik, `Document` még megvan).

- [ ] **Step 4: Megvalósítás.**
  - `BehaviorEditorState`: `Version` a `buffer.Changing` és `buffer.Replaced` kezelőjében nő. A `Validate` a `validatedJson` helyett `validatedVersion`-t hasonlít (`ClearValidation` `-1`-re állítja); a 67. sori megjegyzés helyére: a húzás is `Changing`-et küld, ezért a verzió elég.
  - `DynamicsEditorState`: ugyanígy a saját `buffer` eseményeiből (az egyenlet változása a `Remember`-en át ide fut).
  - `BehaviorEditorView`: `Document` törlése; `Version`, `Graphs => model.Graphs.AsReadOnly()`, `Controllers => model.Controllers.AsReadOnly()`. `DynamicsEditorView`: `Document` törlése, `Version`.
  - `RuleWorkspaceView.DrawCommonSelection`: a `before`/`after` JSON helyett `(behaviors.Version, dynamicsEditor.Version)` a rajzolás előtt és után; `pendingCommonChange |= előtte != utána`.
  - `RuleBookView.Calculation`: a kifejezésszerkesztő `before`/`after` JSON-ja helyett `expressionEditor.Version`; a gráfot `expressionEditor.Graphs.Single()` adja; a `RuleBookEditor.SetCalculation` maga klónozza.
  - A többi olvasó (`Shell.Badge`, `Lists`, `ResponseCards`, `RuleLibraryView`, `Project.cs:59`, `CommonRules.AddResponseCurve`) a `behaviors.Graphs` / `behaviors.Controllers` listát olvassa. A `RuleLibraryView` ciklusai `.ToArray()`-jal maradnak, mert közben szerkeszthetnek.
  - `EditorStateTests:246`: `view.Document.Flows[0]` → `view.Flows[0]`.

- [ ] **Step 5:** `--filter "EditorStateTests|EditorMaintenanceTests|ResponseRuleCardTests|BehaviorAuthoringTests|EditorArchitectureTests"`. Várt: PASS. Ellenőrzés: `grep -rn "\.Document\b" ForesTycoon.Editor --include=*.cs | grep -i "behaviors\.\|dynamicsEditor\.\|expressionEditor\."` üres.

- [ ] **Step 6:** Commit: `Track rule edits by version instead of copying the draft every frame`.

### Task 2: Egy számmező (K3)

**Files:**
- Modify: `ForesTycoon.Editor.Core/TuningInput.cs`
- Create: `ForesTycoon.Editor/EditorFields.cs`
- Modify: `ForesTycoon.Editor/RuleTuningView.cs`, `ForesTycoon.Editor/WorldEditorWidgets.cs`, `ForesTycoon.Editor/SoilEditorView.cs`, `ForesTycoon.Editor/SpeciesEditorView.cs`
- Test: `ForesTycoon.Tests/EditorTuningInputTests.cs`

**Interfaces:**
- Produces (Core): `readonly record struct NumberSpec(double Min, double Max, double? Default, TuningInputKind Kind, string Format, string[] Choices)`; `NumberSpec TuningInput.Spec(RuleParameter p)` (Format `"%.6g"`, Default `p.Default`); `double TuningInput.Accept(NumberSpec spec, double value)` — ugyanaz a szabály, mint ma: az alapérték float-képe pontosan az alapértékre áll, nem `Number` fajtánál kerekít, majd a határok közé szorít. A meglévő `Accept(RuleParameter, double)` ezt hívja.
- Produces (Editor): `static bool EditorFields.Number(string id, double value, NumberSpec spec, Action<double> set)` — a `RuleTuningView.Input` mai törzse (jelölő, lista, `DragInt`, `DragFloat` a mai sebességgel), borostyán szöveggel, ha `Default` van és az érték eltér tőle; `true`, ha a szerkesztés lezárult. A `set` az `Accept` utáni értéket kapja.

- [ ] **Step 1: Bukó tesztek** az `EditorTuningInputTests`-be:

```csharp
[Fact] public void ACountSpecRoundsAndClampsAndANumberSpecRestoresTheExactDefault()
{
    var count = new NumberSpec(1, 10, 3, TuningInputKind.Count, "%d", []);
    Assert.Equal(4, TuningInput.Accept(count, 3.6)); Assert.Equal(10, TuningInput.Accept(count, 99));
    var number = new NumberSpec(0, 1, 0.1, TuningInputKind.Number, "%.6g", []);
    Assert.Equal(0.1, TuningInput.Accept(number, (float)0.1)); Assert.Equal(0, TuningInput.Accept(number, -3));
}

[Fact] public void EveryTunableNumberIsAcceptedTheSameThroughItsSpec()
{
    foreach (var p in CurrentGameRules.Build().Rules.SelectMany(r => r.Parameters).Where(p => p.Tunable))
        foreach (double raw in new[] { p.Min - 1, p.Max + 1, (p.Min + p.Max) / 2, (float)p.Default })
            Assert.Equal(TuningInput.Accept(p, raw), TuningInput.Accept(TuningInput.Spec(p), raw));
}
```

- [ ] **Step 2:** `--filter "EditorTuningInputTests"`. Várt: fordítási hiba (`NumberSpec` nincs).
- [ ] **Step 3: Megvalósítás.** `TuningInput` a fenti két taggal; `EditorFields.Number` a `RuleTuningView.Input` törzséből; a `RuleTuningView.Input` ezt hívja `TuningInput.Spec(p)`-vel és `SetParameter`-rel.
- [ ] **Step 4: Világtípusok.** `WorldEditorWidgets.Number(id, get, set, step, format, min, max)` és `Unit(id, get, set)` törzse `EditorFields.Number` lesz (`Kind = Number`, `Default = null`; a `Unit` 0–1, `"%.2f"`, és a `set` előtt `Math.Round(v, 3)`); a `step` paraméter megszűnik, a hívók (biom, fafaj) elhagyják. A `SoilEditorView` beágyazott `InputDouble` / `SliderFloat` sorai `Number` / `Unit` hívások lesznek ugyanazzal a formátummal és határral (telítettség, vízkapacitás, hervadáspont, beszivárgás, drénezés: `Number`; teherbírás, termékenység, két generálási érték: `Unit`). A `SpeciesEditorView` egyedszám-mezője (`InputInt`) `EditorFields.Number` `Count` fajtával, a mai határokkal.
- [ ] **Step 5:** `--filter "EditorTuningInputTests|EditorConstructionTests|SceneStructureTests|EditorMaintenanceTests"`. Várt: PASS. `grep -n "InputDouble\|InputInt\|SliderFloat" ForesTycoon.Editor/SoilEditorView.cs ForesTycoon.Editor/SpeciesEditorView.cs` üres.
- [ ] **Step 6:** Commit: `Edit every game and type number with one field`.

### Task 3: Lista és részletek, egy szabálysor (K5)

**Files:**
- Modify: `ForesTycoon.Editor/EditorStyle.cs` (vagy a `BeginPanel` mellett lévő fájl)
- Modify: `ForesTycoon.Editor/SoilEditorView.cs`, `BiomeEditorView.cs` (biom és felszínanyag), `SpeciesEditorView.cs`, `MissionEditorView.cs`, `RuleWorkspaceView.Lists.cs`
- Test: `ForesTycoon.Tests/EditorMaintenanceTests.cs`

**Interfaces:**
- Produces: `static void EditorStyle.ListDetail(string listId, string formId, float listWidth, Action list, Action detail)` — `BeginPanel(listId, (listWidth, 0))`, `list()`, `EndPanel()`, `SameLine()`, `BeginPanel(formId, Vec2.Zero)`, `detail()`, `EndPanel()`. A panelazonosítók a maiak, a görgetési állapot megmarad.
- Produces: `private void RuleWorkspaceView.CommonRow(string key, string label, string tooltip = null)` — `Selectable(label + "##common-" + key, kiválasztva)`, kattintásra `ShowCommonRule(key)`, a tooltip lebegéskor.

- [ ] **Step 1: Bukó teszt** az `EditorMaintenanceTests`-be, a 33. sor körüli rajzoló teszt mintájára (`ImGuiController` + `RecordingUiBackend`, `editor.Draw(world, ref open)`):

```csharp
[Fact] public void EveryListAndDetailPageClosesItsPanelsWhenTheDetailStopsEarly()
{
    // Species tabs 1 and 2 and an empty mission list leave the detail early.
    foreach (var (page, setup) in new (EditorPage, Action<EditorUiState>)[] {
        (EditorPage.Soils, _ => { }), (EditorPage.Biomes, ui => ui.Biomes.Tab = 1), (EditorPage.Biomes, ui => ui.Biomes.Tab = 0),
        (EditorPage.Species, ui => ui.Species.Tab = 1), (EditorPage.Species, ui => ui.Species.Tab = 2), (EditorPage.Missions, _ => { }) })
        DrawPage(page, setup); // two frames; ImGui throws on an unbalanced child
}
```

A `DrawPage` a tesztosztály segédje: új `RuleEditorView`, `EnsureProject`, `ShowPage(page)`, `setup(ui)`, két képkocka. Ha a jelenlegi kód már átmegy, a teszt őrként marad (a korai kilépések ma kézzel zárnak); ez a teszt az átírást védi.

- [ ] **Step 2:** `--filter "EditorMaintenanceTests"`. Várt: fordítási hiba (`DrawPage`), majd a segéd után PASS a mai kódon — ezt naplózd a főkönyvben, nem hiba.
- [ ] **Step 3: Megvalósítás.** Az öt oldal `ListDetail`-t hív; a részletben a mai `ImGui.EndChild(); return;` párok sima `return`-ök. A küldetéslista szélessége marad `280`, a többié `ImGui.GetFontSize() * 15.5f`. A `ProcessList`, `ControllerList` (meglévő és „+ … munkaciklusa” sorok) és `StockList` sorai `CommonRow`-t hívnak; a `ResponseList` a kapcsolója miatt `RuleCardEntry` marad.
- [ ] **Step 4:** `--filter "EditorMaintenanceTests|EditorConstructionTests|ResponseRuleCardTests"`. Várt: PASS.
- [ ] **Step 5:** Commit: `Share the list and detail layout and the common rule row`.

### Task 4: Közös mozgatás és nagyítás a vásznakon (K6)

**Files:**
- Create: `ForesTycoon.Editor.Core/CanvasZoom.cs`
- Modify: `ForesTycoon.Editor/EditorStyle.cs`, `ForesTycoon.Editor/BehaviorEditorView.cs`, `BehaviorEditorView.Controllers.cs`, `RuleCatalogMapView.cs`
- Test: `ForesTycoon.Tests/CanvasZoomTests.cs` (új)

**Interfaces:**
- Produces (Core): `static (Vector2 Pan, float Zoom) CanvasZoom.Wheel(Vector2 mouse, Vector2 origin, Vector2 pan, float zoom, float wheel, float min, float max)` — `next = clamp(zoom * (1 + wheel * .1f), min, max)`, `pan' = mouse - origin - (mouse - origin - pan) * next / zoom`.
- Produces (Editor): `static void EditorStyle.PanZoom(bool hover, Vec2 origin, ref Vec2 pan, ref float zoom, float min, float max)` — jobb gombos húzás: `pan += MouseDelta`; görgő: `CanvasZoom.Wheel`.

- [ ] **Step 1: Bukó tesztek**

```csharp
[Fact] public void ZoomingKeepsThePointUnderTheMouseInPlace()
{
    Vector2 origin = new(100, 50), pan = new(20, -10), mouse = new(400, 300); float zoom = .8f;
    Vector2 world = (mouse - origin - pan) / zoom;
    var (p, z) = CanvasZoom.Wheel(mouse, origin, pan, zoom, 2, .15f, 1.8f);
    Assert.Equal(.96f, z, 5); Assert.Equal(mouse.X, (origin + p + world * z).X, 3); Assert.Equal(mouse.Y, (origin + p + world * z).Y, 3);
}

[Fact] public void ZoomStopsAtItsLimits()
{
    Assert.Equal(1.8f, CanvasZoom.Wheel(Vector2.Zero, Vector2.Zero, Vector2.Zero, 1.7f, 5, .15f, 1.8f).Zoom);
    Assert.Equal(.3f, CanvasZoom.Wheel(Vector2.Zero, Vector2.Zero, Vector2.Zero, .31f, -5, .3f, 1.8f).Zoom);
}
```

- [ ] **Step 2:** `--filter "CanvasZoomTests"`. Várt: fordítási hiba.
- [ ] **Step 3: Megvalósítás.** A három vászon mai négy sora helyett `EditorStyle.PanZoom(hover, origin, ref pan, ref zoom, min, max)` a mai határokkal: gráf `.15f–1.8f`, munkaciklus `.3f–1.8f`, katalógus `.35f–1.6f`. Az illesztés (fit) marad a helyén: a gráfé és a katalógusé más képlet, egyesítésük a képet változtatná.
- [ ] **Step 4:** `--filter "CanvasZoomTests|EditorComponentTests|BehaviorControllerTests"`. Várt: PASS.
- [ ] **Step 5:** Commit: `Pan and zoom every editor canvas the same way`.

### Task 5: Kis közös elemek (K7)

**Files:**
- Modify: `ForesTycoon.Editor/WorldEditorWidgets.cs`, `BiomeEditorView.cs`, `SoilEditorView.cs`, `MapEditorView.cs`, `MapEditorView.Structures.cs`, `TreeShapeEditorView.cs`, `TuningEditorView.cs`, `TrialEditorView.cs`
- Modify: `ForesTycoon/UI/GameIcons.cs`, `ForesTycoon/App/Viewport.Hud.cs`
- Test: `ForesTycoon.Tests/EditorTuningInputTests.cs` (felszínnevek), `ForesTycoon.Tests/EditorComponentTests.cs` (fafajikon)

**Interfaces:**
- Produces: `static bool WorldEditorWidgets.ColourField(string id, string hex, Action<string> set)` — `ColorEdit3(id, NoInputs)`, változáskor `set(Hex(...))`; öt hívó: biom, felszínanyag, magassági öv, talaj, talajszint.
- Produces: `private void MapEditorView.BrushSize()` — `SetNextItemWidth(-60); SliderInt("Méret", ref brushSize, 1, 6)`; négy hívó.
- Produces: `static bool WorldEditorWidgets.Overridable(bool own, string resetId, string resetHelp, Func<bool> field, Action reset)` — saját értéknél borostyán mezőháttér, utána „alap” gomb; `true`, ha a mező szerkesztése lezárult vagy visszaállítás történt. Három hívó: `ShapeRow`, a színsor `Row`, a kéregminta.
- Produces: `static string WorldEditorWidgets.PavingName(string surface)` — `Asphalt` → „Aszfalt”, `Macadam` → „Makadám”, `Dirt` → „Földút”, minden más → „Közelítőnyom”; hívók: építménylista, térképmagyarázat, `TuningEditorView.SurfaceNames` nevei.
- Produces: `static GameIcon GameIcons.ForSpecies(ForestSpecies species)` — a `Viewport.Hud.SpeciesIcon` mai törzse; a HUD és a térkép erdőrétege is ezt hívja.
- Produces: `static void WorldEditorWidgets.GradientLegend(string low, string high, Vec4 from, Vec4 to)` — a `MapLegend` végi színátmenet; a `MapLegendTraffic` erre és a „szürke: burkolt út” szövegre fogy.

- [ ] **Step 1: Bukó tesztek**

```csharp
[Fact] public void EveryRoadSurfaceHasOneHungarianName()
{
    Assert.Equal("Aszfalt", WorldEditorWidgets.PavingName("Asphalt")); Assert.Equal("Makadám", WorldEditorWidgets.PavingName("Macadam"));
    Assert.Equal("Földút", WorldEditorWidgets.PavingName("Dirt")); Assert.Equal("Közelítőnyom", WorldEditorWidgets.PavingName("Trail"));
}

[Fact] public void TheMapAndTheHudShowTheSameSpeciesIcon()
{
    Assert.Equal(GameIcon.Spruce, GameIcons.ForSpecies(ForestSpecies.Larch)); Assert.Equal(GameIcon.Oak, GameIcons.ForSpecies(ForestSpecies.TurkeyOak));
    Assert.Equal(GameIcon.Birch, GameIcons.ForSpecies(ForestSpecies.Birch)); Assert.Equal(GameIcon.Beech, GameIcons.ForSpecies(ForestSpecies.Ash));
}
```

- [ ] **Step 2:** `--filter "EditorTuningInputTests|EditorComponentTests"`. Várt: fordítási hiba.
- [ ] **Step 3: Megvalósítás** a fenti hívókkal. A fafajfa szín-`Row` a mai `DisplayHex | PickerHueWheel` jelzőkkel marad, nem a `ColourField`-et hívja (más mező), csak az `Overridable`-t.
- [ ] **Step 4:** `--filter "EditorTuningInputTests|EditorComponentTests|EditorMaintenanceTests"`. Várt: PASS. `grep -c "ColorEdit3" ForesTycoon.Editor/*.cs` összesen 2 (`ColourField` és a fafaj színsora); `grep -c "SliderInt(\"Méret\"" ForesTycoon.Editor/MapEditorView.cs` 1.
- [ ] **Step 5:** Commit: `Share the colour, brush, override, paving, icon and legend widgets`.

### Task 6: Egy navigációs enum, közvetlen hívások (K10)

**Files:**
- Modify: `ForesTycoon.Editor/EditorUiState.cs`, `RuleEditorView.World.cs`, `RuleEditorView.TreeShape.cs`, `Program.cs`, `RuleEditorSmokeTest.cs`, `BiomeEditorView.cs`, `TrialEditorView.cs`, `TuningEditorView.cs`
- Delete: `ForesTycoon.Editor.Core/RuleBookSession.cs`, `ForesTycoon.Editor/CurrentRulesView.Vehicles.cs`
- Modify: `ForesTycoon.Editor.Core/RuleBookEditor.cs`, `RuleBookContext.cs`, `RuleObjectBrowserContext.cs`, `RuleWorkspaceView.cs`, `RuleOverviewView.cs`, `RuleBookView*.cs`, `RuleObjectBrowserView.cs`, `RuleEditorView.cs`, `CurrentRulesView.cs`, `EditorMaintenanceBenchmark.cs`
- Test: `ForesTycoon.Tests/EditorArchitectureTests.cs`, `RuleFieldAnalysisTests.cs`, `EditorCoreArchitectureTests.cs`

**Interfaces:**
- Produces: `void RuleEditorView.Show(EditorPage page, MapLayer layer = MapLayer.Soil, int tile = -1, int index = 0)` — oldalváltás; `Map`-nál réteg és csempe, `Soils` / `Species` oldalon a kiválasztott elem. Megszűnik: `WorldTab`, `TypeTab`, `ShowWorld`, `ShowWorldTypes` (a `rule` paraméterét semmi nem olvasta).
- Produces: `RuleBookEditor.ExpressionNames`, `ReadableFields`, `WritableFields`, `FieldUses()` (a `RuleBookSession` mai törzsével, a `document.Version` gyorsítótárral). A nézetek és kontextusok `RuleBookEditor`-t kapnak (`document.RuleBook`); a `Describe*` hívások helyett közvetlenül `sentence.Rule(rule)`, `sentence.Term(...)`, `sentence.Condition(...)`, `sentence.Factor(...)`.
- Produces: `VehicleGeometryView CurrentRulesView.Vehicles`; a hívók (`TuningEditorView`, próba) ezen át érik el a járműnézetet, a `GeometryLayoutTab` / `GeometryBindingTab` a `VehicleGeometryView`-ról.

- [ ] **Step 1: Bukó teszt** az `EditorArchitectureTests`-be:

```csharp
[Fact] public void OnePageEnumOpensEveryPageAndItsItem()
{
    using var world = FoundationPersistenceTests.FlatWorld(); var editor = new RuleEditorView(); Invoke(editor, "EnsureProject", world);
    editor.Show(EditorPage.Species, index: 2); var ui = Field<EditorUiState>(editor, "ui");
    Assert.Equal(EditorPage.Species, ui.Page); Assert.Equal(2, ui.Species.Selected);
    editor.Show(EditorPage.Map, MapLayer.Water, tile: 7); Assert.Equal(MapLayer.Water, ui.Map.Layer); Assert.Equal(7, ui.Map.SelectedTile);
    Assert.Null(typeof(RuleEditorView).Assembly.GetType("ForesTycoon.Editor.WorldTab"));
    Assert.Null(typeof(EditorDocument).Assembly.GetType("ForesTycoon.Editor.Core.RuleBookSession"));
}
```

Az `Invoke` és `Field` segéd az `EditorMaintenanceTests`-ben / `EditorArchitectureTests`-ben már megvan; ha a mező neve nem `ui`, a `RuleEditorView` mezőjét használd.

- [ ] **Step 2:** `--filter "EditorArchitectureTests"`. Várt: fordítási hiba (`Show` nincs).
- [ ] **Step 3: Megvalósítás.** Navigáció; `RuleBookSession` törlése a fenti áthelyezéssel (tesztek: `RuleFieldAnalysisTests.Open` `document.RuleBook`-ot ad, az `EditorCoreArchitectureTests` listájából kikerül a `typeof(RuleBookSession)`, a benchmark `document.RuleBook`-ot használ); `CurrentRulesView.Vehicles.cs` törlése. A négy fájl elejére másolt, téves „world pages … WorldTab” összefoglaló helyére egy-egy sor arról, amit az osztály tényleg csinál.
- [ ] **Step 4:** `--filter "EditorArchitectureTests|RuleFieldAnalysisTests|EditorCoreArchitectureTests|RuleObjectModelTests|EditorComponentTests"`. Várt: PASS. `grep -rn "WorldTab\|TypeTab\|RuleBookSession" --include=*.cs .` üres (az `obj` mappán kívül).
- [ ] **Step 5:** Commit: `Navigate by one page enum and call the rule book and vehicles directly`.

### Task 7: Halott és csak tesztből hívott tagok (K11)

**Files:**
- Modify: `ForesTycoon.Editor.Core/AuthoringOperations.cs`, `BehaviorGraphEditor.cs`, `WorkshopVersions.cs`, `EditorDocument.cs`
- Modify: `ForesTycoon.Editor/EditorUiState.cs`, `RuleLibraryView.cs`, `RuleEditorView.Workshop.cs`, `RuleWorkshopModel.cs`
- Test: `BehaviorAuthoringTests.cs`, `NativeProcessHookTests.cs`, `FullRuleEditorTests.cs`, `RuleWorkshopTests.cs`, `SystemModelTests.cs`, `EditorStateTests.cs`

Törlendő, a tesztjeivel együtt:

| Tag | Teszt |
|---|---|
| `AuthoringOperations.AddInfluence`, `InfluenceNodeCount`, `BehaviorGraphEditor.AddInfluence` | `InfluenceCommandProducesAMeasurableEffectAndIsUndoable`, `AddedInfluenceCompilesAndScalesTheResultByTheQuantity` törlése; `MissingOutputModifiers…` `AddInfluence` sora törlése |
| `AuthoringOperations.Instantiate(model, …)` | `FullRuleEditorTests:47` → `AuthoringOperations.InstallInstance(model, AuthoringOperations.PrepareInstance(template, 42))` |
| `EditorUiState.TemplateId` és az írása a `RuleLibraryView`-ban | — |
| `WorkshopVersions.Tested`, `CompleteTrial` és hívása (`RuleEditorView.Workshop.cs:33`) | `RuleWorkshopTests`: a `CompleteTrial` / `Tested` sorok törlése, a többi állítás marad |
| `RuleWorkshopModel.FieldName` | `SystemModelTests:27–28` törlése |
| `EditorDocument.RememberAuthoring` | `EditorStateTests:207, 228`: `document.EditAuthoring(a => a.Entries["test"] = …)` |

Marad (van nem teszt hívója vagy őrként szolgál): `BehaviorEditorState.Instantiate`, `ForestYearScenario.StartPreviewHaul`, `PresentationEditorView.IsAuditioning`, `RuleEditorView.ProjectLoadError`, `TuningEditorView.SurfaceKeys`, `ProjectWorkflow.SaveDraft`.

- [ ] **Step 1:** Tesztek átírása és törlése a táblázat szerint. `--filter "BehaviorAuthoringTests|FullRuleEditorTests|RuleWorkshopTests|SystemModelTests|EditorStateTests|NativeProcessHookTests"`. Várt: PASS (a tagok még megvannak).
- [ ] **Step 2:** A tagok törlése. `dotnet build ForesTycoon.sln -c Release`. Várt: 0 figyelmeztetés, 0 hiba.
- [ ] **Step 3:** Ugyanaz a szűrő. Várt: PASS. `grep -rnw "AddInfluence\|TemplateId\|CompleteTrial\|RememberAuthoring\|FieldName" --include=*.cs ForesTycoon.Editor ForesTycoon.Editor.Core ForesTycoon.Tests` üres; az `Instantiate` csak a `BehaviorEditorState`-ben és hívóiban.
- [ ] **Step 4:** Commit: `Delete editor members only tests used`.

### Task 8: Ellenőrzés a futó editorban

- [ ] **Step 1:** `dotnet build ForesTycoon.sln -c Release`. Várt: 0 figyelmeztetés, 0 hiba.
- [ ] **Step 2:** `--filter "Editor|RuleWorkshop|RuleFieldAnalysis|BehaviorAuthoring|CanvasZoom|ResponseRuleCard|SystemModel|NativeProcessHook|FullRuleEditor"`. Várt: PASS.
- [ ] **Step 3:** `dotnet ForesTycoon.Editor/bin/Release/net8.0/ForesTycoon.Editor.dll --smoke-test`. Várt: kilépési kód 0.
- [ ] **Step 4:** Az `artifacts/rule-editor` képeit fájlonként (`sha256sum`) hasonlítsd a `before/` mappához. Eltérés csak a talaj-, fafaj- és biomoldalon lehet (K3 számmezők); minden eltérő képet nyiss meg, és nézd meg, hogy csak a számmező kinézete más. Más eltérés hiba: javítsd, mielőtt továbblépsz.
- [ ] **Step 5:** A review 3. részében a K2, K3, K5, K6, K7, K10, K11 sor mellé állapot: kész, a tesztje nevével; a fejléc „hátravan” listájából kikerül a 2. szakasz. Commit: `Record the editor consolidation`.

---

## További szakaszok

Változatlanul az 1. szakasz tervének végén lévő táblázat szerint (3–8.), mindegyik saját tervvel.
