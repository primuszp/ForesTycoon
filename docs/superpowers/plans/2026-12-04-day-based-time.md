# Napalapú idő, valós idejű animációk – megvalósítási terv

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 1× = Transport Tycoon tempó (15 perces év, 2,5 s-os nap); minden animáció valós időben fut, a naptárgyorsítástól függetlenül.

**Architecture:** Új világok erdőéve 225 erdő-másodperc (a 0,25-ös gépi tempón 900 valós s). A látvány a `SimulationTimeSeconds / OperationalPace` valós órát kapja. A kidőlés hossza uniformból jön.

**Tech Stack:** C#/.NET 8, OpenTK GL 3.3, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-04-day-based-time-design.md`

## Global Constraints
- Régi mentés (`ForestYearSeconds = 900`) ugyanúgy töltődik és játszódik vissza.
- Shader-forrás csak ASCII (`ShaderSourceAsciiTests`).
- GL-hívás csak az `OpenGl` mappákban (`ArchitectureTests`).

## Review Focus
- 300×-on dőlő fa: az animáció legyen ~1,2 s valós idő, ne azonnali.
- Szünet: a lengés, a szél és a részecskék álljanak meg.
- A 900-ra hangolt tesztek: a teszt rögzítse a 900-at, ne a szabály változzon.
- Régi mentés betöltése: a `ForestYearSeconds` maradjon 900.
- A HUD „1 erdőév = … perc 1×-en” sora 15 percet mutasson.

---

### Task 1: TT-tempó az új világokban

**Files:** Modify `ForesTycoon.Ecology/Water/EcologyInterfaces.cs` (`DefaultGameSecondsPerYear`), a 900-ra hangolt tesztek. Test: `ForesTycoon.Tests/WorldLifecycleTests.cs`.

- [ ] **Step 1: A failing test:** `NewWorldYearLastsFifteenRealMinutesAtOneX`: `EcologyTime.DefaultGameSecondsPerYear / ForestCalendar.OperationalPace == 900`.
- [ ] **Step 2:** Run `dotnet test ForesTycoon.Tests --filter WorldLifecycleTests`. Expected: FAIL (3600 ≠ 900).
- [ ] **Step 3:** `DefaultGameSecondsPerYear = 225`, frissítve a megjegyzéssel.
- [ ] **Step 4:** Teljes tesztsor. Expected: a megbukó tesztek, ha vannak, a 900-as évre hangolt elvárások. Ezekben a világot `forestYearSeconds: 900`-zal kell építeni, nem a szabályt igazítani.
- [ ] **Step 5:** Commit: "New worlds keep Transport Tycoon pace: a year is fifteen minutes at 1x".

### Task 2: Valós idejű animációs óra

**Files:** Modify `ForesTycoon/Rendering/Scene/TerrainRenderer.cs` (időjárás-frissítés, `gustPhase`, részecske-idő), `ForesTycoon/Rendering/Scene/RenderContext` (új `AnimationSeconds`). Test: `ForesTycoon.Tests/RenderContextTests.cs` (vagy a meglévő render-context teszt).

- [ ] **Step 1: Failing test:** `AnimationSecondsRunInRealTime`: `SimulationTimeSeconds = 2.5` mellett `AnimationSeconds == 10`.
- [ ] **Step 2:** Run it. Expected: FAIL (nincs ilyen tag).
- [ ] **Step 3:** `internal double AnimationSeconds => SimulationTimeSeconds / ForestCalendar.OperationalPace;`. A `TerrainRenderer` a `weather.Update`, a `gustPhase` és a `DrawDisasterEffects`/részecske-idő helyén ezt használja.
- [ ] **Step 4:** Run filtered + full suite. Expected: PASS.
- [ ] **Step 5:** Commit: "Animate weather, sway and particles in real time".

### Task 3: Valós idejű kidőlés

**Files:** Modify `ForesTycoon.Rendering/OpenGl/OpenGlForestGrowthShader.cs`, `OpenGlForestUniforms.cs`, a hívó, amelyik az évet átadja. Create `ForesTycoon/Rendering/Forest/ForestFall.cs`. Test: `ForesTycoon.Tests/ForestFallTests.cs`.

- [ ] **Step 1: Failing test:** `ForestFall.Years(speed: 300, yearSeconds: 225) == 1.2 * .25 * 300 / 225`, és `Years(1, 225) == 1.2 * .25 / 225`.
- [ ] **Step 2:** Run it. Expected: FAIL.
- [ ] **Step 3:** `internal static float Years(int calendarSpeed, double forestYearSeconds)`; shader: `uniform float forest_fall_years;`, `forestFallAngle` a `0.004` helyett ezzel oszt. Shortcut-megjegyzés a sebességváltásról.
- [ ] **Step 4:** Full suite (ASCII- és architektúra-teszttel). Expected: PASS.
- [ ] **Step 5:** Commit: "Topple trees in real time at any calendar speed".

### Task 4: Dátum a HUD-on

**Files:** Modify `ForesTycoon/App/Viewport.Hud.cs` (időválasztó és a 909. sor), `Viewport.Lodge.cs` (a dátumformázó újrahasznosítása).

- [ ] **Step 1:** Az időválasztó mellett a Lodge dátumformázója jelenjen meg. A „1 erdőév = … perc” sor változatlan képlettel már 15-öt mutat.
- [ ] **Step 2:** Build és full suite. Expected: PASS.
- [ ] **Step 3:** Commit: "Show the forest date beside the speed controls".
