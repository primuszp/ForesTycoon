# Két ütem – megvalósítási terv

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A mozgás minden fokozaton folyamatos legyen. Az erdő napi lépései pontosan, kihagyás nélkül fussanak le, egy külön munkafolyamatban.

**Architecture:**
- Az operatív lépés (`SimulationWorld.UpdateWork`) a mozgást futtatja.
- Az erdő, a víz, az időjárás és a szabályok egy tartós „nap-folyamatban” (`forestWork`) haladnak. Ez a folyamat minden operatív lépésben fix számú munkaegységet kap.
- A naptár-adósság (`forestDebtSeconds`) gyűjti a még le nem futott erdőidőt.

**Tech Stack:** C#/.NET 8, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-04-two-clock-time-design.md`

## Global Constraints
- Fokozatok: `[1, 4, 16, 48]`, `MaximumSpeed = 48`.
- Egy nap = `ForestYearSeconds / 360` erdő-másodperc.
- A keret munkaegységben van megadva, nem időben. A determinizmus nem függhet a gép órájától.
- Régi mentés: a 48-nál nagyobb sebesség 48 lesz. Ha a mentésben nincs `forestDebtSeconds`, értéke 0.
- Shader-forrás csak ASCII, és GL-hívás csak az `OpenGl` mappákban lehet.

## Review Focus
- **48× a nyitó pályán:** egy operatív lépés legfeljebb a keretnyi munka plusz a mozgás. A szarvasok és a gépek egyenletesen haladnak.
- **Mentés egy félig kész nap közben:** betöltés után ugyanaz a világ jön létre, mint mentés nélkül.
- **Követett fa (1×) közben váltás 48×-ra:** nem ugrik a dátum, és nem marad ki nap.
- **Szünet:** sem az adósság, sem a nap-folyamat nem halad.
- **Lassú gép:** a dátum lassabban halad, de két azonos parancssor ugyanazt a világot adja.

---

### Task 1: Új fokozatok

**Files:**
- `ForesTycoon.Simulation/World/ForestCalendar.cs`: `Speeds`, `MaximumSpeed`, új `Clamp`.
- `Persistence/SimulationWorld.Checkpoint.cs:69`: a betöltés clampel, nem dob.
- `ForesTycoon/App/Viewport.Hud.cs:182-188`: a súgószöveg „4×–48×”, a menü a `Speeds.AsSpan(1)`.
- `Viewport.Lodge.cs:441-443`: a 2× gomb 4× lesz.
- `GameLauncher.cs:47` változatlan, mert a `MaximumSpeed` követi.
- Test: `ForesTycoon.Tests/ForestCalendarSpeedTests.cs`.

**Interfaces:** produces `internal ForestCalendar ForestCalendar.ClampSpeed()`. Ez a sebességet a 48-nál nem nagyobb legközelebbi fokozatra vágja.

- [ ] **Step 1:** Failing tests:
  - `SpeedsAreTransportTycoonSteps`: `Assert.Equal([1,4,16,48], ForestCalendar.Speeds)`.
  - `LegacyFastSaveLoadsAtTopSpeed`: `new ForestCalendar(300).ClampSpeed().Speed == 48`, és `new ForestCalendar(8).ClampSpeed().Speed == 4`.
- [ ] **Step 2:** `dotnet test ForesTycoon.Tests --artifacts-path .superpowers/ft --filter ForestCalendarSpeedTests` → FAIL.
- [ ] **Step 3:** Implement. A checkpoint betöltése `(s.Calendar ?? Default).ClampSpeed().Validate(...)` legyen.
- [ ] **Step 4:** Ugyanaz a parancs → PASS. Utána grep a `Speed = 300`, `QueueCalendarSpeed(300)` és `MaximumSpeed` tesztekre, és ezeket állítsd 48-ra.
- [ ] **Step 5:** Commit: "Calendar speeds 1, 4, 16, 48".

### Task 2: Napi szabálylépés

**Files:** `SimulationWorld.cs:366-377` és `SimulationWorld.Tick.cs:105-110`. Test: `TrafficRuleTests.cs:102,108` és `ForesTycoon.Tests/DailyStepTests.cs`.

**Interfaces:** produces `internal double DaySeconds => ecosystem.ForestYearSeconds / 360;`. Ez a `const RuleStepSeconds` helyére lép, a hívók `world.DaySeconds`-t használnak.

- [ ] **Step 1:** Failing test, `RulesStepOncePerForestDay`: egy 225-ös évű világ 1×-en, 10 napnyi erdőidő után. A `ruleEngine` lépésszámláló (vagy a meglévő `LastRuleStepMilliseconds != null` számlálása `ProfileUpdates` mellett) pontosan 10.
- [ ] **Step 2:** Run → FAIL (12).
- [ ] **Step 3:** Implement. A `TrafficRuleTests` a `world.DaySeconds`-ot kapja.
- [ ] **Step 4:** `--filter "DailyStepTests|TrafficRuleTests"` → PASS.
- [ ] **Step 5:** Commit: "Rules step once per forest day".

### Task 3: Nap-folyamat és adósság

**Files:**
- `SimulationWorld.Tick.cs` (`UpdateWork`): az ökológiai blokk (93-111. sor) és a `WeatherRoadsWork(lastForestInterval)` (121. sor) kikerül a `DayWork()`-be.
- `SimulationWorld.cs`: az új mezők.
- `Persistence/WorldCheckpointData.cs`: új `double ForestDebtSeconds = 0`.
- `SimulationWorld.Checkpoint.cs`: mentés és betöltés.
- Test: `ForesTycoon.Tests/ForestDayStreamTests.cs`.

**Interfaces:** produces:
- `private IEnumerator<int> forestWork`
- `private double forestDebtSeconds`
- `internal static int DayAllotment(int calendarSpeed)`: munkaegység / operatív lépés.
- `private IEnumerable<int> DayWork()`: egy nap. Benne az ökológia (`ecosystem.UpdateWork(DaySeconds)`), a `WeatherRoadsWork(DaySeconds)`, a `Logistics.AdvanceFenceWear` és a negyedéves karbantartás.
- `internal double EffectiveDaysPerSecond`: a futó átlag a HUD-nak.

**A működés minden operatív lépésben:**
1. `forestDebtSeconds += fixedDelta × EffectiveCalendarSpeed`, felső határa 2 nap.
2. Utána, amíg `allotment` egység marad: ha nincs `forestWork` és az adósság legalább egy nap, akkor `forestWork = DayWork()`, és az adósságból levonódik egy nap. Ezután a `MoveNext` hajtja.
3. A maradék keret elvész.

Ez a mozgás (dinamika, logisztika, vadak) **előtt** fut, a mai sorrendnek megfelelően.

> shortcut: mid-day forest state is visible to machines between ticks; deterministic because the allotment is counted in units, upgrade to double-buffered forest state if a rule needs whole-day snapshots.

**Mentés:**
- A `CaptureCheckpoint` előtt a nyitott `forestWork` végigfut. Ez szinkron, és ugyanúgy kezelendő, mint a mai `AtTickBoundary`.
- Az adósság mentésbe kerül.

- [ ] **Step 1:** Failing tests:
  - `MovementTickStaysBoundedAtTopSpeed`: nyitó pálya, 48×. Minden `ContinueUpdate(1/30, budget)` hívás legfeljebb `DayAllotment(48) + 2000` egység után befejezi a lépést. A 2000 a mozgás felső becslése; a pontos értéket a Step 4 mérése adja.
  - `NoDayIsSkipped`: 1×-en N lépés után a `ForestYear × 360` egész része egyenlő a lefutott napok számával. Ezt egy `internal int DaysRun` számláló mutatja.
  - `LaggingCalendarIsDeterministic`: két azonos világ 48×-on, mesterségesen kis kerettel. 300 lépés után a `CaptureCheckpoint` JSON-ja azonos, és a `ForestYear` kisebb a kértnél.
  - `CheckpointMidDayRoundTrips`: mentés félig kész nap közben, betöltés, mindkét világ még 60 lépést fut. A JSON-ok azonosak.
- [ ] **Step 2:** `--filter ForestDayStreamTests` → FAIL.
- [ ] **Step 3:** Implement. A `DayAllotment` első közelítése: `speed × 600`. Ezt a Task 5 hangolja.
- [ ] **Step 4:** Filtered run → PASS. Utána a teljes sor fut a háttérben (`run_in_background`), a kimenet a workspace-be kerül. A 225-ös évre vagy a `RuleStepSeconds`-ra hangolt tesztek elvárásait erdőidőben kell megtartani.
- [ ] **Step 5:** Commit: "Forest days run in their own stream; motion never waits".

### Task 4: Tényleges sebesség a HUD-on és a kidőlésnél

**Files:**
- `Viewport.Lodge.cs:448`: ha `EffectiveDaysPerSecond` kisebb a kért érték 90%-ánál, akkor „tényleges ~N×” jelenik meg.
- `DesktopWorldScene.cs:18`: a `Renderer.CalendarSpeed` a tényleges sebességet kapja, kerekítve.
- `Viewport.Hud.cs:909`: a „perc most” is a tényleges sebességgel számol.
- Test: `ForestDayStreamTests.EffectiveSpeedReportsLag`.

**Interfaces:** consumes `EffectiveDaysPerSecond`. A tényleges sebesség `EffectiveDaysPerSecond × DaySeconds / OperationalPace`, és 1× = `1 / (DaySeconds / OperationalPace)` nap/s.

- [ ] **Step 1:** Failing test: kis kerettel 48×-on a tényleges sebesség kisebb 48-nál, és nagyobb 0-nál.
- [ ] **Step 2-4:** Implement, majd filtered és teljes futás.
- [ ] **Step 5:** Commit: "Show the effective calendar speed when the forest lags".

### Task 5: Keret hangolása mérésből

- [ ] **Step 1:** Release build a `.superpowers/game` mappába, majd mérés:
  `ForesTycoon.exe --profile-frames <scratch>/p48.json --profile-frame-count 600 --profile-speed 48`
  és ugyanez 1×-en.
- [ ] **Step 2:** Elvárás 48×-on: medián képkocka ≤ 17 ms, a `viewport.simulation` ≤ 7 ms, és nincs 34 képkockánál hosszabb tick nélküli sorozat. Ha a dátum lemarad, a `DayAllotment` nő, de csak amíg a képkocka 17 ms alatt marad.
- [ ] **Step 3:** A végleges `DayAllotment` táblát a mért számmal kell kommentelni. Commit: "Tune the forest day allotment from frame profiles".
