# Az Editor architektúrája

Az Editor szerkesztési állapotának egy tulajdonosa van: az `EditorDocument`.
A felület, a szimulációs próba és a fájlba írás külön felelősség. A parancssori
közzététel ugyanazt a projektfolyamatot használja, mint a grafikus szerkesztő.

```mermaid
flowchart TD
    UI["Editor: ablak, oldalak, EditorUiState"] --> Core["Editor.Core: dokumentum, parancsok, előzmények, projektfolyamat"]
    CLI["RuleProjectCli"] --> Core
    UI --> Game["GameWorld: megjelenítési adapter"]
    Core --> Port["IProjectWorkflowRuntime / IProjectCompiler"]
    Core --> Simulation["Simulation / Rules / RuleCompiler / Engine"]
    Game --> Simulation
```

## Projekt- és komponenshatárok

| Tulajdonos | Felelősség |
| --- | --- |
| `ForesTycoon.Editor.Core` | A munkadokumentum, annak önálló pillanatképei és revíziói; szerkesztési parancsok, előzmények, mentés és közzététel. Nem hivatkozhat a játékhostra, ImGui-ra, OpenGL-re vagy ablakkezelésre. |
| `EditorWindow` / `IEditorProbe` | Az önálló ablak és az élő dioráma / az egyetlen megfigyelési pont a próbáknak, amelyek a `ForesTycoon.Diagnostics/Editor` mappában vannak. |
| `RuleEditorView` | Komponensek összeállítása, ablakkeret, közös keresés, oldalváltás, projekt megnyitása/mentése és a háttérműveletek eredményének megjelenítése. |
| `EditorUiState` | Ablakonkénti kijelölések, szűrők, megnyitott fülek, térképecset és kameraválasztások. Nem kerül a projektfájlba és nem része a dokumentumrevíziónak. |
| `MapEditorView` | Rétegek, térképkijelölés, ecset-előnézet és építményelhelyezés. A kész ecsetvonás jelenetparancsot indít. |
| `TuningEditorView`, `PresentationEditorView` | A Járművek, Számok és Hang és animáció oldal; a burkolatmátrix. |
| `SoilEditorView`, `SpeciesEditorView`, `BiomeEditorView`, `MissionEditorView` | A megfelelő típusok listája és űrlapja; a változtatásokat a jelenetparancsoknak adják át. |
| `TreeShapeEditorView` | Faalak- és színűrlapok, kijelölt fázis és beviteli mezők. Az előnézetet külön komponensre delegálja. |
| `TreeAppearancePreview` / `TreePreviewCamera` / Core `EditorPreviewBuild<T>` | Előnézeti felület és GPU-életciklus / kamera és beviteli gesztusok / soros, összevont háttérépítés és eredményátvétel. |
| `RuleWorkspaceView` | A **Szabályok** oldal összeállítása: a közös lista, a kijelölt szabály kártyája és az alkalmazási kérés továbbítása. |
| `RuleListView`, `RuleCardView` | Minden szabályfajta egyetlen listája / közös kártyája az Áttekintés, Gráf és Próba füllel. |
| `RuleBookView` | Az állapotot változtató szabályok kártyatartalma: áttekintés, hatásgráf, próba, beállítások és számítási szerkesztő. |
| `RuleObjectBrowserView`, `RuleOverviewView` | A **Kapcsolatok** oldal Objektumok / Mezők füle; navigáció parancsokon és visszahívásokon keresztül. |
| `RuleLibraryView` | Sablontár és az aktív kötések felülete. A sablonok tárolását, átnevezését, importját és törlését a Core végzi. |
| `RuleFieldPickerView`, `RuleCurveEditorView`, `RuleCardWidgets` | Újrahasználható beviteli és megjelenítési elemek. Saját gesztus-/megjelenítési állapotuk van, a munkadokumentumhoz nem férnek hozzá. |
| `BehaviorEditorView`, `DynamicsEditorView` | Gráf-, vezérlő- és készletfelület; az adat a Core megfelelő szerkesztési állapotában marad, az előzmény a dokumentumé. |
| `CurrentRulesView` | A **Kapcsolatok** oldal Térkép fülének és a számlistának az összeállítása és a külső belépési pontok továbbítása. |
| Core `RuleCatalogSession` / Editor `RuleCatalogLayout` / `RuleCatalogNavigation` | Index, keresési gyorsítótár és dokumentumtuning-projekció / katalóguselrendezés / ablakonkénti kijelölés és navigáció. |
| `RuleCatalogSidebarView`, `RuleCatalogMapView`, `RuleCatalogInspectorView`, `RuleTuningView` | Oldalsáv, rendszertérkép, részletező panel és megosztott tuningmezők; külön példányok, a szülőnézetre mutató referencia nélkül. |
| `VehicleGeometryView` | Tengelyelrendezés, modellkötés, geometriai fogantyúk és járműpálya-próba. A változtatások ugyanazokat a tuningparancsokat használják. |
| `TrialEditorView` / Core `TrialService` | Próbabeállítások és eredményrajzolás / megszakítható CPU-próba, forrásrevízió- és térképméret-ellenőrzés. |

Az oldalak szűk kontextust kapnak (`EditorPageContext`, `RuleWorkspaceContext`, `RuleBookContext`,
`RuleObjectBrowserContext`, `RuleLibraryContext`, `VehicleGeometryContext`), a fő nézetre és az
`EditorDocument` példányra mutató hivatkozás nélkül. A világoldalak `EditorSceneCommands`, a szabályoldalak
`RuleBookEditor`, a sablontár `EditorAuthoringCommands` szolgáltatást kap. A listák csak olvashatók, az
elemeket a parancsok `Edit` művelete módosítja. A `Capture()` független másolatot ad, ennek átírása nem
változtatja meg a dokumentumot.

Ami több oldalon látszik, egy helyen készül:

| Tulajdonos (Core, ha más nincs jelezve) | Felelősség |
| --- | --- |
| `RuleIndex` | A **Szabályok** oldal közös listája: fajta, téma, bekapcsolt és módosított állapot. |
| `RuleUsage`, `RuleFieldAnalysis` | Ki írja és ki olvassa az egyes mezőket; a dokumentum verziójáig újra felhasználható. |
| `RuleNumbers`, `RuleDefaults` | Egy szabály számai / eltérés a szállított projekttől és visszaállítás. |
| `RuleFieldCatalog` | Mezőnevek, egységek, tartományok és mondatok a kódból felderített sémából. |
| `EditorSearch` | A **Keresés mindenben…** találatai. |
| `PreviewSync` | Mit kell még a tesztvilágnak átvennie a dokumentumból. |
| `EditorFields`, `NumberPlaces` (Editor) | Az egyetlen számbeviteli mező / melyik szám melyik oldalon szerkeszthető. |

## Szerkesztés és előzmények

Az `EditorSceneCommands` a pályaszerkesztés, a `RuleBookEditor` és a
`RuleInfluenceEditor` a szabályok, az `EditorAuthoringCommands` a sablontár
módosításainak belépési pontja. A gráf- és vezérlőparancsokat a
`BehaviorGraphEditor` / `BehaviorControllerEditor`, a készleteket és áramlásokat
a `DynamicsEditorState` kezeli. A nézetek nem indítanak saját, párhuzamos
előzménylistát.

Egy önálló jelenet- vagy szabályparancs saját tranzakciót zár le. Nyitott
szerkesztési gesztus esetén ugyanahhoz a tranzakcióhoz csatlakozik. Az egérhúzás
vagy aktív beviteli mező több képkockás szerkesztése így egy visszavonási lépés.
Mentés, oldalváltás és előzménynavigáció előtt a folyamatban lévő gesztus lezárul.
A kijelölés és a változatlan tranzakció megtartja a redo ágat. Az Undo a még
függő változtatást is rögzíti, ezért az Redo-val visszahozható.

A parancsok ellenőrzik a célobjektum tulajdonjogát: megnyitás vagy Undo előtti,
már lecserélt objektumhivatkozás nem írhat az új dokumentumba. Sikertelen,
részben végrehajtott tranzakció a kezdő pillanatképet állítja vissza.
A piszkozat köztes, javítandó állapotot is tartalmazhat; az alkalmazás és a mentés
ellenőrzése külön lépés, így a szerkesztés nem írja felül csendben a hibás kötést.

Az általános `EditorHistoryService<T>` adja a korlátos előzményt és a tranzakciós
életciklust. A dokumentumelőzmény a pályát, tuningot, szabálykönyvet,
viselkedéseket, dinamikát és a sablontárat fogja össze; más előzmény nincs. A gráf-,
munkaciklus-, áramlás- és sablonparancsok ennek névvel ellátott lépései, hiba esetén
visszagördülnek. Az áramlás egyenletszerkesztője az áramlás tényleges gráfjához
kötődik, és egy húzás egy lépés marad.

## Revíziók, alkalmazás és fájlműveletek

Az `EditorDocument.Capture()` független másolat; olvasás közben nem módosítja
a munkapéldányt. A teljes dokumentumrevízió az `Authoring` adatokat is tartalmazza.
Ez különbözik a futásidejű `ContentRevision()` azonosítótól. A jelenet mentettségét
a teljes, normalizált dokumentummal hasonlítjuk össze.

A `ProjectWorkflow` birtokolja az aktív fájlútvonalakat, mentési/közzétételi
szándékot és fordítási feladatot. A `ProjectPersistence` őrzi a fájlrevíziókat,
végzi az atomikus, archivált írást és a háttérben ellenőrzött jelenetmentést.
A háttérmunka indításkor készített másolattal dolgozik. Sikeres mentéskor a
mentett másolat revíziója lesz elmentettnek jelölve; egy közben folytatott
szerkesztés mentetlen marad. Sikertelen „mentés másként” nem cseréli le az aktív
útvonalat. Külső fájlváltoztatás ütközésként jelenik meg.

A grafikus host és a parancssor ugyanazt a `SimulationProjectWorkflowRuntime`
megvalósítást használja. A grafikus host a `GameWorld` példányt annak
`SimulationWorld` alaptípusán keresztül adja át; a Core a megjelenítési adaptert
nem ismeri. A `--publish-project`
ugyanazt a `ProjectWorkflow.Publish` folyamatot hívja meg, elvárt fájlrevízióval.
A CLI megőrzi a korábbi viselkedését: ellenőrzi a fordítást, és nem hoz létre
külön jelenetfájlt. A szerkesztői próba saját másolatából hagyja ki az algoritmus-
hivatkozást; az eredeti dokumentum és mentés megtartja azt.

A host a rejtett ablak mellett is pollolja az eredményeket. Leállításkor lezárja
a szerkesztést, megszakítja az át nem vett fordítást, befejezi az elfogadott
jelenetmentést és szükség esetén helyreállítási munkapéldányt ír.

## Bővítési szabály és ellenőrzés

Új szerkeszthető tulajdonságnál a modell a `Rules` projektben marad, a
tulajdonjog- és előzménykezelő parancs a Core-ba kerül, a beviteli mező pedig a
saját oldalnézetébe. Az editor és a motor
összhangját a `--check-editor-coverage` ellenőrzi. Új kijelölést vagy szűrőt az `EditorUiState` megfelelő
alcsoportjába kell tenni. Új háttérműveletnek induláskor saját másolatot kell
kapnia, és az eredményét a hostszálon kell átvenni.

Az `EditorCoreArchitectureTests` a Core tranzitív függőségeit és a kontextusokat
ellenőrzi. Az `EditorSceneCommandsTests`, a szabálykönyv-/hatás-/előzménytesztek
a tulajdonjogot, tranzakciókat, Undo/Redo-t és UI-állapot elkülönítését fedik le.
A `ProjectWorkflowTests` és `EditorMaintenanceTests` az aszinkron műveleteket,
hibakezelést és revíziókat vizsgálja. A natív próbák tényleges ImGui-bevitellel
ellenőrzik a gráfokat, görbéket, járműfogantyúkat és az ablak életciklusát.

```powershell
dotnet build ForesTycoon.sln -c Release
dotnet test ForesTycoon.Tests -c Release --no-build --filter "FullyQualifiedName~Editor"
dotnet run --project ForesTycoon.Diagnostics -c Release -- --editor --smoke-test
dotnet run --project ForesTycoon.Diagnostics -c Release -- --editor --window-lifecycle-smoke-test
```

A natív próbák képei az `artifacts/rule-editor` könyvtárba kerülnek, Git nélkül.

A szerkesztés közbeni számítási költség mérése: [Editor teljesítménymérés](editor-maintenance-performance.md).
