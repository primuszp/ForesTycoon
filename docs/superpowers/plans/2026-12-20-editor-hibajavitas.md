# Editor-átalakítás, 1. szakasz: hibajavítás – megvalósítási terv

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Az editor ne omoljon össze, ne veszítsen adatot, és a tesztvilág mindig azt mutassa, amit a szerző beállított (H1–H23).

**Architecture:** A javítások a `ForesTycoon.Editor.Core` szerkesztő-osztályaiba és a közös segédekbe kerülnek, hogy ImGui nélkül tesztelhetők legyenek; a nézetek csak hívják őket. A fájlformátum és a gráfmotorok nem változnak.

**Tech Stack:** C# / .NET 8, ImGui.NET, OpenTK, xUnit.

**Spec:** `docs/editor-review-2026-12-20.hu.md`, B megközelítés (jóváhagyva 2026. december 20-án).

## Global Constraints

- Csak célzott tesztek: `dotnet test ForesTycoon.Tests -c Release --filter "<osztályok>"`. A teljes, kb. 20 perces csomag nem fut.
- A commitokban nincs Claude `Co-Authored-By` sor. Munkaág: `editor-11-oldal`; push csak külön kérésre.
- A mentett projektek és jelenetek formátuma nem változik, a régi fájlok megnyithatók maradnak.
- `ForesTycoon.Editor.Core` nem hivatkozhat ImGui-ra, GL-re vagy a hosztra.
- A felület szövege magyar.
- Új függőség nincs.

## Review Focus

1. Régi mentés, amelyben már 0-s `ObjectId`-ra kötött gráf van: változatlanul megnyílik, és az objektum kiválasztható hozzá (4. feladat).
2. Mentés, miközben egy külső eszköz a munkapéldányt átírta: a jelenet elmentődik, a külső változat megmarad (5. feladat).
3. Szerkesztés, miközben a tesztvilág épül: a módosítás az építés után kerül át, nem vész el (6. feladat).
4. Olyan sablonfájl, amely részben hibás: semmi nem kerül a könyvtárba, és a visszavonási lista sem változik (3. feladat).
5. Hiányzó hangfájl: a szabályok alkalmazhatók, a közzététel megnevezi a fájlt (6. feladat).

---

### Task 1: Készlet értéke és a számmezők (H1, H2, H20, H22 első fele)

**Files:**
- Modify: `ForesTycoon.Editor.Core/DynamicsEditorState.cs`, `ForesTycoon.Editor/RuleWorkspaceView.CommonRules.cs`, `ForesTycoon.Editor/RuleEditorView.Project.cs`
- Create: `ForesTycoon.Editor.Core/TuningInput.cs`
- Modify: `ForesTycoon.Editor/RuleTuningView.cs`, `ForesTycoon.Editor/TuningEditorView.cs`
- Test: `ForesTycoon.Tests/EditorTuningInputTests.cs` (új)

**Interfaces:**
- Produces: `double DynamicsEditorState.ReadStock(string key, Func<string, double> world, IReadOnlyDictionary<string, double> running)` — `stock.` kulcsnál a futó érték, ennek hiányában `Initial`; más kulcsnál `world(key)`.
- Produces: `enum TuningInputKind { Toggle, Choice, Count, Number }`, `static class TuningInput { TuningInputKind Kind(RuleParameter p); IReadOnlyList<string> Choices(string key); double Accept(RuleParameter p, double value); }`

- [ ] **Step 1: Bukó tesztek**

```csharp
[Fact] public void ANewStockReadsItsInitialValueUntilTheTestWorldKnowsIt()
{
    var state = new DynamicsEditorState(); string id = state.CreateStock();
    state.EditStock(state.Stocks[0], s => s.Initial = 12);
    double World(string key) => throw new ArithmeticException(key);
    Assert.Equal(12, state.ReadStock("stock." + id, World, new Dictionary<string, double>()));
    Assert.Equal(5, state.ReadStock("stock." + id, World, new Dictionary<string, double> { [id] = 5 }));
}

[Fact] public void EveryTunableNumberAcceptsWhatItsFieldCanProduce()
{
    foreach (var p in CurrentGameRules.Build().Rules.SelectMany(r => r.Parameters).Where(p => p.Tunable))
        foreach (double raw in new[] { p.Min, p.Max, p.Min + (p.Max - p.Min) * .37, double.Epsilon })
            _ = GameTuning.FromOverrides(new Dictionary<string, double> { [p.Key] = TuningInput.Accept(p, raw) });
}

[Theory]
[InlineData("SeasonalForestry", TuningInputKind.Toggle)]
[InlineData("ForestryOfficeRequired", TuningInputKind.Toggle)]
[InlineData("TruckTrailerLayout", TuningInputKind.Choice)]
[InlineData("ProcessorSteeringModel", TuningInputKind.Choice)]
[InlineData("DieselPrice", TuningInputKind.Number)]
public void TheFieldFollowsTheParameter(string key, TuningInputKind kind) { /* Assert.Equal(kind, TuningInput.Kind(a kulcs paramétere)) */ }

[Fact] public void EverySurfaceRowNamesExistingParameters()
{   // TuningEditorView.SurfaceKeys: a SurfaceRows nem null kulcsai
    var known = CurrentGameRules.Build().Rules.SelectMany(r => r.Parameters).Select(p => p.Key).ToHashSet();
    Assert.All(TuningEditorView.SurfaceKeys, key => Assert.Contains(key, known));
}
```

- [ ] **Step 2:** Futtatás: `--filter "EditorTuningInputTests"`. Várt: fordítási hiba, majd a négy teszt bukik.
- [ ] **Step 3:** `ReadStock` megírása. A `PreviewValue` nem élő ága és a `DrawCommonSelection` mindkét `world.ReadRuleValue` átadása ezt használja (`world.DynamicsValues` a `running`).
- [ ] **Step 4:** `TuningInput` megírása. `Accept`: `Math.Clamp(Min, Max)`, majd `Number` kivételével `Math.Round`; ha a `float` kerekítésű érték az alapérték, az alapértéket adja. A választólisták szövege a `RuleTuningView` két mostani listája.
- [ ] **Step 5:** A `RuleTuningView` `Field` és `ParameterRow` metódusa egyetlen privát `bool Input(RuleParameter p, string id, out double value)` rajzolót hív (jelölőnégyzet, lista, `DragInt`, `DragFloat`).
- [ ] **Step 6:** A „Forgalmi kopás szorzója” sor törlése a `SurfaceRows`-ból. A „Mind alapra” csak a `Match` szerint látható sorokat állítja vissza; felirata szűrésnél „Láthatók alapra”.
- [ ] **Step 7:** `--filter "EditorTuningInputTests|EditorComponentTests|GameTuningTests|DynamicsRuntimeTests"`. Várt: PASS. Commit: `Read new stocks safely and give each tuning number its own field`.

### Task 2: Szabálykönyv (H10, H11, H16, H21, H22 második fele)

**Files:**
- Modify: `ForesTycoon.Editor.Core/RuleBookEditor.cs`, `RuleInfluenceEditor.cs`, `EditorHistoryService.cs`
- Modify: `ForesTycoon.Editor/RuleBookView.Calculation.cs`, `RuleBookView.RuleGroups.cs`, `RuleCurveEditorView.cs`
- Modify: `ForesTycoon.Rules/RuleCurve.cs`
- Test: `RuleBookEditorTests.cs`, `RuleInfluenceEditorTests.cs`, `EditorHistoryServiceTests.cs`, `BehaviorCurveTests.cs`

**Interfaces:**
- Produces: `void RuleCurve.MovePoint(int index, double x, double y)` — X a két szomszéd között marad `max(1e-8, tartomány × 0.0001)` távolsággal; a görberajzoló húzása is ezt hívja.
- Produces: `SetMode(rule, effect, mode, flowName)` `effect.Influence == null` mellett is működik, és elfogadja az `"action"` módot; művelet és érték közötti váltáskor a célt a hatókör első megfelelő elemére állítja.

- [ ] **Step 1: Bukó tesztek**

```csharp
[Fact] public void ResetAlsoRestoresWhenTheRuleRuns()
{   // traffic.wear: hatóköre passage
    var document = Document(); var starter = RuleEngine.StarterRules().Single(r => r.Id == "traffic.wear");
    var rule = document.RuleBook.AddStarter(starter); document.RuleBook.SetScope(rule, "tile");
    Assert.True(document.RuleBook.RestoreVisualRule(rule));
    Assert.Equal((starter.Scope, starter.Schedule), (rule.Scope, rule.Schedule)); _ = Compile(document);
}
[Fact] public void ACalculatedEffectCanBecomeAFlowAndBack()
{
    var document = Document(); var rule = document.RuleBook.CreateEmpty(); var effect = document.RuleBook.AddCalculation(rule);
    document.RuleBook.Influences.SetMode(rule, effect, "flow", "Átadás"); Assert.Equal("Átadás", effect.FlowName);
    document.RuleBook.Influences.SetMode(rule, effect, "set", ""); Assert.Equal("set", effect.Mode);
}
[Fact] public void ATypedPointCannotPassItsNeighbours()
{
    var curve = new RuleCurve { Family = "points", Points = new() { (0, 1), (5, 2), (10, 3) } };
    curve.MovePoint(1, 50, 7);
    Assert.InRange(curve.Points[1].X, 5, 10); Assert.Equal(7, curve.Points[1].Y);
    Assert.Equal(3, curve.Points[2].Y); Assert.Equal(10, curve.Points[2].X);
}
[Fact] public void AGestureTakesTheNameOfItsFirstCommand()
{   // BeginEdit("szerkesztés") nyitva, közben Execute("hatás módosítása", ...)
    // Assert.Equal("hatás módosítása", document.History.UndoSummary);
}
```

A negyedik teszt párja: ha a gesztus alatt nem futott elnevezett parancs, a neve `Describe(before, after)`.

- [ ] **Step 2:** `--filter "RuleBookEditorTests|RuleInfluenceEditorTests|EditorHistoryServiceTests|BehaviorCurveTests"`. Várt: az új tesztek buknak.
- [ ] **Step 3:** `RestoreVisualRule`: `rule.Schedule = starter.Schedule`. `SetMode` bővítése; a `RuleBookView.Calculation.cs` módváltása `SetMode`-ot hív.
- [ ] **Step 4:** `MovePoint`; a `RuleCurveEditorView.Draw` pontszerkesztése és húzása erre vált, a `Points.Sort` törlődik.
- [ ] **Step 5:** `EditorHistoryService`: a shellben nyitott gesztus `BeginEdit("")`; üres név esetén az első `Execute` összefoglalója lesz a név, ennek hiányában `describe`.
- [ ] **Step 6:** A „Csoport feloldása” a csoport minden tagjára (`all`) hat.
- [ ] **Step 7:** Ugyanaz a szűrő, várt: PASS. Commit: `Restore rule schedules and keep curve points and undo names intact`.

### Task 3: Korlátok és sablonimport (H3, H4)

**Files:**
- Create: `ForesTycoon.Editor.Core/EditorLimits.cs` — állandók: `ControllerStates = 128`, `Transitions = 64`, `Conditions = 16`, `Templates = 1024`, `GraphNodes = 256`
- Modify: `EditorProjectLoader.cs`, `EditorAuthoringCommands.cs`, `BehaviorControllerEditor.cs`, `AuthoringOperations.cs` (mind Core), `ForesTycoon.Editor/BehaviorEditorView.Controllers.cs`
- Test: `EditorAuthoringCommandTests.cs`, `BehaviorAuthoringTests.cs`

**Interfaces:**
- Produces: `static bool EditorProjectLoader.ValidTemplate(RuleTemplate template)` — a betöltő és az import közös vizsgálata.
- Produces: `bool CanAddState(controller)`, `CanAddTransition(state)`, `CanAddCondition(transition)` a `BehaviorControllerEditor`-ban; az `Add…` metódusok a korlátnál `InvalidOperationException`-t dobnak, előzmény felvétele előtt.

- [ ] **Step 1: Bukó tesztek**

```csharp
[Fact] public void AnImportThatCouldNotBeReopenedIsRejectedAsAWhole()
{   // egy jó sablon + egy, amelynek gráfja 257 csomópontos
    Assert.Throws<InvalidDataException>(() => document.Library.Import(json));
    Assert.Empty(document.Library.Templates); Assert.False(document.History.CanUndo);
}
[Fact] public void AnImportedLibraryReopens() { /* Import után EditorProjectLoader.Prepare(document.Capture()) nem dob */ }
[Fact] public void AControllerAtItsLimitsStillReopens()
{   // AddState, AddTransition, AddCondition, amíg CanAdd… igaz
    Assert.Equal((128, 64, 16), (controller.States.Count, state.Transitions.Count, transition.Conditions.Count));
    Assert.Throws<InvalidOperationException>(() => state1.Controllers.AddState(controller));
    _ = EditorProjectLoader.Prepare(project);
}
```

- [ ] **Step 2:** `--filter "EditorAuthoringCommandTests|BehaviorAuthoringTests|EditorProjectLoaderTests"`. Várt: az új tesztek buknak.
- [ ] **Step 3:** Megvalósítás; a nézet három hozzáadó gombja a `CanAdd…` szerint letiltott, súgója: „Elérte a legnagyobb megengedett számot.”
- [ ] **Step 4:** Ugyanaz a szűrő, várt: PASS. Commit: `Share authoring limits between editing, import and reopening`.

### Task 4: Munkaciklus és egyedi kötés mellékhatás nélkül (H6, H7, H13)

**Files:**
- Modify: `ForesTycoon.Editor.Core/BehaviorControllerEditor.cs`, `BehaviorGraphEditor.cs`
- Modify: `ForesTycoon.Editor/BehaviorEditorView.cs`, `BehaviorEditorView.Controllers.cs`, `RuleWorkspaceView.CommonRules.cs`, `RuleEditorView.Project.cs`
- Modify: `ForesTycoon.Rules/LogisticsRules.cs`
- Test: `BehaviorAuthoringTests.cs`, `RuleWorldExportTests.cs`

**Interfaces:**
- Produces: `BehaviorController? Find(string kind)` (csak olvas); `BehaviorController Create(string kind, bool transportCycle)` (meglévőnél azt adja vissza). Az `Ensure` megszűnik, tesztjei `Create`-re váltanak.
- Produces: `BehaviorController CopyForObject(BehaviorController source, ulong objectId)` és `BehaviorGraph CopyForObject(BehaviorGraph source, ulong objectId)` — független másolat új azonosítóval; a forrás `ObjectId`-ja változatlan; ha az objektumnak már van sajátja, azt adja vissza.
- Produces: `static string LogisticsRules.Agent(string kind)` — `"logisticsTruck"` → `"truck"`, más fajtánál önmaga; a `BehaviorTargets` is ezt hívja.

- [ ] **Step 1: Bukó tesztek**

```csharp
[Fact] public void LookingAtAWorkCycleDoesNotCreateOne()
{
    var state = new BehaviorEditorState();
    Assert.Null(state.Controllers.Find("truck")); Assert.Empty(state.Draft.Controllers);
}
[Fact] public void BindingToAnObjectKeepsTheTypeRule()
{
    var state = Controller(); var type = state.Draft.Controllers[0];
    var own = state.Controllers.CopyForObject(type, 7);
    Assert.Null(type.ObjectId); Assert.Equal(7UL, own.ObjectId); Assert.NotEqual(type.Id, own.Id);
    Assert.Same(own, state.Controllers.CopyForObject(type, 7)); Assert.Equal(2, state.Draft.Controllers.Count);
}
[Theory] [InlineData("logisticsTruck", "truck")] [InlineData("logisticsForwarder", "forwarder")] [InlineData("tree", "tree")]
public void LogisticsHooksListTheirMachines(string kind, string agent) => Assert.Equal(agent, LogisticsRules.Agent(kind));
```

Ugyanilyen teszt készül a gráf `CopyForObject` metódusára, valamint egy a 0-s `ObjectId`-val mentett gráf változatlan megnyitására.

- [ ] **Step 2:** `--filter "BehaviorAuthoringTests|RuleWorldExportTests"`. Várt: az új tesztek buknak.
- [ ] **Step 3:** Core-metódusok megírása.
- [ ] **Step 4:** Nézet: ha `Find` null, a lap szövege „A gép a beépített vezérléssel dolgozik.”, alatta két gomb: „Teljes szállítási ciklus” (csak `truck`, `forwarder`) és „Indulási késleltetés”. Csak a gomb hív `Create`-et.
- [ ] **Step 5:** Nézet: az „Egyedi objektum/gép” jelölőnégyzet helyett típusszabálynál „Saját változat egy objektumhoz…” kereshető lista, amely `CopyForObject`-et hív és a másolatot választja ki. Egyedi változatnál „Ehhez kötve: …” és „Törlés, vissza a típusszabályra”.
- [ ] **Step 6:** `ObjectSource`: `LogisticsRules.Agent(kind)` szerint szűr. Ha nincs élő katalógus vagy nincs benne ilyen objektum, a tesztvilág listája jelenik meg, és a fejléc megnevezi a forrást.
- [ ] **Step 7:** Ugyanaz a szűrő, várt: PASS. Commit: `Create work cycles only on request and bind objects through copies`.

### Task 5: Mentés külső módosítás mellett (H5)

**Files:**
- Modify: `ForesTycoon.Editor.Core/ProjectWorkflow.cs`, `ForesTycoon.Editor/RuleEditorView.Project.cs`, `RuleEditorView.Shell.cs`
- Test: `ProjectWorkflowTests.cs`

**Interfaces:**
- Produces: `ProjectOperation.DraftError` (`Exception?`); `bool ProjectWorkflow.DraftConflict`; `void ProjectWorkflow.AcceptExternalDraft()` — a munkapéldány jelenlegi lemezes verzióját veszi alapul, így a következő mentés a külső változatot a `.history` mappába archiválja.

- [ ] **Step 1: Bukó tesztek**

```csharp
[Fact] public async Task AnExternallyChangedDraftDoesNotBlockTheScene()
{   // munkapéldány külső átírása, majd SaveAll
    Assert.Equal(ProjectOperationKind.SceneSaveStarted, started.Kind); Assert.IsType<IOException>(started.DraftError);
    // Poll után: SceneSaved; a munkapéldány még a külső szöveg; DraftConflict == true
}
[Fact] public void AcceptingTheExternalDraftArchivesItOnTheNextSave()
{   // AcceptExternalDraft(); SaveDraft(project)
    // a munkapéldány a saját projekt; a .history mappa egyik fájlja a külső szöveg; DraftConflict == false
}
```

Ha a jelenet útvonala maga a munkapéldány, a `SaveAll` továbbra is `IOException`-t dob; erre is készül teszt.

- [ ] **Step 2:** `--filter "ProjectWorkflowTests"`. Várt: az új tesztek buknak.
- [ ] **Step 3:** Megvalósítás. A felső sávban ütközéskor: „A munkapéldányt más program módosította.” és a „Mentés a sajátommal” gomb; súgója: „A külső változat megmarad a .history mappában.”
- [ ] **Step 4:** Ugyanaz a szűrő, várt: PASS. Commit: `Save the scene when the draft was changed outside the editor`.

### Task 6: A tesztvilág követi a szerkesztést (H8, H9, H12, H14, H15, H19)

**Files:**
- Modify: `ForesTycoon.Editor.Core/EditorDocument.cs`, `EditorDocumentHistory.cs`, `EditorSceneCommands.Types.cs`
- Modify: `ForesTycoon.Editor/RuleEditorView.World.cs`, `RuleEditorView.Project.cs`, `RuleWorkspaceView.cs`, `RuleWorkspaceView.CommonRules.cs`, `MapEditorView.cs`, `PresentationEditorView.cs`, `SoilEditorView.cs`
- Test: `EditorHistoryServiceTests.cs`, `EditorMaintenanceTests.cs`, `EditorSceneCommandsTests.cs`, `WorldEditorTests.cs`

**Interfaces:**
- Produces: `string EditorDocument.PreviewLookKey()` — a jelenet azon részei, amelyeket a `MapPart` kihagy és a futó világ mégis használ: `GroundMaterials`, `ProfileScale`, biom- és övnév/szín, `DryGround`/`WetGround`/`SteepGround`, `Horizons`, források, küldetések. `Version` szerint gyorsítótárazott. A `MapPart` nem változik, így ezek továbbra sem igényelnek újraépítést.
- Produces: `static string? EditorSceneCommands.SoilProblem(SoilTypeDefinition type)` — null vagy a hibás mezőt megnevező mondat (hervadáspont < vízkapacitás < telítettség; pozitív beszivárgás és drénezés).

- [ ] **Step 1: Bukó tesztek**

```csharp
[Fact] public void LookChangesAreNoticedWithoutRequiringARebuild()
{
    var document = Document(); string map = document.PreviewMapKey(), look = document.PreviewLookKey();
    document.History.Edit("szín", () => document.World!.GroundMaterials[0].Color = "#123456");
    Assert.Equal(map, document.PreviewMapKey()); Assert.NotEqual(look, document.PreviewLookKey());
}
[Fact] public void SoilProblemsNameTheField()
{
    var soil = GameWorld.DefaultScenario().SoilTypes[0]; Assert.Null(EditorSceneCommands.SoilProblem(soil));
    soil.WiltingPoint = soil.FieldCapacity + 1; Assert.Contains("Hervadáspont", EditorSceneCommands.SoilProblem(soil));
}
```

További tesztek: (a) sikertelen `ApplyProject` után a közös szabályok függő jelzése megmarad, és a javított dokumentum a következő `FlushChanges` hívásnál átkerül; (b) hiányzó hangfájl mellett az `ApplyPreview` lefut, a közzététel a fájl nevével elutasít; (c) `GroundMaterials` módosítása és egy frissítés után `world.RuleProjectDocument.World.GroundMaterials[0].Color` az új szín.

- [ ] **Step 2:** `--filter "EditorHistoryServiceTests|EditorMaintenanceTests|EditorSceneCommandsTests|WorldEditorTests"`. Várt: az új tesztek buknak.
- [ ] **Step 3:** `RuleEditorView`: `appliedLook` az `appliedScenario` mellett. Befejezett szerkesztés után, ha a térképkulcs egyezik és a megjelenési kulcs nem, `ApplyProject(world, false)`. Épülő világnál az építés végén fut. A „naprakész” jelzéshez mindkét egyezés kell.
- [ ] **Step 4:** `pendingCommonChange` csak sikeres `Try` után törlődik. Ugyanarra a `document.Version`-re nem próbálkozik újra, így a hibaüzenet nem villog. Az „+ Készlet” és „+ Áramlás” is bejegyzi a függő módosítást.
- [ ] **Step 5:** `ValidateAssets` csak `publish` esetén tilt; előnézetnél a hibát üzenetként mutatja.
- [ ] **Step 6:** `PresentationEditorView.Draw`: verzióváltáskor csak az a vázlat frissül, amelynek mentett értéke megváltozott.
- [ ] **Step 7:** Térkép: ha a világ nem aktuális, a térkép fölött sárga sáv: „A tesztvilág régebbi a pályánál, ezért most nem festhetsz.” és „Újraépítés” gomb. Épülés közben: „A tesztvilág épül…”.
- [ ] **Step 8:** Talajlap: `SoilProblem` esetén a mondat pirossal a mezők alatt, és nem indul építés, amíg fennáll.
- [ ] **Step 9:** Ugyanaz a szűrő, várt: PASS. Commit: `Keep the test world in step with look, stock and soil edits`.

### Task 7: Építési hely, fafaj-előnézet, szövegek (H17, H18, H23)

**Files:**
- Modify: `ForesTycoon.Simulation/World/Cargo/ForestryLogistics.cs`, `ForestryLogistics.Fleet.cs`
- Modify: `ForesTycoon.Editor/MapEditorView.Structures.cs`, `TreeAppearancePresentation.cs`, `RuleBookView.Influences.cs`
- Modify: `ForesTycoon.Editor.Core/RuleFieldCatalog.cs`, `ForesTycoon.Simulation/World/RuleEntityTexts.cs`, `RuleEntities.cs`, `ForesTycoon.Rules/RuleCurve.cs`
- Test: `EditorConstructionTests.cs`, `SceneStructureTests.cs`, `EditorStateTests.cs`

**Interfaces:**
- Produces: `string MillProblem(int tile)` és `string DepotProblem(int tile)` a `ForestryLogistics`-ben — null, ha építhető, egyébként a mostani `Status` szövege. A `PlaceMillWork` és `PlaceDepotWork` ugyanezt a vizsgálatot használja, munkalépései megmaradnak.

- [ ] **Step 1: Bukó tesztek**

```csharp
[Fact] public void TheEditorOffersExactlyTheTilesTheSimulationAccepts()
{   // 16 csempés tesztvilág, sarang és álló malom is van rajta; minden csempére:
    // Assert.Equal(world.Logistics.MillProblem(tile) == null, friss másolaton PlaceMill(tile));
    // ugyanez DepotProblem / PlaceDepot párra
}
[Fact] public void AllPhasesShowsAMatureTree() => Assert.Equal(TreeLifePhase.Mature, TreeAppearancePresentation.Phase(0));
[Fact] public void CurveFamiliesAreNamedInHungarian() => Assert.DoesNotContain(RuleCurve.Families, f => f.Name == "Square root");
```

- [ ] **Step 2:** `--filter "EditorConstructionTests|SceneStructureTests|EditorStateTests"`. Várt: az új tesztek buknak.
- [ ] **Step 3:** Megvalósítás. A `BuildingFits` törlődik; a buborék a `…Problem` szövegét mutatja.
- [ ] **Step 4:** Szövegek: „Típusok › Játékparaméterek” → „Játékparaméterek”, „Típusok › Járművek” → „Járművek”; „Square root” → „Gyökös”, leírása „Eleinte erős hatás, utána lassuló növekedés.”; a `RuleEntities.cs` szerzőnek megjelenő angol mezőleírásai magyarul.
- [ ] **Step 5:** Ugyanaz a szűrő és `RuleSchemaDrivenTests|RuleObjectModelTests`, várt: PASS. Commit: `Share building checks and finish the Hungarian labels`.

### Task 8: Ellenőrzés a futó editorban

- [ ] **Step 1:** `dotnet build ForesTycoon.sln -c Release`. Várt: 0 figyelmeztetés, 0 hiba.
- [ ] **Step 2:** `dotnet ForesTycoon.Editor/bin/Release/net8.0/ForesTycoon.Editor.dll --smoke-test`. Várt: kilépési kód 0. Ha a kimeneti mappa eltér, a build naplója adja meg.
- [ ] **Step 3:** A próba képernyőképein: új készlet lapja, 0/1 kapcsoló, munkaciklus üres állapota, elavult tesztvilág sávja, érett fafaj.
- [ ] **Step 4:** A review H1–H23 sorai mellé állapot: javítva, a tesztje nevével, vagy nem reprodukálható, indokkal. Commit: `Record the editor defect fixes`.

---

## További szakaszok

Mindegyik saját tervet kap, amikor sorra kerül, mert a pontos felületei az előző szakasz eredményétől függenek. Mindegyik önmagában is használható editort ad.

| Szakasz | Tartalom | Kész, ha |
|---|---|---|
| 2. Összevonás | K2, K3, K5–K7, K10, K11 | a kép és a viselkedés azonos, képkockánként nincs JSON-másolat |
| 3. Egységes alkalmazás | közös alkalmazási út és figyelmeztető sáv minden oldalon | nincs oldalankénti alkalmazás gomb |
| 4. Szabályok oldal | K4, közös lista, Áttekintés / Gráf / Próba | a hat régi oldal megszűnt |
| 5. Kapcsolatok és keresés | K12, három nézet, Ctrl+K | a három régi oldal megszűnt |
| 6. Többi oldal | Számok, Járművek, Térkép, típusoldalak, Küldetések, Próba | 11 oldal van a menüben |
| 7. Szerkezet | K1, K9 és a K8 maradéka | egy visszavonási rendszer, próbakód a Diagnostics projektben |
| 8. Leírások | elavult editorleírások frissítése vagy törlése | a `docs` az új editort írja le |
