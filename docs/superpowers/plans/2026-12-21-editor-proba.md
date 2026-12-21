# 6d. szakasz: Próba — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Próba oldalon választható legyen, mihez hasonlítunk. Az eredmény táblázatban jelenjen meg (alap, tiéd, különbség), alatta térképpár és különbségtérkép. Szerkesztés után az eredmény ne tűnjön el, hanem „korábbi változat” jelölést kapjon.

**Architecture:** A `TrialService` (Core) szöveges összegzés helyett mérőszámokat ad vissza, és az alap víztérképét is megtartja. Az eredmény a dokumentum változásakor megmarad; csak másik projekt betöltése vagy új próba törli. A mentett változatot az oldal egy új kontextus-delegátumon kapja.

**Tech Stack:** C#/.NET 8, ImGui.NET, xUnit.

**Spec:** `docs/editor-review-2026-12-20.hu.md`, „### Próba”.

## Global Constraints

- A mentett formátum nem változik. A Core-ban nincs ImGui. Az Editor projektben nincs nullable környezet.
- Minden felületi szöveg magyar. A betűkészletből hiányzik a „●”, „▾” és „⋯” jel.
- Nincs új függőség. Csak olyan mező vagy vezérlő kerül be, amelyet valami használ.
- Célzott `--filter` futások, a teljes tesztsort nem futtatjuk.

## Review Focus

1. Szerkesztés futó próba közben: a próba végigfut, az eredmény megjelenik, rögtön „korábbi változat” jelöléssel.
2. Másik projekt betöltése: a régi eredmény eltűnik, a futó próba megszakad.
3. A mentett változat más méretű pálya, hiányzik vagy olvashatatlan: érthető hiba, összeomlás nélkül.
4. Nincs burkolatlan csempe: a táblázatban „–” áll, nem „NaN”.
5. Visszavonás a kipróbált állapotra: a „korábbi változat” jelölés eltűnik.

---

### Task 1: Mérőszámok szöveg helyett

**Files:** Modify `ForesTycoon.Editor.Core/TrialService.cs`. Test: `ForesTycoon.Tests/TrialServiceTests.cs` (új).

**Interfaces:** Produces:
- `sealed record TrialMetric(string Name, string Format, double Baseline, double Edited)`, `Difference => Edited - Baseline`.
- `WorldTrialResult(double[] Baseline, double[] Edited, double[] BaselineWater, double[] Water, bool[] Unpaved, IReadOnlyList<TrialMetric> Metrics, int Intensity, int Seconds, int Columns, int Rows, string SourceRevision)`. A `Summary` megszűnik.

Steps:
- [ ] `IdenticalProjectsHaveNoDifference`: ugyanaz a projekt mindkét oldalon, 16×16, 0 eső, 1 s → minden `Difference` 0 vagy NaN, a két víztérkép egyezik.
- [ ] `TheMetricsNameTrafficabilitySoftTilesAndFlooding`: három mérőszám: „Átlagos járhatóság”, „Nehezen járható csempe”, „Elöntött csempe”.
- [ ] Bukás ellenőrzése, megvalósítás, a smoke-próba `Summary` ellenőrzésének átírása a mérőszámokra, zöld futás, commit.

### Task 2: Az eredmény túléli a szerkesztést

**Files:** Modify `TrialService.cs`, `RuleEditorView.Project.cs:161`. Test: `EditorMaintenanceTests.cs`.

**Interfaces:** Produces `bool TrialService.IsStale(string revision)`: van eredmény, és nem ebből a változatból való. A `ValidateSource` és a `HasSource` megszűnik; az `Invalidate` marad a projektváltáshoz.

Steps:
- [ ] A `TrialResultsSurviveTheSameRevisionButAreInvalidatedByAnotherDocumentRevision` átírása `TrialResultsSurviveAnEditAndAreMarkedStale` névre: más változatnál az eredmény megmarad, `IsStale` igaz; az eredeti változatnál hamis. Ez szándékos viselkedésváltás a spec szerint.
- [ ] `ProjectSwitchAndDifferentMapDimensionsCannotDisplayAnOldTrial` változatlanul zöld.
- [ ] Bukás, megvalósítás, zöld futás, commit.

### Task 3: Az összehasonlítás alapja

**Files:** Modify `EditorPageContext.cs`, `RuleEditorView.cs`, `TrialEditorView.cs`, `EditorUiState.cs`, `TrialService.cs`. Test: `TrialServiceTests.cs`.

**Interfaces:** Produces:
- `enum TrialBase { DefaultRules, Saved }`, `TrialUiState.Base`.
- `EditorPageContext.SavedProject` (`Func<RuleProject>`, opcionális): a lemezen lévő változat, vagy null, ha a projekt még nincs mentve.

Működés:
- **Alapszabályok:** a mostani pálya a játék alapszabályaival (a mai működés).
- **Mentett változat:** a mentett fájl a saját pályájával és szabályaival. Mentetlen projektnél a választó tiltott, és megmondja, miért.
- Eltérő pályaméretnél a próba ezt írja ki: „A mentett pálya mérete más, ezért nem hasonlítható össze.”

Steps:
- [ ] `ABaselineOfAnotherSizeIsRefused`: 16-os és 32-es pálya → hiba ezzel a szöveggel.
- [ ] Bukás, megvalósítás, zöld futás, commit.

### Task 4: Táblázat és különbségtérkép

**Files:** Modify `TrialEditorView.cs`, `WorldEditorWidgets.cs`, `RuleEditorSmokeTest.cs`.

- Bal oldalt a beállítás: eső, időtartam, alap, indítás. Jobb oldalt felül a táblázat: Mérőszám | Alap | Tiéd | Különbség.
- A különbség színe: jobb zöld, rosszabb piros, változatlan halvány. A járhatóságnál a több a jobb, a másik kettőnél a kevesebb.
- Alatta választó: Járhatóság | Felszíni víz, és három térkép: alap, tiéd, különbség. A víztérképpár így az alapot is mutatja.
- A különbségtérképhez jelmagyarázat és egy mondat: „Zöld: nálad jobb, piros: nálad rosszabb, szürke: nincs érdemi eltérés.”
- Elavult eredmény fölött sárga sáv: „Korábbi változat: azóta módosítottad a projektet.”, mellette „Próba újra”.

Steps:
- [ ] Megvalósítás; smoke-képek: `world-trial`, `world-trial-water`, `world-trial-stale`; képek megnézése; commit.

### Zárás

- [ ] Célzott tesztek párhuzamos csoportokban: `Trial`, `EditorMaintenance`, `EditorEngineReview`, `EditorCoreArchitecture`, `ArchitectureTests`, és a 6c szűrője.
- [ ] Teljes smoke, friss szemű átnézés az egész ágra, a javítások után az áttekintő dokumentum állapotsora: 6d kész.

**Kimarad:** a szabálykártya saját próbája és a tönkpróba (a Szabályok oldalon marad), a futási előzmények, a mérőszámok bővítése.
