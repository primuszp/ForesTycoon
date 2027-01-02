# Verseny a két erdészet között Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A versenypályán van tétje a versengésnek: közös piac, birtokérték, győztes a 25. évben, csőd és három fokozat.

**Architecture:** A verseny szabályai a `SimulationWorld` részei (`World/Contest.cs`); évzáráskor mindkét birtok értéke bekerül az `Estate.Worth` listába. A piac kerete a pályafájl `default.gameplay.industry.demand` gráfja. A fokozat a `ComputerForester.Level` mező. A felület (`App/Viewport.Contest.cs`) csak olvas.

**Tech Stack:** C# / .NET 8, xUnit, ImGui.

**Spec:** docs/superpowers/specs/2027-01-01-konkurens-erdeszet-design.md (4. lépés)

## Global Constraints

- Teljes ár évi 30 m³-ig a két cégnek együtt, fölötte fél ár.
- Birtokérték: pénz + a földön álló fa nyers rönkára + a gépek és üzemek vételárának fele. Győztes a 25. év végén, utána tovább játszható.
- Csőd: két egymást követő évzárás a hitelkereten. A fokozat nem ad semmit ingyen.
- A régi Pályafutás és a régi mentések változatlanok. Ágon: `piac-es-rangsor`; push és beolvasztás nincs.

---

### Task 1: Piac, érték, csőd, győztes

- [x] Közös keret. Teszt: `ContestTests`.
- [x] Évenkénti érték, győztes, csődbe ment rivális feloszlatása, mentés és betöltés. Teszt: `ContestTests`.

### Task 2: Fokozatok

- [x] Kezdő, haladó, kemény; a fokozat a mentésben van. Teszt: `HowMuchLandARichForesterBuysDependsOnItsLevel`.
- [x] A kemény a hitelkeret feléig hitelből is vesz földet. Nélküle a próbákban 25 éven át ugyanazt tette, mint a haladó.

### Task 3: Felület

- [x] Rangsor ablak (L), hírek az erdőnaplóban, sor és végeredmény az éves kártyán, fokozat az új játék lapján.

### Task 4: Közben talált hibák

- [x] Az útról letért kocsi örökre elzárta az utat, és utána egyik cég sem szállított. Nyolc perc után visszaáll a sávjába. Teszt: `RigCanReverseToRejoinItsGuideOnlyInsideClearedRoadSpace`.
- [x] 48×-os tempón összeomlott a játék, ha egy forgalmi szabály akkor ért véget, amikor az erdőnap számolása éppen félbe volt szakítva. Teszt: `AnEventRuleThatEndsDuringTheRefreshOfTheForestDayLeavesItAlone`.
- [x] Az új vágásra átálló vonszolóbrigád az erdőnap számolása közben is fát vágott a nyomáért. Most megvárja a nap végét. Teszt: `ANewOrderWaitsForTheLoadInHand`.

### Task 5: Ellenőrzés

- [x] 7 órás próbák (28 erdőév). A játékos helyén is gépi erdész (haladó) dolgozik; birtokérték a 24. év végén, ezer Ft-ban:

| a rivális fokozata | játékos helyén | rivális |
|---|---:|---:|
| kezdő | 37 025 | 24 210 |
| haladó | 34 077 | 26 520 |
| kemény | 30 599 | 29 572 |
| kemény, a játékos nem csinál semmit | 24 679 | 33 162 |

- [x] Teljes tesztkészlet: 3912 teszt. Négy teszt terhelt gépen időtúllépéssel vagy fájlzárral bukott; külön futtatva a három osztályuk mind a 79 tesztje átment.
- [x] A futó játékban 1280×720-on és 1600×1000-en: Rangsor a 24. év végén; egy szándékosan eladósított mentésből 48×-os tempóval a rivális csődje és a 25. év győztese.
