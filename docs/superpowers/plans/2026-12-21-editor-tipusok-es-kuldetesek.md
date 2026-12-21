# 6c. szakasz: típusoldalak és Küldetések — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Talajtípusok, a Biomok és a Fafajok oldal ugyanazt a vázat kapja: lista, fejléc, csoportosított mezők, lent „Mi használja ›”. A talaj víztartása egy sávon látszódjon, és ne lehessen hibásan beállítani. A biom mutassa a valódi részarányát, és törlés előtt figyelmeztessen. A fafaj fülenként legyen visszaállítható, és mutassa a növekedési görbéjét. A küldetés egy mondatként szerkeszthető legyen, a listában pedig látsszon az állapota.

**Architecture:**
- Az oldalak a meglévő `ParameterTable`-t használják; a Talajtípusok oldal saját táblája megszűnik. Csoportcímnek az `EditorStyle.Section` szolgál.
- A „Mi használja” lista a Core `RuleUsage` új `ReadersOf(prefixes)` lekérdezéséből jön. Az oldalak egy opcionális `TypeUsers` delegátumon át kapják, a megnyitás a meglévő `OpenHook`, illetve egy új `OpenUser` delegátumon megy.
- A talaj vízsávjának szabályát és a fafaj részenkénti visszaállítását a Core `EditorSceneCommands` kapja. Ezek tesztelhetők.

**Tech Stack:** C#/.NET 8, ImGui.NET, xUnit.

**Spec:** `docs/editor-review-2026-12-20.hu.md`, „### Talajtípusok, Biomok, Fafajok” és „### Küldetések”. A H17 („Minden fázis” érett fát mutat) és a H19 már kész.

## Global Constraints

- A mentett formátum nem változik.
- A Core-ban nincs ImGui; új Core fájl `#nullable enable`-lel kezdődik. A `ForesTycoon.Editor` projektben nincs nullable környezet.
- Minden felületi szöveg magyar. A betűkészletből hiányzik a „●”, „▾” és „⋯” jel.
- Nincs új függőség. Az oldalkontextus delegátumot kap.
- Célzott `--filter` futások, a teljes tesztsort nem futtatjuk.

## Review Focus

1. Vízsáv: ha a felhasználó a vízkapacitást a telítettség fölé húzza, az érték a határon áll meg, és nem keletkezik `SoilProblem`. Ha egy régi, már hibás talajt nyit meg, a hibaüzenet továbbra is látszik.
2. Biomtörlés: ha egy szabály olvassa a `tile.biome` mezőt, egy megerősítő ablak nevezi meg a szabályt, és megmondja, hogy a későbbi biomok sorszáma eggyel csökken. Ha nincs ilyen szabály, a törlés azonnal megtörténik.
3. Fafaj „Élettan” fülének visszaállítása nem nyúl a megjelenéshez és a színekhez, és fordítva sem.
4. Küldetés: ha egy kulcsot a mérőszámlista nem ismer, például egy saját `world.*` mezőt, a haladó mező megtartja és megmutatja. Egység nélküli mérőszámnál nem marad „ ” üres egység a mondatban.
5. Ha a küldetés hibás, vagy az állapota nem kiértékelhető, a lista ezt külön jelöli, nem „folyamatban”-ként.

---

### Task 1: Közös váz és „Mi használja ›”

**Files:** Modify `RuleUsage.cs` (Core), `EditorPageContext.cs`, `RuleEditorView.cs`, `SoilEditorView.cs`, `BiomeEditorView.cs`, `SpeciesEditorView.cs`. Test: `RuleUsageTests.cs`.

**Interfaces:** Produces:
- `IReadOnlyList<RuleUser> RuleUsage.ReadersOf(params string[] prefixes)`: the enabled and disabled readers of every field whose key starts with one of the prefixes, each user once.
- `EditorPageContext.TypeUsers` (`Func<string[], IReadOnlyList<RuleUser>>`, optional).
- `EditorPageContext.OpenUser` (`Action<string>`, optional).

Steps:
- [ ] Write `ReadersOfAPrefixListEachRuleOnce`: two fields `soil.a` and `soil.b`, read by the same rule, give one user.
- [ ] Watch it fail.
- [ ] Implement:
  - The Talajtípusok form moves to `ParameterTable`.
  - Grouped sections:
    - Talaj: Megjelenés, Termőhely és teherbírás, Víz, Generálás.
    - Biom: Megjelenés, Felszín, Előfordulás.
    - Fafaj (Élettan tab): Gazdaság, Növekedés, Termőhely, Méret.
  - The built-in soils and biomes get an „Alapértékek” button in the list, like the species already have. It restores from `GameWorld.DefaultScenario()` by id, as one undoable step.
  - A shared `TypeUsersFooter(string[] prefixes)` in `WorldEditorWidgets` draws a „Mi használja” section with clickable rows (`OpenUser`). The prefixes:
    - talaj: `soil.`
    - biom: `tile.biome`, `tile.zone`
    - fafaj: `species.`
- [ ] Run the test, then commit.

### Task 2: A talaj vízsávja

**Files:** Modify `EditorSceneCommands.Types.cs` (Core), `SoilEditorView.cs`. Test: `EditorSceneCommandsTests` or a new `SoilWaterTests.cs`.

**Interfaces:** Produces `void EditorSceneCommands.SetSoilWater(SoilTypeDefinition type, SoilWaterLevel level, double value)` with `enum SoilWaterLevel { Wilting, FieldCapacity, Saturation }`. The value is clamped between its neighbours, at least 1 mm apart; the wilting point cannot go below 0.

Steps:
- [ ] Write the tests:
  - `FieldCapacityStopsBelowSaturation`.
  - `WiltingPointStopsBelowFieldCapacity`.
  - `SaturationStopsAboveFieldCapacity`.
- [ ] Watch them fail.
- [ ] Implement:
  - The three water rows become one row with a bar (0 to saturation × 1.1, with three marks and their names) and three narrow fields under it.
  - The fields call `SetSoilWater`.
- [ ] Run the tests, then commit.

### Task 3: Biom: valódi százalék, törlési figyelmeztetés

**Files:** Modify `BiomeEditorView.cs`. No new Core.

Steps:
- [ ] Implement:
  - Next to Részarány: „= {n}% a(z) {öv} övben, {m}% a pályán”. The data comes from `map.BiomeCounts`, plus the tile count of the biome's zone.
  - Törlés: if `TypeUsers(["tile.biome"])` is not empty, a confirmation window opens (`ImGui.BeginPopupModal`). It lists the users and says that the later biomes' numbers shift by one.
- [ ] Check it with the smoke test: add a `world-biome-delete-warning` capture, then commit.

### Task 4: Fafaj: fülenkénti alap, növekedési görbe

**Files:** Modify `EditorSceneCommands.Authoring.cs` (Core), `SpeciesEditorView.cs`, and whatever is needed to expose the evaluator. Test: new `SpeciesRestoreTests.cs`.

**Interfaces:**
- Produces `void RestoreSpecies(SpeciesDefinition species, SpeciesPart part)` with `enum SpeciesPart { Life, Shape, Colours }`. The old `RestoreSpecies(species)` becomes all three parts.
- Produces `double GameWorld.InitialBiomass(string speciesId, double age, double maximumBiomass, double matureAge)`, via `Gameplay.Evaluate("forest.initialBiomass", …)` with health 1.

Steps:
- [ ] Write the tests:
  - `RestoringTheLifeTabKeepsTheShape`.
  - `RestoringTheShapeTabKeepsTheGrowthRate`.
- [ ] Watch them fail.
- [ ] Implement:
  - An „Alapértékek” button on each tab, for the built-in species only.
  - Under the Élettan tab, a „Fatömeg a kor szerint” curve from 0 to the maximum age. It is computed with the edited maximum biomass and mature age, with a vertical line at the mature age.
- [ ] Run the tests, check the smoke test, then commit.

### Task 5: Küldetés mondatként

**Files:** Modify `MissionEditorView.cs`. Test: `MissionSentenceTests.cs` for the text helper.

**Interfaces:** Produces `static string MissionEditorView.Sentence(MissionGoal goal, string metricName, string unit)`, for example: „Érj el legalább 80 m³ leszállított faanyagot a 3. erdőév végéig.” With no deadline: „… bármikor.”

Steps:
- [ ] Write the tests:
  - `ASentenceNamesComparisonTargetUnitAndDeadline`.
  - `ASentenceWithoutDeadlineSaysAnytime`.
  - `AUnitlessMetricLeavesNoGap`.
- [ ] Watch them fail.
- [ ] Implement:
  - The Feltétel section becomes one line of widgets: [legalább|legfeljebb] [cél] [egység] [mérőszám, kereshető kombó] [határidő]. Under it the full sentence in muted text.
  - The searchable combo has a filter input at the top, and each item shows its unit.
  - The raw key moves into a collapsed „Haladó: nyers kulcs” part.
  - The current value and forest year appear in the „Most a tesztvilágban” line.
- [ ] Run the tests, then commit.

### Task 6: Küldetéslista állapottal

**Files:** Modify `MissionEditorView.cs`.

Steps:
- [ ] Implement: each list row gets a coloured state word before it: „kész” (Good), „folyamatban” (Muted), „lejárt” (Bad), „nem mérhető” (Amber, when there is an error or `Validate` fails). The state is computed once per frame from `world.MissionStatus`.
- [ ] Check it with the smoke test (`world-missions` or a new capture), then commit.

### Closing

- [ ] Targeted tests: `RuleUsage`, `SoilWater`, `SpeciesRestore`, `MissionSentence`, `EditorSceneCommands`, `ArchitectureTests`, `EditorMapPage`, plus the stage 6a/6b set.
- [ ] Run the smoke test and look at the type pages and missions.
- [ ] Run a fresh whole-branch review.
- [ ] Update the status line of the review doc: 6c done.

## Cuts (out of scope)

- A separate per-field „alap” button on the soil and biome pages. Instead, the built-in types get a whole-type „Alapértékek” button. The default would have to be wired field by field, and the spec only requires it as part of the shared skeleton.
