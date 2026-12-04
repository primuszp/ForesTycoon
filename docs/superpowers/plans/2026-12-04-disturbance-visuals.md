# Látványos zavarás-effektek – implementációs terv

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Instancelt GPU-részecskék (tűz, füst, szikra, por, hó), szélben hajló fák, hótörés-szimuláció és teszt-gombok a HUD-on.

**Architecture:** A szimuláció (`DisasterSystem`) determinisztikus, a teszt-események új `TriggerDisturbanceCommand` parancson futnak. A renderer egy tiszta, tesztelhető `ParticleSourceCollector`-ral gyűjti a forrásokat (≤ korlát), egy `OpenGlParticleRenderer` pedig egy instance-bufferből rajzol. A mozgás állapotmentes, a shaderben számolódik az `idő + seed` alapján. A fák hajlása a meglévő `forestPoint()` GLSL függvényben van.

**Tech Stack:** C# / .NET, OpenTK (OpenGL 3.3 core), ImGui.NET, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-04-disturbance-visuals-design.md`

## Global Constraints
- A szimulációs állapotot csak parancs változtathatja (`IWorldCommand` + `WorldCommandKind` + `WorldCommandFactory`), hogy a visszajátszás determinisztikus maradjon.
- A forrásszám felső korlátja `ParticleSourceCollector.MaxSources = 2048`. Részecskék forrásonként: tűz 12, füst 8, szikra 6, por 10. A hóvihar egyetlen kamerához kötött forrás, 4000 pehellyel.
- A teszt-gombok csak akkor látszanak, ha `GraphicsSettings.DebugTools == true` (új mező, alapértéke `#if DEBUG` alatt `true`).
- A hőtérkép színei a meglévő `Terrain.Disasters.cs` palettájából jönnek (narancs `236,112,34`, sárga `255,214,92`, füst `74,70,66`).

## Review Focus
- Tűz gomb erdő nélküli nézetben → nem történik semmi és nincs kivétel; a `TryPickForestTile` `false`-t ad vissza. Teszt: a Task 1-ben.
- Hótörés gomb hó nélkül → a parancs hóterhet kényszerít, így legalább egy karcsú lucfenyő kidől. Teszt: a Task 2-ben.
- Több ezer égő csempe → a gyűjtő a korlátnál megáll, és a kamerához közelebbieket tartja meg. Teszt: a Task 4-ben.
- Szélcsendben a fák nem mozdulnak (az amplitúdó 0, ha a szél 0). Teszt: a Task 3 shader-forrás-asszertje.
- Mentés és visszatöltés a teszt-parancs után → a napló visszajátssza; a kör-oda-vissza teszt a Task 1-ben.

---

### Task 1: Teszt-zavarás parancs

**Files:**
- Create: `ForesTycoon.Simulation/World/Commands/TriggerDisturbanceCommand.cs`
- Modify: `ForesTycoon.Simulation/World/Persistence/WorldSaveData.cs` (új `WorldCommandKind.TriggerDisturbance`), `WorldCommandFactory.cs`, `Commands/IWorldCommand.cs`, `SimulationWorld.cs` (a `QueueWeather` mellé)
- Test: `ForesTycoon.Tests/NaturalDisasterTests.cs`

**Interfaces:**
- Produces: `internal enum DisturbanceTrigger : byte { Fire, SnowLoad, ClearEffects }`; `TriggerDisturbanceCommand(DisturbanceTrigger kind, int tile)`; `SimulationWorld.QueueDisturbance(DisturbanceTrigger kind, int tile)`; `IWorldCommandTarget.ExecuteDisturbance(DisturbanceTrigger kind, int tile)`; `DisasterSystem.ForceSnowLoad(double kgPerM2)`; `DisasterSystem.ClearEffects()` (eloltja a tüzeket, törli a pörkölést, a fákat nem éleszti fel).

- [ ] **Step 1: Failing tests:** `FireTriggerIgnitesForestTile`: `QueueDisturbance(Fire, FireTile)`, egy update után `Disasters.Fires.ContainsKey(FireTile)`. `ClearEffectsExtinguishesFires`: tűz után `ClearEffects` → `Fires.Count == 0` és `Scorched.Count == 0`. `DisturbanceCommandRoundTrips`: `ToRecord` → `WorldCommandFactory.Create` → azonos `kind` és `tile`. `InvalidTileIsRejected`: `tile < -1` esetén `ArgumentOutOfRangeException`.
- [ ] **Step 2:** Futtasd: `dotnet test --filter NaturalDisasterTests`. Elvárt: FAIL (fordítási hiba).
- [ ] **Step 3:** Implementáld. A `Fire` meghívja az `Ignite(tile, 1f)`-t; a `SnowLoad` meghívja a `ForceSnowLoad(Tuning[Tune.SnowbreakTestLoad])`-t (a tunable a Task 2-ben jön létre; addig a `SnowLoad` ág `NotImplementedException`-t dob, és a Task 2 köti be).
- [ ] **Step 4:** Futtasd újra. Elvárt: PASS.
- [ ] **Step 5:** Commit: `Add a test disturbance command for fire and effect reset`.

### Task 2: Hótörés

**Files:**
- Modify: `ForesTycoon.Simulation/World/Disasters/DisasterSystem.cs` (új `SnowWork`, a `WindWork` után), `GameTuning.cs`, `ForesTycoon.Ecology/Species/ForestTree.cs` (új `SnowBroken` init-tulajdonság), `ForestSystem.Disturbance.cs` (a `KillTrees` kapjon egy `DisturbanceKind kind` paramétert a `bool windthrown` helyett: `None, Wind, Snow`; a hívóit is frissítsd), `ForesTycoon/UI/CompartmentPanel.cs:355` (felirat: „Hótörés · fekvő holtfa”)
- Test: `ForesTycoon.Tests/NaturalDisasterTests.cs`

**Interfaces:**
- Produces: `double DisasterSystem.SnowbreakProbability(ForestTree tree, double snowKgPerM2)`; tunable-ök a `disaster.snowbreak` csoportban: `SnowbreakCriticalLoad` (kg/m², alapérték 40, tartomány 5–200), `SnowbreakSpread` (10, 1–50), `SnowbreakHazardPerHour` (0.2, 0–10), `SnowbreakTestLoad` (120, 0–300).
- A modell: `load = snow × crownFactor(species)`, ahol a crownFactor a lucnál és a jegenyefenyőnél 1.3, az erdeifenyőnél 1.1, a lomblevelűeknél 0.4 (lombtalan télen). `critical = CriticalLoad × sqrt(80 / slenderness)`. A valószínűség logisztikus görbe, mint a `WindthrowProbability`-nél. 4 m alatt 0.
- A hóteher: `max(forced, Environment.SnowWaterAt(tile) × 1000 / 6)` (a hóvízből kg/m², a `/6` normálás a meglévő rendererével egyezik). A `ForceSnowLoad` egy `forcedSnowLoad` mezőt állít, ami 24 játékóra alatt csökken nullára.
- A halott fa jelölése `SnowBroken = true` és `Windthrown = true`, így a meglévő dőlés-animáció mutatja.

- [ ] **Step 1: Failing tests:** `SnowLoadBreaksSlenderSpruceBeforeOak` (a `WindthrowProbability` teszt mintájára, `SnowbreakProbability(spruce,80) > (oak,80)` és `(spruce,120) > (spruce,20)`). `SnowLoadTriggerKillsSpruce`: lucerdő, `QueueDisturbance(SnowLoad,-1)`, `Run(world, 60)` → `Disasters.SnowBrokenTrees > 0`. `NoSnowNoBreak`: tavaszi erdő, `Run(world,60)` → `SnowBrokenTrees == 0`.
- [ ] **Step 2:** Futtasd: `dotnet test --filter NaturalDisasterTests`. Elvárt: FAIL.
- [ ] **Step 3:** Implementáld a fentieket, és vedd fel a `SnowBrokenTrees`-t a `DisasterCheckpoint`-ba (a `WindthrownTrees` mellé).
- [ ] **Step 4:** Futtasd az összes tesztet: `dotnet test`. Elvárt: PASS, az `EcologyCheckpointTests` is.
- [ ] **Step 5:** Commit: `Simulate snow break from crown snow load`.

### Task 3: Szélben hajló fák

**Files:**
- Modify: `ForesTycoon.Rendering/OpenGl/OpenGlForestGrowthShader.cs:151` (`forestPoint`), és ahol a `forestPoint`-ot használó programok uniformjait állítják (`OpenGlForestMaterial.cs`, `OpenGlSurfaceVisualRenderer.cs`, `OpenGlForestMaterial.CrownProjection.cs`)
- Test: `ForesTycoon.Tests/ForestShaderSourceTests.cs` (új, vagy a meglévő shader-forrás-tesztekhez)

**Interfaces:**
- Új uniformok: `uniform vec3 wind_field; // xy = irány × erősség (0..1), z = idő (s)`.
- A hajlás: `h = (p.z - ground) / treeHeight` (amit a `forestPoint` már ismer), `bend = strength² × h² × 0.08 × treeHeight`, a gust = `0.6 + 0.4·sin(dot(p.xy, dir)·0.02 − t·1.7)`, a remegés = `0.015 × strength × h × sin(t·6 + hash(p.xy))`. Az eltolás vízszintes, a szél irányában. A z-t `bend²·0.5/treeHeight`-tel csökkentjük, hogy ne nyúljon a fa.
- Az erősség: `clamp(WindSpeed / 25, 0, 1)`. A szél iránya a `ForestTreeSites.PrevailingWindAngle`. Az idő a `context.SimulationTimeSeconds`.
- A kidőlt (holt) fáknál az eltolás 0. Ehhez a `forestPoint` meglévő halott-ága használható.

- [ ] **Step 1: Failing test:** `ForestPointBendsWithWind`: a shader forrása tartalmazza a `wind_field`-et, és a GLSL-fordítás nélküli asszert szerint a hajlás `wind_field.xy`-nal szorzódik (szélcsendben 0).
- [ ] **Step 2:** Futtasd: `dotnet test --filter ForestPointBendsWithWind`. Elvárt: FAIL.
- [ ] **Step 3:** Implementáld, és minden programban állítsd be a `wind_field`-et.
- [ ] **Step 4:** Futtasd a teszteket. Utána indítsd a játékot (`dotnet run --project ForesTycoon`), és válassz Storm presetet. Elvárt: a fák hajlanak, nincs GL-hiba a logban.
- [ ] **Step 5:** Commit: `Bend trees with wind strength in the forest shader`.

### Task 4: Részecskeforrás-gyűjtő

**Files:**
- Create: `ForesTycoon/Rendering/Particles/ParticleSource.cs`, `ForesTycoon/Rendering/Particles/ParticleSourceCollector.cs`
- Test: `ForesTycoon.Tests/ParticleSourceCollectorTests.cs`

**Interfaces:**
- `internal enum ParticleKind : byte { Flame, Smoke, Ember, Dust, Snow }`
- `[StructLayout(Sequential)] internal readonly record struct ParticleSource(Vector3 Position, float Radius, float Intensity, float Seed, float Age, ParticleKind Kind)`. Ez 28 bájt + padding, így 32 bájtos instance.
- `ParticleSourceCollector.Collect(DisasterSystem disasters, Terrain terrain, Vector3 camera, double simulationSeconds, List<ParticleSource> into)`. Égő csempénként egy-egy `Flame`, `Smoke` és `Ember` forrás az intenzitással. Friss kidőlésből (`DeathYear` az utolsó 0.02 évben, `Windthrown`) egy `Dust` forrás, `Age` = az eltelt idő. Ha a hóesés > 0 vagy a `ExperimentalSnow` és a Snow preset be van kapcsolva, egy `Snow` forrás a kamera alatt. Ha a források száma átlépné a `MaxSources`-t, a kamerától legtávolabbiak esnek ki (rendezés a távolság szerint, csak a korlát fölött).

- [ ] **Step 1: Failing tests:** `CollectsFlameSmokeEmberPerBurningTile` (1 tűz → 3 forrás). `CapsAtMaxSourcesKeepingNearest` (3000 tűz → `MaxSources`, és a legközelebbi benne van). `NoDisastersNoSources`.
- [ ] **Step 2:** Futtasd: `dotnet test --filter ParticleSourceCollectorTests`. Elvárt: FAIL.
- [ ] **Step 3:** Implementáld. Ha a gyűjtő `Terrain` nélkül nehezen tesztelhető, a csempeközéppont-lekérdezést vedd át egy `Func<int, Vector3?>` paraméterként.
- [ ] **Step 4:** Futtasd újra. Elvárt: PASS.
- [ ] **Step 5:** Commit: `Collect capped particle sources from disturbances`.

### Task 5: Instancelt GPU-részecskerajzoló

**Files:**
- Create: `ForesTycoon/Rendering/OpenGl/OpenGlParticleRenderer.cs`
- Modify: `ForesTycoon/Rendering/Scene/TerrainRenderer.cs:256` (a `DrawDisasterEffects` helyett: a gyűjtő és a rajzoló), `ForesTycoon/Terrain/Render/Terrain.Disasters.cs` (a `Flame`, a füstös `Billboard` és a lángciklus törlése; a rovarraj, az autók és a vízsugár maradnak)
- Test: `ForesTycoon.Tests/ModelRenderBackendTests.cs` mintájára egy rejtett ablakos smoke-teszt, ha a meglévő tesztek így futtatnak GL-t; ha nem, a `DisasterSmokeTest` diagnosztika bővítése.

**Interfaces:**
- `OpenGlParticleRenderer.Draw(IReadOnlyList<ParticleSource> sources, Matrix4 viewProjection, Vector3 cameraRight, Vector3 cameraUp, Vector2 wind, float seconds)`.
- Egy darab egységnyi quad VBO. Az instance-VBO a forrásokat tartalmazza (`glVertexAttribDivisor = 1`). Fajtánként egy `glDrawArraysInstanced` hívás, ahol a példányszám = források × részecskeszám-fajtánként (Global Constraints). A vertex shader a `gl_InstanceID % perSource` alapján számolja a részecske indexét. A részecske fázisa `fract(t·rate + hash(seed, i))`.
  - Láng: felfelé gyorsul, a mérete csökken, a színe sárgából narancsba, majd átlátszóba megy, additív keveréssel.
  - Füst: emelkedik, a széllel sodródik (`wind × rise`), tágul, alfa-keveréssel. A `pow` halványítás a fázissal megy, a szín a füstpalettából jön.
  - Szikra: kicsi, gyors, kanyargó pálya, additív.
  - Por: vízszintes gyűrűként tágul, 3 mp alatt elhalványul az `Age` alapján.
  - Hó: egy 300×300×120 m-es doboz a kamera körül, `mod`-dal ismételve, a széllel ferdén hullva, 4000 példány.
- A fragment shaderben puha kör plusz `value noise` torzítás. Nincs textúra.
- A mélységírás ki van kapcsolva, és a részecskék a többi átlátszó effekt után rajzolódnak.

- [ ] **Step 1:** Írd meg a smoke-tesztet (vagy a diagnosztikát): egy tűzzel a `Draw` nem dob GL-hibát (`GL.GetError() == NoError`).
- [ ] **Step 2:** Futtasd. Elvárt: FAIL.
- [ ] **Step 3:** Implementáld, és kösd be a `TerrainRenderer`-be.
- [ ] **Step 4:** Futtasd a teszteket, utána a játékot: gyújts tüzet, kapcsold be a hóvihart. Az `OpenGlForestFrameTiming` szerint a részecskék rajzideje 2048 forrásnál < 1 ms.
- [ ] **Step 5:** Commit: `Draw fire, smoke, embers, dust and snow as instanced GPU particles`.

### Task 6: Teszt-gombok a HUD-on

**Files:**
- Modify: `ForesTycoon/Rendering/Gpu/GraphicsSettings.cs` (`DebugTools`), `ForesTycoon/App/Viewport.Hud.cs` (az időjárás-blokk mellé, kb. az 1214. sor környékén)

**Interfaces:**
- Consumes: `QueueDisturbance` (Task 1), `QueueWeather` (meglévő).
- A gombok egy „Zavarás-teszt” fejléc alatt:
  - „Tűz”: `TryPickForestTile(screenCentre)` → `QueueDisturbance(Fire, tile)`. Ha nincs erdős csempe, a státuszsor ezt írja: „Nincs erdő a nézet közepén”.
  - „Vihar”: `QueueWeather(Storm, 100, 120)`.
  - „Hóvihar”: `g.ExperimentalSnow = true; QueueWeather(Snow, 100, 120)`.
  - „Hótörés”: az előző, plusz `QueueDisturbance(SnowLoad, -1)`.
  - „Effektek törlése”: `QueueDisturbance(ClearEffects, -1)` és `QueueWeather(Sunny, 0, 20)`.
- A `TryPickForestTile` a meglévő kamera-sugár és csempe-választás logikáját használja (ugyanaz, mint a kattintásos csempekijelölésnél). Kiinduló keresésnek a nézet közepétől spirálban 6 csempéig keres erdős csempét.

- [ ] **Step 1:** Implementáld. A logika a Task 1 tesztjeivel fedett, ez itt UI-kötés.
- [ ] **Step 2:** Indítsd a játékot (`dotnet run --project ForesTycoon`). Nyomd meg mind az öt gombot, és ellenőrizd a hatást, köztük a mentést és a visszatöltést a tűz után.
- [ ] **Step 3:** Commit: `Add disturbance test buttons to the HUD`.
