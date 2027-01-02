# Engine architecture

> A modulhatárokat az [architecture.md](architecture.md) írja le. A világállapot, logisztika, gazdaság és mentés a `ForesTycoon.Simulation` modulban él (`SimulationWorld`); a játék `GameWorld` osztálya a megjelenítési adapter. Az erdő/víz/időjárás a `ForesTycoon.Ecology` szerelvényben van.

The engine is organized around one rule: simulation state is deterministic and independent from the window and renderer.

## Stabilitási javítások (2026-10-31)

- A teherautó fizikai paraméterei minden logikai tick járműfázisának elején, a flotta léptetése előtt kapnak új mintát.
  A v19 mentés a legutóbb használt fizikai specifikációt is tárolja és ellenőrzi; betöltés és világpublikálás nem
  értékeli át ezt a mintát. A következő tick mindkét világon azonos módon mintavételez. A futtatóverzió
  `forestycoon-simulation/2026-10-31.1`. A korábbi futtatók teljes, cél-ticknél készült állapotmentése importálható;
  a megváltozott szemantikával történeti naplóvéget nem játszunk újra. Régi mentésben a nem tárolt fizikai mintát
  az importált világ aktuális paramétereiből állítjuk elő.
- A `tree` és `truck` saját szabálymezői stabil egyedazonosítóhoz tartoznak. Ritka tárolójuk csak a kezdeti értéktől
  eltérő értékeket őrzi; tagságváltozáskor folytatható bejárás eltávolítja a megszűnt egyedeket. A fáknál nincs a
  legnagyobb valaha kiosztott azonosítóval méretezett mezőtömb. A korábbi tömbös mezők betöltéskor, a flotta első
  változása előtt alakulnak át. A növekedési rátafrissítéshez kötött fa-nézetet ez az előkészítés nem cserélheti le.
- Hibás parancs után az interaktív világcsere közvetlenül elindulhat: nem vár a hibás munkával elérhetetlen határra.
  Az új világ továbbra is izolált jelölt; csak sikeres elkészüléskor veszi át a régi helyét. Megszakítás vagy hiba
  után a régi, hibás világ nem válik automatikusan futtathatóvá. A hibás állapotra váró mentési kérések elmaradnak.
- Malom és telephely nem fedhet sarangot, üres sarangot sem; a megjelenítési előnézet ugyanezt a foglaltságot jelzi.
- A járművek flotta-tulajdonosa közvetlen kapcsolat, a fizikai járművek azonosító szerinti keresése indexelt.
  Mentésbetöltéskor a kapcsolatok szeletelve épülnek újra; ugyanazt a fizikai járművet két teherautó nem foglalhatja le.
- A felület útvonal- és célpont-előnézetei közös, képkockánként 64 egységes munkakeretet kapnak. Legfeljebb 256
  lekérdezés marad az LRU gyorsítótárban. Pálya-, hálózat-, szabály- és sarangváltozás érvénytelenít; a dinamikus
  döntések kész eredménye legfeljebb 30 képkockáig használható újra. A már elkezdett keresést ez az időkorlát nem
  indítja újra minden tickben. A már nem kért keresést a következő előnézeti munkakeret eldobja. Pályacsere és félkész
  parancscsomag alatt az előnézet vár; a szimuláció szeletei között csak olvas, így folyamatos gyorsításkor sem éhezik ki.
  A hálózat módosítása érvényteleníti a keresést; a parancs a tényleges állapotot továbbra is önállóan ellenőrzi.
- Az erdészeti HUD a `PublishedRemaining` kész összesítését olvassa. Az összesítés a tick/parancs részeként, szeletelve
  készül; a számláló olvasása nem járja be a kitermelési területeket vagy a flottát. Betöltéskor is újrapublikálódik.

Regressziós ellenőrzések: `EngineFoundationTests`, `FoundationPersistenceTests`, `SlicedPreviewCacheTests`,
`OrderPreviewWorkTests`. A `--orders-rule-benchmark` a 128×128 és 256×256 pályán a gyorsítótárazott előnézet
64 egységes szeleteit és a szinkron referenciaútvonallal való egyezést is méri.

## Egyenletes szimulációs munkavégzés (2026-10-16)

Motoralapelv: minden növekvő szimulációs munka folytatható, determinisztikusan
szétosztott végrehajtást kapjon. Ez a gráfszabályokra, natív motorprimitívekre,
erdőhónapra, környezetre, logisztikára és útkeresésre egyaránt vonatkozik.
Az időérzékeny, korlátos mozgáslépés továbbra is minden fix tickben futhat.
Az előkészítés és publikálás sem rejthet korlátlan teljesvilág-ciklust; lejáró
határidő vagy projektcsere nem indokol korlátlan „fejezd be most” végrehajtást.

A szeletek determinisztikus munkaegységeken alapuljanak, menthető folyamatállapottal,
stabil objektumazonosítókkal és megőrzött függőségi sorrenddel. A milliszekundumos
profilozás ellenőrzésre szolgál; nem teheti gépsebességtől függővé a visszajátszást.
A szétosztás nem dobhat el szimulációs időt és nem változtathatja meg észrevétlenül
a szabály jelentését vagy a fizika időlépését.

A folyamatos szimuláció ezt most `SimulationWorld.ContinueUpdate` munkafolyamatként
valósítja meg: globális dinamika, ökológia, logisztika, szabálykönyv, vadak és
regisztrált rendszerek. A raszterek, havi erdőmunka, objektumlista-előkészítés,
egyedhatások, flotta, automatikus útkeresés és útvonalgeometria külön
felfüggesztési pontokat kaptak. Egy részlet legfeljebb 64 munkaegység; a host
képkockánként több részletet futtathat az időkeretében.

A logikai tick csak az egész munkafolyamat végén lép tovább. Közben más
szimulációs rendszer és világmódosító parancs nem előzheti meg a függő munkát;
így a fa- és tönktömbök indexei nem tolódhatnak el egy másik tick miatt.
Nincs „nem stabil objektum: fusson egészben” kivétel és esedékességhez vagy
projektcseréhez kötött korlátlan befejezés. A renderelés közben olvashatja a
világot, de nem módosíthatja. A gráfos előnézet a függő tick alatt várakozik.

A mentési kérés (`AtTickBoundary`) a következő kész ticknél készít pillanatképet;
nem próbál C# iteratorállapotot menteni és nem fejezi be azonnal a számítást.
A tick alatt érkező parancs a következő tick sorszámát kapja. A szabálycsere
utáni függő erdőráta-frissítést külön checkpointmező őrzi. A direkt `Save` és
`CaptureCheckpoint` a félkész tick pillanatképezését visszautasítja; az interaktív
mentési felületek a lépéshatárra ütemeznek.

`FixedStepClock.AdvanceWork` megőrzi az időhátralékot, és szüneteltetéskor is
befejezheti a már megkezdett tick munkaszeleteit. A különböző gépsebesség csak
a képkockák közti elosztást változtatja; a műveletek sorrendjét és a fix időlépést
nem. A szinkron `Update`/`SimulationWork.Complete` adapterek a fej nélküli
teszteléshez, visszajátszáshoz és CLI-eszközökhöz maradtak meg;
a játék és az Editor szimulációs gombjai a folytatható hostot használják.

Minden `IWorldSystem` kötelezően megvalósítja az `UpdateWork` metódust;
nincs automatikus, egész `Update`-et egy munkának tekintő alapadapter. A
faanyagkönyvelés O(1), az effektkészlet elemenként szüneteltethető.
A pályagenerálás és a nagy szerkesztések külön folytatható munkafolyamatot
kaptak. A részleteket a következő szakasz írja le; a fájlkiírás és a teljes
rajzolási képkocka továbbra sem kap ettől kemény valós idejű garanciát.

### A szeletelés ellenőrzött határa

A `SimulationWork.MoveNext` a tick, a szabályfuttatás, a parancscsomag és a
pályagenerálás munkaszeletének belsejében tiltja a `SimulationWork.Complete`
szinkron adapterét. Az `Update`, `ExecutePendingCommands`, `Regenerate`,
`StartScenario` és `RuleEngine.Run` adapterei is ellenőrzik ezt a határt.
A guard kivétel után is visszaáll; az izolált háttérmunka külön szálon fut.
Ez a védelem a szinkron adapterek véletlen visszahívását fogja meg; nem bizonyítja
önmagában minden `MoveNext` belső ciklusának vagy memóriafoglalásának időkorlátját.
Ezt kódvizsgálat és p95/p99/max mérés egészíti ki.

Az algoritmusfuttató-csere megvárja, hogy a host szeletekben végrehajtsa a
még el nem kezdett parancsokat is; a fájlfigyelő nem üríti ki a sort.
Az algoritmusváltás teljes, függő parancs nélküli checkpointot kap. A régebbi editor-mentési gomb is
`AtTickBoundary`-ra ütemez. A mentésbe a még el nem kezdett parancsok is bekerülnek.
Az összehasonlító próba megvárja a tesztvilág műveletének végét; nem zárja azt
korlátlanul a renderhívásból. A futtatócsere utáni induló projektparancsok a
betöltőképernyő 4 ms-os munkakeretében haladnak.

A fájlok sorosítása, tömörítése, IO-ja és a közvetlen, teljes mentésbetöltés
külön költség: ezekre ez a munkaszeletelési védelem nem ad valós idejű garanciát.
A mentési konzisztencia és a parancsok sorrendje ettől függetlenül kötelező.
A fix 16×16-os induló bootstrap korlátos; a kért pályamérettel növő rész a
folytatható generálási munkában fut.

### Pályagenerálás és nagy szerkesztések

A játék és az Editor `RequestRegenerate` / `RequestScenario` kérést ad;
a `ContinueCommands` ugyanabból a 4 ms-os képkockakeretből folytatja az
előtérben végzett munkát, mint a szimulációt. Szüneteltetett világban is halad.
A generálás nem futtat szimulációs tickeket: egy külön jelölt világon dolgozik,
és csak elkészült állapotot publikál. A régi világ addig látható marad.

A rács/topológia, zajminták, folyóakkumuláció, magasságkaszkád,
hidrológiai BFS/Dijkstra, talaj, erdőegyedek és kezdeti ráták kis egységekben
épülnek fel. A magasságtervező újrahasználja a saját munkatárait, a topológia
lapos tömböket használ a cellánkénti átmeneti listák helyett. A rögzített
kiindulójelenet visszaállítása is folytatható. A jelenet beolvasása,
szabályfordítás és a fa tisztán CPU-s geometria-előállítása izolált
háttérmunkán történik; az élő világot és a GL-t csak a tulajdonos szál kezeli.
A fajparaméterek háttérmunkánként külön kontextust kapnak. A lombkorona egyetlen
cellájának lekérdezése nem frissíthet teljes rasztert és nem módosít
szimulációs gyorsítótárat; a teljes publikálás explicit munkafázis.

A nagy ecset, magasságfestés, út/útjavítás/nyom, területi és egyedi ültetés,
kitermelési kijelölés és járműrendelés útkeresése folytatható.
A parancs a sor elején marad a teljes befejezéséig. Új parancs és tick nem
előzheti meg; a napló egyetlen felhasználói műveletet tárol, nem szeleteket.
A közben érkező bemenet megmarad. Generáláskor az új bemenet a publikált
világra kerül, megszakításkor a régi világ parancssorában marad.

A mentési határ most a teljes tick **és a teljes megkezdett parancscsomag /
pályapublikálás** határa. Az `AtTickBoundary` ide ütemez; közvetlen félkész
checkpoint továbbra sem engedélyezett. A mentés nem üríti ki korlátlanul a
munkasort. A még el nem kezdett bemenetet a checkpoint külön megőrzi.
A `.2026-10-16.2` futtató a `.2026-10-16.1` teljes célállapotát is importálja,
régi történeti naplóvéget azonban nem értelmez át az új futtatóval.

A GPU-geometria és az anyagtextúrák előkészítése, a környezeti színraszter
frissítése és a lecserélt pálya gyorsítótárainak
felszabadítása is részletekben halad. Útépítés nem indíthat teljes
szinkron erdő-újraépítést a rajzolásból: az elavult, útra lógó részlet
ideiglenesen rejtett, amíg a cseréje elkészül. A szinkron erdőépítési kapcsoló
csak explicit diagnosztikai/fixture célra maradt meg, az első játék-képkocka
sem kapcsolja be.

A kezdeti korlátokat és a még beégetett játékszabályokat az
[audit](rule-runtime-audit.md) sorolja fel.

The current raster/ecosystem plan and local terrain-edit semantics are documented in
[ecosystem-simulation-design.md](ecosystem-simulation-design.md). Terrain edits preserve unmodified
trees and environmental water stores; terrain/grid resource caches use per-chunk surface revisions.

## Runtime flow

1. The cross-platform OpenTK `GameWindow` host collects platform input.
2. `WorldInteractionController` converts editing gestures into world commands.
3. `WorldCommandQueue` applies a stable command batch at the frame boundary.
4. `SimulationFrameRunner` and `FixedStepClock` advance `GameWorld` at deterministic 30 Hz ticks.
5. `WorldSystemCollection` updates registered simulation systems in stable order.
6. `RenderPipeline` draws the current state and uses interpolation between fixed ticks.

This separation keeps input responsive, makes commands replayable, and lets simulation tests run without an OpenGL context.

## Responsibility boundaries

| Area | Owns | Must not own |
| --- | --- | --- |
| `App` | OS window, GL context, raw input and UI composition | forestry/economy rules |
| `Camera` | isometric camera state, easing, zoom and tilt | OS input types, simulation mutation |
| `Interaction` | tool state and conversion of gestures to commands | WinForms/OpenTK event types, rendering |
| `Simulation` | game time, world lifetime, commands, ordered systems and forest state | GL calls, UI widgets |
| `Animation` | allocation-free time sampling and playback modes | entity-specific visuals |
| `Terrain` / `Roads` | authoritative map topology and construction rules | window lifecycle |
| `Rendering` | render passes, GPU resources, visual interpolation | authoritative simulation mutation |
| `Diagnostics` | frame/tick/GC/draw-call measurements | gameplay decisions |

`ForestSystem` is the first gameplay simulation system: it owns per-tile species, age, biomass and health, while `Terrain` only provides habitat data through `IForestHabitat`. Future harvesting, depots, industries and economy should follow the same boundary and implement `IWorldSystem`. Player actions should enter through immutable `IWorldCommand` implementations.

## Forestry simulation

- Forest state is stored in contiguous arrays indexed by tile ID; no entities or temporary collections are allocated per tick.
- Growth runs in deterministic monthly steps. A normal world uses 1200 simulation seconds per forest year; isolated diagnostics may use the faster 30-second tempo.
- Spruce, birch, oak and beech have distinct maturity ages, biomass limits, growth rates, site preferences, shade tolerance and timber value.
- Terrain moisture, elevation, standing water, rivers and roads determine habitat availability.
- Mature, healthy neighbouring stands can seed empty suitable tiles naturally.
- The renderer reads immutable stand snapshots and scales/colours trees without owning forest rules.
- Save replay reconstructs the same forest because initialization and monthly random decisions are seed/tick based.
- Planting and harvesting enter through replayable world commands. Harvesting converts stand biomass into `TimberCargoSystem` inventory without coupling forestry to vehicles.
- Trucks load timber at the first route endpoint, unload it at the other endpoint and visually expose their fill level. Removing a broken route returns onboard cargo to the stockpile, preserving resources.

## Performance policy

- Simulation uses fixed ticks and never scales gameplay by render FPS.
- Recurring work uses bounded resumable units. Prefer indexed/reused collections; iterator state allocations are measured rather than assumed to be free.
- Terrain topology caches expose `ReadOnlySpan<T>` or caller-provided `Span<T>` buffers.
- Rendering may interpolate but must not mutate authoritative state.
- Large map work should be chunk-dirty and incremental; avoid full terrain/hydrology rebuilds for local edits.
- Add measurements before optimization: frame CPU time, simulation tick time, visible chunks, draw calls, uploaded bytes and GC allocations/frame.
- CPU-heavy background jobs run as `Task.Run` work that the sliced simulation polls through `SimulationWork.TaskPending`/`Wait`; results are applied by the polling work unit, never from the worker thread.
- Saves serialize versioned DTOs and a tick-stamped command journal, never runtime objects.

## Forest GPU cache and LOD (2026-09-13)

Forest wood and crowns now live in persistent triangle VBOs per visible terrain chunk. Stable frames only submit cached draw calls; they do not regenerate stems, expand primitives or upload forest vertices. CPU scratch lists are reused during rebuilds. Each visited chunk retains one LOD, released with its terrain.

`ForestSystem.Revision` signals potentially changed state. On a new revision, each visible chunk compares compact visual snapshots (species plus maturity, stocking, health and neighbour pressure rounded to 1/32). A changed visual snapshot, a terrain Props dirty flag, or a LOD transition rebuilds that chunk. Neighbour pressure is included so harvesting across a chunk boundary also updates the edge canopy. Previously invisible chunks validate their state on re-entry. Simulation/save precision is unchanged.

LOD uses framebuffer pixels per world unit with hysteresis:

- Near: enter at 9, leave below 7; full existing detail for sufficiently large stems and undergrowth.
- Medium: enter from far at 3.5, leave below 2.5; no branches, secondary lobes or undergrowth.
- Far: simplified crowns without wood. Stem positions are retained across LODs to preserve canopy coverage.

The diagnostics panel reports `Forest rebuild/frame`. Expected value on a stable view is zero. A cold view or LOD switch still rebuilds its visible chunks synchronously; time-budgeted uploads and GPU instancing remain possible follow-ups. Far LOD currently preserves per-stem crowns rather than replacing an entire stand with one canopy mesh.

Validation:

```sh
dotnet test ForesTycoon.sln
dotnet run --project ForesTycoon.Diagnostics -- --forest-smoke-test
dotnet run --project ForesTycoon/ForesTycoon.csproj -- --smoke-test
```

The dedicated forest smoke test creates a hidden OpenGL window and checks stable-frame reuse, LOD transitions, plant/harvest invalidation, terrain edits, clear, and GL errors. On its deterministic 33-node test map: near 173,808; medium 77,952; far 30,300 submitted forest vertices (82.6% fewer at far than near). These are geometry counts, not an FPS benchmark.

## Individual-tree rendering and transactional loading (2026-10-04)

The individual-tree renderer retains a mesh per chunk and LOD. Monthly physical dimensions, growth rates and health are separate per-tree GPU data. Only topology, terrain, model style or visual life-stage changes replace mesh geometry. Natural changes are built cooperatively from copied tree state while the last complete mesh remains visible; user edits invalidate immediately.

`GameWorld.Load` validates the command journal and terrain settings before constructing a candidate world. Replay runs in that candidate. The active runtime is exchanged only after successful replay, preserving current graphics preferences and rebinding the vehicle route factory to the adopted terrain. Failed validation or replay leaves the live world and its pending commands intact. Quicksave writes and flushes a sibling temporary file before replacing the existing save.

## Coupled environment and individual growth (2026-10-04)

`ForestEnvironmentCoordinator` now owns the explicit order of water intervals, forest months and environmental accumulator resets. `WeatherSystem` owns seeded atmospheric events, while `EnvironmentSystem` owns conserved water stores and `SoilProperties` separates soil capacity/fertility from current moisture. Living leaf area determines demand; actual root uptake is limited by available water and supplies the same growth/stress model that reads weather-derived radiation. Harvesting immediately releases neighbouring light and transfers intercepted water to the ground without losing it.

Replay save version is now 4. Earlier versions are rejected because the changed growth rules cannot reproduce their original world from the journal. Details, equations, tests, measured water-step costs and remaining model limits: [environment and forest coupling](environment-forest-coupling.md).

`ForestMonthlyPreparation` now computes next-month geometric competition in deterministic batches across environmental steps. It owns separate reusable snapshot/result buffers and publishes no partial tree state. Water and radiation are applied only when the actual month closes. Known local edits enqueue deduplicated snapshot and observer-resource repairs; global or untracked revision changes restart preparation. A missing result uses the synchronous calculation. The completed competition snapshot transfers to forestry through a buffer exchange, preserving seedling evaluation order.

The same preparation also owns projected boundary dimensions, volume increments, geometry-only growth-curve terms and pre-update stand totals. `ForestGrowthShape.Apply` preserves the original arithmetic order; final environmental response, health changes and annual increment accounting still occur at the month boundary. Optional `ForestMonthProfile` diagnostics separate monthly phases. The simulation benchmark now includes coupled 30 Hz weather/water/forestry measurements against the synchronous reference, in addition to isolated forest timings.

## OpenGL-first rendering and replaceable backend boundaries (2026-10-08)

The runtime animation implementation now lives in `AnimatedGlbModel.Animation.cs`, apart from GLB parsing.
`AnimationPath` and `AnimationInterpolation` replace numeric path IDs and runtime string comparisons.
Sampling remains CPU-only, binary-searches sorted keyframes, uses shortest-arc quaternion interpolation
and interval-scaled cubic Hermite tangents, and reuses pose arrays. Crossfade endpoints evaluate one clip.
The loader owns format validation; the pose owns sampling and hierarchy transforms; the renderer owns
GPU resources, materials and submissions. Keep these responsibilities when adding animation features.

Names should expose meaning and units: use enum values for closed choices, `Seconds`/`Years`/`WorldWidth`
for quantities where ambiguity affects correctness, and verb names for state-changing operations.
`RenderStateScope.ThinLines()` explicitly requests the supported one-pixel lines; the former width
argument was ignored. Optional GL state is captured only when a scope changes it, and nested polygon
offsets restore their actual parent values. Consecutive wildlife and mill instances share a state scope.

**OpenGL remains the primary and default backend.** Production native graphics operations and
GLSL now live exclusively inside `OpenGl/` implementation directories. CPU animation, geometry
emitters, terrain/forest ownership, scene pass orchestration and UI input use backend contracts.
Diagnostic programs intentionally retain native operations to verify the OpenGL implementation.

| Responsibility | Boundary | OpenGL implementation |
| --- | --- | --- |
| Geometry resources, frame operations and primitive submission | `IGraphicsBackend`, `IGeometryBufferBackend`, `RenderStateScope` | `ForesTycoon.Rendering/OpenGl/` |
| Forest instance growth/state uploads | `IForestStateBuffer`, geometry resource contract | `OpenGlForestStateBuffer`, `OpenGlVertexBuffer` |
| Imported/animated models and batching | `IModelRenderBackend`, `IModelRenderBatch`, `ModelRenderFrame` | `ForesTycoon.Models/OpenGl/` |
| Clouds and precipitation | effect backend contracts/factory | `ForesTycoon.Effects/OpenGl/` |
| Surface materials and shadow passes | `ISurfaceRenderBackend` | game `OpenGlSurfaceVisualRenderer` |
| Forest materials, fog and lightning | `IForestMaterialBackend`, `IForestWeatherBackend` | game `OpenGlForestMaterial`, `OpenGlForestWeatherRenderer` |
| Diorama render targets and composition | `IPostProcessBackend` | `OpenGlPostProcess` |
| ImGui font upload and draw data | `IUiRenderBackend` | `OpenGlImGuiRenderer` |
| Graphics window settings, context activation and presentation | `IRenderWindowPlatform` | `OpenGlWindowPlatform` |

`Program` selects `RenderBackendSelection.UseOpenGl()` before constructing windows or render resources.
An alternative backend supplies one coherent `RenderBackendBundle` and installs it with `Configure`.
This changes core resources, model creation, effects, scene/UI factories and the window platform together.
Configuration is rejected after initialization or first resource acquisition, before any other factory
changes. This is a startup choice. Dispose render resources while their backend/context is alive,
then dispose `RenderDevice`; only after shutdown can another bundle be installed. Resource acquisition
also locks selection before shader initialization, and disposal releases that lock.

The contracts group resource and pass ownership rather than translating every native function.
`VertexBuffer`, `DioramaPostProcess`, material/effect facades and `ImGuiController` delegate to owned
implementations. No native buffer/texture identifiers or graphics enums cross their boundaries.
ImGui texture IDs are opaque tokens interpreted by the UI backend. Renderer capability flags also
belong to that implementation. The controller owns and releases its ImGui context and pinned font ranges.
Shader compilation/linking and uniform lookup are consolidated in the OpenGL `GlProgram` helper.

`AnimatedGlbModel` and `Pose` remain CPU data/sampling. `ModelDrawOrder` prepares reusable ordering,
and `AnimatedModelRenderer` submits explicit frame values and borrowed spans to its backend.
`DynamicPrimitiveBatch` expands quads/line loops on the CPU and submits packed coloured vertices.
Borrowed spans must be consumed or copied before the backend call returns. `RenderTransformState`
keeps camera/model state in Engine, independently of native contexts.

A replacement must preserve or adapt the existing CPU transform conventions, winding, clip-space depth,
texture orientation, colour space and shadow-depth comparisons. Framebuffer readback is packed RGBA8
with rows starting at the bottom left. Forest growth/state layout and static/paged upload completion
must preserve publication semantics. Model, surface and geometry implementations in a bundle must
share compatible shadow/material resources; OpenGL currently shares its shadow texture binding.

The host still uses OpenTK's window/event toolkit. Graphics settings and context/presentation policy
are isolated in the window platform, but a Metal implementation must provide an appropriate native
surface and presentation path, potentially adapting the host bridge. GLSL programs also need equivalent
Metal shaders and pipeline state. **No Metal backend is implemented or hardware-validated.**

Architecture tests prevent native graphics imports, calls, shaders and enums outside production backend
directories. Headless tests exercise primitive/frame/resource submission, startup selection and rejected
live reconfiguration, plus the UI controller through injected implementations. Native smoke tests cover
forest upload/growth, materials, shadows, weather, animated wildlife, UI glyphs and the complete window.

For another backend, first validate an asymmetric mesh, animation, mask/blend materials and shadows,
then terrain/forest state, effects, composition and UI. Require native resize/disposal checks, image
regressions and completed-frame benchmarks on each enabled platform. The next performance priorities
remain bounded forest LOD residency and correct chunk-local terrain invalidation, with explicit dependency
tracking and continuity guarantees.

## Hónaphatári számítás gyorsítása, 2026-10-16

A `--month-work-benchmark` a tényleges GameWorldöt méri, a havi egészség-,
stressz-, elhalás- és növekedési gráfokkal. A korábbi külön erdő-fixture ezek
nélkül nem jelzi a játék teljes havi költségét. A profil 310 fix ticken,
esővel, 120 s/erdőév mellett, egy hónaphatárt fog át. A havi profilozás és
szabályonkénti időmérés be van kapcsolva; ezért a számok a diagnosztikai
ráfordítást is tartalmazzák.

A 128×128-as pályán a változás előtt a havi növekedés/életciklus 550,216 ms,
az újulat és az egészségváltozás utáni erőforrás-frissítés 1974,525 ms volt.
A domináns rész a szomszédos fapárok újbóli gráfos kiértékelése.

### Megvalósítás és szemantikai határ

- A `GraphZeroGate` az aktuális gráf **feltételes, nulla egyéb ágából** képez
  konzervatív tartományvizsgálatot. Nem ismer fafajt, koronahatótávot vagy
  beégetett árnyékolási képletet. Csak akkor hagy ki egy szomszédcsoportot,
  ha mindkét párhatásról bizonyított, hogy minden tagjára nulla.
- A csempe pillanatképe a tényleges minták befoglaló pozícióit és méret-/egészség-
  tartományait is tárolja gyorsítótárként. Az összegek és szorzatok tartományai
  kifelé kerekítettek; a távolságkorlát ugyanazt a float aritmetikát követi,
  mint a párvizsgálat, szintén konzervatív kerekítéssel.
- Nem támogatott feltétel, ismeretlen bemenet, nem véges köztes tartomány vagy
  túlcsordulás esetén az eredeti teljes gráf fut. A nem kiválasztott ág hibáját
  továbbra sem értékeljük ki. A két gráf azonos feltételét csak egyszer vizsgáljuk.
- Egy egyedi gráf továbbra is hathat távoli szomszédra. Nincs natív koronatávolság-
  levágás, és a megmaradó hozzájárulások összeadási sorrendje sem változott.
- A korlátok származtatott adatok: mentéskor nem kerülnek új checkpointmezőbe,
  betöltéskor a megőrzött mintákból, mintánként szeletelten újraépülnek.
- A RuleEngine szabályonként újrahasználja a bemeneti és sajátmező-referenciatömböt.
  Minden használt bemenetet és saját mezőt újraolvas az aktuális elemről;
  ezek a tömbök nem helyettesítik a mentendő állapotot. Egy motoron nem lehet
  egymásba ágyazott szabálylépést futtatni.
- Az átadási összesítő csak tényleges átadás után írja újra a nyilvános
  összesítőt. A pusztán növekedést végző szeletek ugyanazokat a vízadatokat
  nem másolják át újra. A részleges lépés minden megtörtént átadását
  a következő felfüggesztési ponton azonnal közzéteszi.
- Növekedési facsoportonként az eltérő időzítésű szabályok nem fogyasztanak
  külön munkaszeletet. Az egyszerű metaadat-bejárást a szabálykönyv 256 tételes
  korlátja határolja; a tényleges elem- és fapármunka továbbra is szeletelt.
  A checkpoint szabályindexe az eredeti listában marad.

Nem változott a szabályok sorrendje, képlete, órája vagy a mentési formátum.
A teljes checkpoint SHA-256 lenyomata a régi és új végrehajtásban bitre azonos:

- 64×64: `75F17BD1B78F6378FB7EB81AB5E6055E7927495166D9F3AE90EFA87D70FB7EF4`
- 128×128: `A3E82249533AF4FAAEE694E44E6CAEFFC91BFD95B0A28CBD7831AE06558ED79A`

## Környezeti gráfok szeletelt futása – 2026-10-16

Az időjárás, helyi klíma, párologtató képesség, lomb-víz visszacsatolás,
hóhordás és járhatóság 31 tiszta projektgráfot használ. A lombok összegzése
fánként is szeletelt; a hófluxus előkészítése, vizsgálata és publikálása
csempénként folytatható. A félkész hópublikálás közbeni betöltés tesztelt:
a megszakított világ munkája eldobódik, a visszatöltött világ pontosan folytatódik.
A száraz és csapadékos események sorsolási streamje és a redukciós sorrend rögzített.

Az újramért 128²/65 086 fás alaptempós host p99 értéke 4,081 ms,
maximuma 13,048 ms; a csúcshátralék továbbra is 7,05 szimuláció-s.
A 64 egységes eső-/hószeletek p99 értéke 0,090/0,084 ms; a ritka maximum
6,031/3,516 ms. A teljes és szeletelt checkpoint mind a négy 64²/128²
eső-/hóesetben bitre azonos, nincs eldobott idő.
Ez a csomag a környezeti döntések szerkeszthetőségét zárja le; a hónaphatári
hátralékot nem szünteti meg. [Részletes protokoll és eredmények](environment-rules.md).

## Járművek és fenntartás: közös válaszprogram – 2026-10-16

Az 5/a csomag 17 tiszta projektgráfból számolja a járműfizika és a közös
fenntartás döntéseit. A fizikai integrátor, a készlet- és költségkönyvelés,
a visszaszámláló és a seedelt sorsolás marad motorfeladat. A járműadatok
cseréje közös `VehicleSystem`-referencián keresztül azonnali; az alkalmazás
nem másolja végig a specifikációt minden teherautóra. A visszatöltés a
meglévő szeletelt járműépítés közben köti vissza ezt a kapcsolatot.

A járműgráfok cseréje nem érvényteleníti az erdei ráta-előkészítést.
Az általános alapadatok nem tartanak globális módosítható kiértékelőpéldányt;
az alapértelmezett program szálankénti, az aktív projekt programja világonkénti.

10 000 fizikai járműnél a 64 egységes szeletek p99/max értéke 0,057/0,189 ms,
a teljes és szeletelt járműállapot bitre azonos. Az 1000-es eset ritka maximuma
3,083 ms; ezeket a méréseket nem általános időgaranciaként kezeljük.
A külön 128²-es erdővilág hostpróbájának p99/max értéke 4,080/12,913 ms,
csúcshátraléka 7,0667 szimuláció-s. A havi kapacitáskorlát megmaradt.
[Részletes protokoll, korlátok és ellenőrzések](vehicle-response-rules.md).

## Gépparaméterek publikálása – 2026-10-17

Az 5/b előkészítéseként a `ForestryLogistics.Tuning` alkalmazása már nem
járja végig a gépparkot. A telephelyen létrehozott és a mentésből visszaépített
gépek a tulajdonos logisztika közös, változtathatatlan `GameTuning` példányát
olvassák. A publikálás egy referenciacsere, a gépszámtól függetlenül. A
visszakötés a már meglévő, gépenként megszakítható visszaépítésben történik.
A különálló gép továbbra is saját paraméterpéldányt használhat.

A váltás nem indítja újra a megkezdett rakodási ciklust: annak időtartama,
megfogási/elengedési pontjai és a megfogott fa továbbra is a mentett állapot
részei. Az új ciklusidőt a következő ciklus kezdetén számolja ki; például
a kapacitás lekérdezése viszont azonnal az új paramétert adja. A regressziós
próba megfogott rönkkel ment, paramétert vált, visszatölt, majd összehasonlítja
a két folytatás teljes logisztikai checkpointját. Ez önmagában nem a rakodási
szabályok gráfos átvezetése; a malom, rakodás és gépi döntések 5/b munkája
még nyitott. Ehhez a változtatáshoz nem készült új időmérés, és nem módosul
a mentés formátuma vagy a szabályok matematikája.

## Gráfos logisztika – 2026-10-17

Az 5/b rakodási, gépi munkaválasztási, mozgási és malomdöntései 33 közös
projektgráfból futnak. A beszállítókeresés, útvonal-másolás és nagy sebességű
gépi mozgás is szeletelt; minden érintett csempe külön áthaladást kap. A natív
párhuzamos döntések és az erdőből közvetlen teherautóra kitermelő kerülőág
törölve. [Szerkesztés, motorhatár, mentés és mérések](logistics-rules.md).

## Motor és szerkeszthető játékszabály határa – 2026-10-17

A teljes szabályszerkeszthetőség nem a motor algoritmusainak gráfba másolását
jelenti. A gráf döntést vagy kért hatást ad; a motor végzi el az érvényes,
készletbiztos állapotváltoztatást, determinisztikus, szeletelt sorrendben.

| Terület | Motorfeladat | Szerkeszthető játékszabály |
| --- | --- | --- |
| Terepszerkesztés | Ecset/geometria, magasságmódosítás, érintett csempék és függő állapotok frissítése, munkaszeletek | Ha a játékmód igényli: engedélyezés, költség, jutalom vagy következmény |
| Pályagenerálás | Seedelt mintavétel, rácsbejárás, domborzati és vízhálózati algoritmus | A még átvezetendő eloszlási profilok és válaszfüggvények |
| Útvonal | Tényleges összeköttetés és járhatóság, keresőalgoritmus, útvonalbejárás | Már gráfos: szakasz engedélyezése és költsége |
| Munkára küldés | Létező sarang/cél, tényleges út, eltérő forrás és cél, teherautó biztonságos állapota | Most gráfos: a megbízás elfogadása a mért gép-, forrás- és céladatok alapján |
| Készletek és pénz | Tényleges átadás, megmaradás, kapacitás, egyszeri könyvelés | Mennyiségkérés, ráták; a költség- és bevételi döntések egy része még átvezetendő |
| Mentés és visszajátszás | Parancshatárok, logikai idő, rendezés, véletlenmagok, állapot és napló | A projekt gráfjai és adatai a mentés részei |

A szabályleltárban szereplő `forest.fell`, `road.build`, `road.repair` stb.
nyitott státusza a bennük maradt játékbeli feltételeket és gazdasági
összefüggéseket jelöli. Nem cél a fakészlet-levonás, az útfestés vagy a
terepgeometria algoritmusának felépíttetése a felhasználóval.
A geometriai terepszerkesztés (`terrain.edit`) ezért továbbra is motor,
nem hiányzó gráf. A generálási profilok külön, részleges tételek.

## Grafikus indulás: régi világ felszabadítása – 2026-10-17

A `WorldLoader.CreateStartWork` grafikus ágában a világ átvétele után a régi
terep `DisposeWork` bejárása lefutott, majd a jelölt világ `using` lezárása
ismét a szinkron `Terrain.Dispose` adaptert hívta. A szeletelt futás védelme
ezt helyesen elutasította, ezért a játék a betöltőképernyőn kivételt dobott.
A headless generálási tesztek és az editor közvetlen világ-létrehozása nem
járt ezen a grafikus erőforrás-felszabadítási útvonalon.

Most a teljes régi világ a közös `GameWorld.DisposeWork` útvonalon szabadul
fel, beágyazott, szeletelt tereptakarítással. A `disposed` jelölés csak a
felszabadítás befejezésekor áll be: a felszabadítás közbeni ablakbezárás sem
hagyja félbehagyva a régi világ takarítását. A külső szinkron `Dispose`
adapter megmarad, de a már lezárt világot nem fejezi be ismét.
A szinkron befejezés tiltása változatlan.

A világ létrehozása közben a betöltőképernyő mozgó aktivitásjelzőt és a
`GenerationStage` aktuális szakasznevét mutatja. Ebben a szakaszban nincs
megbízható összesített munkamennyiség, ezért nem állít százalékos készültséget.
A későbbi, mért geometria-előkészítés továbbra is a tényleges haladásból
rajzol százalékos sávot.

Az új `--startup-smoke-test` rejtett OpenGL ablakban a tényleges
`CreateStartWork(enableRendering: true)` belépési pontot és a szállított
nyitójelenetet használja. A javítás előtt ugyanazzal a kivétellel elbukott;
a javítás után a grafikus indulást és az átvétel utáni felszabadítás közbeni
bezárást is ellenőrzi. Két headless regresszió a generált és a rögzített
jelenet indulási állapotegyezését és szakaszjelentését vizsgálja.

## Nagypályás szabályfuttatás – 2026-10-17

A játék és az editor tesztvilága a közös `SimulationFrameRunner.Interactive`
ütemezést használja. Alapból 4 ms jut egy képkocka szimulációjára. Két fix
lépésnyi hátralék felett a keret fokozatosan, további 0,1 másodperc hátralék
alatt legfeljebb 12 ms-ra nő. Ez véges felzárkózási keret: nincs korlátlan
havi lezárás, tick-kihagyás vagy eldobott játékidő. A keret a host
ütemezését befolyásolja; a gráfok eredménye nem függ a mért futásidőtől.

Az ökológiai folyamatoknak kötelező szeletelt belépési pontjuk van.
A szinkron eszközök ugyanazt a munkafolyamatot fogyasztják el; megszűnt
a külön szinkron ökológiai ütemező és a metódusfelülírást vizsgáló választás.
A havi előkészítés rögzített munkasúlyokkal előre hozza az olcsó
pillanatképkészítést, és a hónap nagyobb részére osztja el a drágább
szomszédsági lekérdezéseket. A víz- és fényhatások a lezárt havi
integrálokból származnak.

A tiszta lekérdezések korlátos háttércsomagokban futhatnak, külön
munkapufferrel. Az eredmények és hibák az eredeti objektumsorrendben
kerülnek a világba. A saját csempét érintő áramlások előkészítője ugyanazt
az átadási műveletet és készletkorlátozást használja, mint a soros futás;
a csempék közötti áramlások sorrendje megmarad. A mentett kurzor csak
a már publikált sort számolja, a függő lekérdezéseket felszabadítás előtt
meg kell várni. A gyorsítótárak nem mentett játékállapotok.

A mérésnél külön jelölendő a szünet nélküli, virtuális képkockás stresszpróba
és a valóban 60 Hz-re ütemezett próba. Utóbbiban a háttérlekérdezések a
képkockák között is dolgozhatnak. Mindkét mérésnél jelenteni kell a
munkahátralékot is; a rövid munkaszeletek önmagukban nem bizonyítják,
hogy a szimuláció tartja a játékidőt.

## Occupancy, fleets and roads

### Construction occupancy and timber access

Terrain edits protect all affected corners, including neighbouring tiles, against roads, trails, buildings, stacks, living/dead trees, stumps, ground timber and current vehicle positions. Procedural starting-height definitions precede the initial forest; edits in captured scenes use the protected path. Planting rejects roads, trails, buildings, stacks, living trees, dead trees, ground timber and vehicles; existing stumps may remain during regeneration. Buildings require a clear entire footprint. Stack sites occupy free ground beside the network. Forwarder destinations reserve their stack site when the order is accepted.

Road construction is the explicit forest-clearing exception. Before mutation it finds a roadside stack or a legal adjacent landing. The stroke and any newly cleared landing transfer all standing, dead and previously felled timber into that stack without sale income. No landing means no construction or charge. Repeating an unchanged road stroke is free. Initial authored structures remain a free starting estate; game construction charges the selected surface price for changed road tiles. Explicit editor felling (`ForestFelling`) leaves timber in the forest tile's depot for normal extraction; `ForestPaint` with an empty species remains a bare-land starting definition.

Dirt, macadam and asphalt retain stable persisted enum values (asphalt 0, macadam 1, dirt 2). Rule projects migrate to version 6 with dirt price/weather controls and four independent buffer radii. New player skid-trail strokes must form a continuous traversable connection to a road, directly or through existing trails. Roads and trails share the navigation graph.

`RoadTimberSurveyWork` estimates live standing timber within a horizontal, centre-to-centre metric radius of each network tile. Each road's result includes its own overlaps; the whole-network total counts each forest tile once. It does not reserve or automatically harvest timber, and does not model slope, rivers or extraction obstacles. Presentation advances the survey incrementally and displays its coverage in the editor structure map and the game's forestry overlay. Surface radii are editable in the road matrix on the editor's Számok page. The runtime version is `forestycoon-simulation/2026-10-31.4`; complete earlier snapshots can import, but historical command tails cannot replay under the changed construction rules.

### Fleet navigation and physical timber transfer

Truck orders select a reachable depot exit, source dock and destination dock together, minimizing approach plus haul cost in stable dock order. Arrival at a source fixes the shuttle's initial dock to the vehicle's physical endpoint. Return journeys consider every depot exit. A common source/destination dock is a stationary, one-tile cargo route with ordinary timed loading and unloading; no artificial driving loop is introduced. Forwarder order previews first plan the actual approach before checking the haul from its chosen source dock.

Forwarders follow network edges and depot yards; harvest designations never allow them to cross a deleted track. Processors may also traverse their designated work areas. A machine at an interrupted edge searches a new route from its tile centre; a machine inside a deleted segment waits without being snapped to another tile. New machine orders finish only the present segment before planning the replacement job.

Truck topology validation is sliced and cached by fleet ID, route reference and map navigation version. Interrupted routes are rebuilt from the current directed segment, preserving vehicle identity, fractional position, cargo, cargo value, fuel and distance counters. A loaded truck can finish delivery after its source is cut off; it waits at the destination if it cannot return. Loading/unloading callbacks require a physical adjacent dock. Non-physical diagnostic shuttles stop exactly at transfer endpoints too. Forwarder destination stacks remain reserved throughout the order, including while empty or while a log is held. Nonzero stack contents cannot be deleted.

Rerouted geometry and one-tile cargo routes use the existing checkpoint fields. Runtime `2026-10-31.4` accepts complete earlier snapshots but does not replay their unfinished historical command tails. Import normalizes an earlier non-physical shuttle's overshot loading/unloading position to its proper stop while retaining volume and value.

### Configurable vehicle kinematics

`VehicleGeometryProfiles` samples the editor's type parameters when a truck enters service or a machine leaves its depot. `VehicleKinematics` integrates axle steering, active frame steering and passive hitch chains in metres and radians, independently of rendering. A mechanical wheel-angle limit also bounds the inner Ackermann wheel. Axle groups can have one to three individually positioned wheels per side; tandem groups use one equivalent lateral rolling constraint. The processor can use axle or frame steering, while the forwarder uses active frame steering. A drawbar/turntable trailer has two passive stages.

`RigPathFollower` steers toward the shared network route and projects actual reference-axle motion back to its logical cursor. It slows for tight bends and departures so the steering actuator has time to respond. Reverse travel preserves body orientation; reverse frame steering controls the leading rear unit. Checkpoints preserve the complete sampled geometry, unit poses, steering, wheel roll and drive direction. Rendering interpolates poses while keeping hitch lengths closed. Kinematic limits stop the rig with its cargo retained.

The current driving corridor is the cleared network cell, including its verge. Full swept-body collision checks, lane-width widening and general multi-point manoeuvre planning remain separate work. The researched equations, editor fields and limitations are documented in [vehicle-kinematics-model.md](vehicle-kinematics-model.md). Rule-project version 7 adds the geometry settings; runtime version `2026-10-31.4` separates the new vehicle motion from historical replay tails.

Land and trees use `WorldScale.MetresToWorld` (0.32). A road, shoulders included, fills its 5-unit tile. Trucks, the fire truck and the forester's car use `WorldScale.RoadMetre` (0.8), so two 2.55 m wide trucks just pass each other. Forest machines and logs use the smaller `WorldScale.ModelMetre` (0.45), the largest size at which they can still work between the trees and beside a landing. The elk is drawn a little larger still (0.55). `RigVisualPose` adapts physical angles and axle positions to that presentation without stretching body meshes. Roads retain a single shared centreline. Skid-trail rut spacing follows the displayed forwarder track, sampled from the active rig where available; these are reference ruts, not a persisted history of each vehicle footprint.

### Road manners, surfaces and demolition

A truck occupies two tiles: queues keep `Spacing`, and bays are approached and left behind `BayLine`, not the junction `StopLine`. A rig leaves its bay only when it can draw its trailer out. Trucks and forest machines avoid each other in `VehicleSystem.Machines` and `ForestryLogistics.RoadManners`; both derive every decision from present positions, so nothing about it is saved. `VehicleDynamics.SurfacePace` sets the share of cruising speed a surface allows, and surface and wear also drive the body motion.

The bulldozer (`BulldozeWork`, `DemolishWork`) removes everything the estate built. Stored and carried wood moves to a landing beside the area, vehicles of a removed depot move to the nearest one left or are given up with the last, and orders that lost an end are dropped. The stock of a removed plant is lost.

Known limit: two bays on neighbouring tiles of one landing or mill are shorter than the rigs in them, so those can still overlap in dense traffic.

## Közös motorvégrehajtás – 2026-11-13

A szinkron és kooperatív óra egy tickmagot használ. A játék és az editor
`ISimulationFrameTarget` szerződésen keresztül, képkockánkénti delegált-
foglalás nélkül csatlakozik. A parancssor egyetlen végrehajtója `Continue`;
a kompatibilitási világparancsok ugyanazt az `ExecuteCommandWork` folyamatot
fogyasztják. A félkész tick/előtérrészlet közvetlen szinkron megkerülése
hibának számít.
