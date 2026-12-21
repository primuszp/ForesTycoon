# 6b. szakasz: Térkép — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Térkép oldalon egy pillantásra látszódjon, mi szerkeszthető, és mi csak nézet. A pálya beállításai legyenek egy helyen. Az erdő- és az útszerkesztés egy-egy egyértelmű módválasztót kapjon. Az ecset pontosan azt a csempét mutassa, amit festeni fog.

**Architecture:** Minden a meglévő `MapEditorView` részleges osztályon belül marad. Az új felületi állapotok a `MapUiState`-be kerülnek: `ForestMode`, a `StructureTool.Select` és a `TracksTab`. Ezek nem mentődnek. Az ecset alakját egy statikus `BrushTiles` függvény adja, ezt használja az ecsetvonás és a körvonal is. A csak nézet rétegek hivatkozása a meglévő `Navigate` delegátumot használja. Ehhez az `EditorPageContext` kap egy opcionális `OpenRule` delegátumot.

**Tech Stack:** C#/.NET 8, ImGui.NET, xUnit.

**Spec:** `docs/editor-review-2026-12-20.hu.md`, „### Térkép” rész (5 pont), és H8 (már kész).

## Global Constraints

- A mentett formátum nem változik (RuleProject, jelenetfájl).
- A `ForesTycoon.Editor` projektben nincs nullable környezet.
- Minden felületi szöveg magyar. A betűkészletből hiányzik a „●”, „▾” és „⋯” jel.
- Nincs új függőség. Az oldalkontextus delegátumot kap.
- A teljes (~20 perces) tesztsort nem futtatjuk, csak célzott `--filter` futásokat.

## Review Focus

1. Erdőmód váltásakor a félbehagyott ecsetvonás és a részletrajzolás megszakad, nem marad aktív festés.
2. Rögzített jelenetnél a Pályabeállítások egy mondatot mutatnak, de a pálya neve továbbra is szerkeszthető.
3. Kijelölés eszközzel kattintva nem épül út, csak kijelölődik a csempe. Az eddigi útépítő tesztek (`EditorRailwayTests`) változatlanul zöldek.
4. A 0 sugarú ecset egyetlen csempét fest, és a körvonala is egy csempe. A pálya szélén a körvonal nem lóg ki a térképről.
5. A „Tesztvilág” fül műveletei (saját üzem, sarang, telephely) nem kerülnek a jelenetbe.

---

### Task 1: Csoportosított rétegek, csak nézet hivatkozással

**Files:** Modify `MapEditorView.cs`, `EditorPageContext.cs`, `RuleEditorView.cs`. Test: `EditorArchitectureTests.cs`.

**Interfaces:** Produces `static bool MapEditorView.Editable(MapLayer)` and `EditorPageContext.OpenRule` (`Action<string>`, optional, default null).

- [ ] Write `EditableLayersAreSoilReliefZonesWaterForestAndTracks`. Editable: Soil, Elevation, Zones, Water, Forest, Tracks. View only: Biomes, Ground, GroundWater, Trafficability.
- [ ] Watch it fail.
- [ ] Implement:
  - Two sections, „Szerkeszthető” and „Csak nézet”.
  - Order: Talaj, Domborzat, Magassági övek, Víz, Erdő, Utak és épületek; then Biom, Felszín, Talajvíz, Járhatóság.
  - A view-only layer gets a `›` link in the right panel: Biom and Felszín → Biomok, Talajvíz → Talajtípusok, Járhatóság → `OpenRule("trail.trafficability")`.
- [ ] Run the test, then commit.

### Task 2: Összecsukható Pályabeállítások, a festés törlése a rétegnél

**Files:** Modify `MapEditorView.cs`.

- [ ] Implement the „Pályabeállítások” collapsing header: név, méret, seed + Generálás, domborzat + Lankás dombok.
  - Captured scene: one sentence instead of the disabled fields, plus the name field.
- [ ] Move the „N festett … · törlés” rows into each layer's right panel:
  - Talaj: soil paint.
  - Domborzat: height paint.
  - Erdő (Festés mód): forest paint and felling.
  - Víz: springs.
- [ ] Check visually with the smoke test (`world-map-soil`, `world-map-water`), then commit.

### Task 3: Ecset sugara csempében, valódi körvonal

**Files:** Modify `MapEditorView.cs`. Test: new `EditorMapBrushTests.cs`.

**Interfaces:** Produces `internal static IEnumerable<int> BrushTiles(int column, int row, int radius, int columns, int rows)`. It uses the disc test of today's `ExtendStroke` (`dc²+dr² ≤ r²+r`).

- [ ] Write the tests:
  - `ARadiusZeroBrushPaintsOneTile`.
  - `ABrushAtTheEdgeStaysOnTheMap`.
  - `ARadiusTwoBrushIsADiscNotASquare`: 21 tiles, corners excluded.
- [ ] Watch them fail.
- [ ] Implement:
  - `ExtendStroke` uses `BrushTiles`.
  - The hover outline draws each brush tile (translucent fill, plus a frame around the disc).
  - The slider becomes „Sugár”, 0–5, „%d csempe”. It is stored as `BrushSize = radius + 1`, so the saved UI default is unchanged.
- [ ] Run the tests, then commit.

### Task 4: Erdő módválasztó

**Files:** Modify `EditorUiState.cs`, `MapEditorView.cs`, `MapEditorView.TreeHistory.cs`. Test: `EditorMapBrushTests.cs`.

**Interfaces:** Produces `enum ForestMode { Paint, Parcels, Trees, Thinning }` and `MapUiState.ForestMode`. It replaces `inspectParcels`, `inspectTrees` and `MapUiState.ThinningTrial`.

- [ ] Write `SwitchingTheForestModeCancelsAHalfDrawnStroke`.
- [ ] Watch it fail.
- [ ] Implement:
  - Four radio buttons at the top: Festés, Erdőrészletek, Egyes fák, Gyérítési próba.
  - On change: `CancelMapGesture()`.
  - `painting` is only true in the Paint mode.
- [ ] Run the test, then commit.

### Task 5: Utak két fülön, Kijelölés az alapeszköz

**Files:** Modify `EditorUiState.cs`, `MapEditorView.Structures.cs`. Test: `EditorRailwayTests.cs` (new fact).

**Interfaces:** `StructureTool.Select` becomes the first enum value, so it is the default. Produces `MapUiState.TracksTab` (0 = Kezdőpálya, 1 = Tesztvilág).

- [ ] Write the tests:
  - `TheMapOpensWithTheSelectTool`.
  - `ClickingWithTheSelectToolSelectsATileAndBuildsNothing`.
- [ ] Watch them fail.
- [ ] Implement:
  - Tab bar. **Kezdőpálya**: the tools (Kijelölés first), the rail tool and the saved list.
  - **Tesztvilág**: the „Csak a tesztvilágban” actions, telephely, üzemek and „Nem épült meg”, with one sentence: „Ami itt történik, nem mentődik.”
  - With Kijelölés, a canvas click sets `selectedTile`.
- [ ] Run the tests, then commit.

### Closing

- [ ] Targeted tests: `EditorMapBrush`, `EditorRailway`, `EditorArchitecture`, `EditorHistory`, `ThinningTrial`/`Compartment` (if there is a filter), plus the stage 6a set.
- [ ] Run the smoke test and look at `world-map-*`.
- [ ] Run a fresh whole-branch review.
- [ ] Update the status line of the review doc: 6b done.
