# Rivális erdészet a térképen Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A versenypályán a gép vezette Hegyaljai Erdészet a játékossal azonos feltételekkel dolgozik, és a két cég nem akad el tartósan egymás miatt.

**Architecture:** A pályafájl `career.rival` mezője adja a rivális nevét, földjét, telephelyét és rakodóját; a `ComputerForester` az `Estate.Forester` mezőben él, és minden világlépés után egy szeletet dolgozik. A döntései közben a saját birtoka nevében ad ki ugyanolyan parancsokat, mint a játékos.

**Tech Stack:** C# / .NET 8, xUnit, ImGui.

**Spec:** docs/superpowers/specs/2027-01-01-konkurens-erdeszet-design.md (3. lépés)

## Global Constraints

- Egyforma indulás: pénz, gépek, rakodó, fa (3%-on belül). Csalás nincs.
- A rivális gondolkodása képkockánként legfeljebb 1 ms.
- Ugyanaz történik mentés közben és betöltés után.
- Új járműmodell nincs. Ágon: `rivalis`; push és beolvasztás nincs.

## Review Focus

- Mentés a rivális félbehagyott körültekintése közben.
- A játékos a rivális gépére, rakodójára, üzemére kattint: név, parancs nélkül.
- Listák, kimutatások, riasztások csak a játékoséról szólnak.
- Elfogyott a rivális fája és pénze: nem áll le végleg.
- Régi pályák és mentések rivális nélkül változatlanok.

---

### Task 1: Dugók

- [x] Vonszoló, amely egy álló gép kerülése közben vár a rakodóállására, elengedi az előzősávot (`AwaitsBay`). Teszt: `ASkidderThatStopsForItsBayHalfwayRoundAMachineLetsTheTruckIn`.
- [x] Idegen telephely udvarán nem visz át szállítóút, ha van másik (`ForeignYardCost`). Teszt: `StemsAreDraggedRoundTheYardAndNotThroughIt`.
- [x] Két perc várakozás után a gép a fára vagy udvarra váró kocsi mellett is elcsúszik. Teszt: `AMachineGetsPastATruckThatWaitsForTimberBesideAnotherMachine`.

- [x] Az udvarán megfordulni kényszerülő gép egyszer áll ki a helyéről. Teszt: `AMachineThatFacesIntoItsYardTurnsRoundOnce`.

### Task 2: Rivális a világban

**Files:** `RuleFormula.cs` (`CareerStart.Rival`), `SimulationWorld.Scenario.cs`, `ComputerForester.cs`, `Estate.cs`, `Persistence/*`, `verseny.project.json`.

- [x] Föld: 44, 45, 52, 60; telephely (43,34), rakodó (41,38). A közös út vége makadám.
- [x] Körültekintés szeletekben; a legközelebbi út távolságtérképből jön. Teszt: `TwoForestersWorkSideBySide`, `TheRivalGoesOnTheSameWayAfterASave`, `TheCompetitionStartsOnAPartOfTheMap`.
- [x] Elvágott brigád hazahíváskor kisétál a géphez. Teszt: `PeopleCutOffInTheWoodWalkOutToTheMachineThatIsCalledHome`.
- [x] Csak megfizethető földet választ; ha elfogyott a fája, a hitelkeret feléből is vesz. Teszt: `TheForesterBuysLandWhenItsOwnIsFelled`.

### Task 3: Felület

**Files:** `Viewport.Land.cs`, `Viewport.cs`, `RoadNetworkPlan.cs`, a listákat rajzoló fájlok (`OwnMachines`, `OwnTrucks`, `OwnStacks`, `OwnDepots`, `OwnSites`, `OpenMills`).

- [x] Piros határ, név a telephely fölött, piros pont a gépeken, név kattintásra.
- [x] „Idegen föld” felirat az út és a nyom húzása közben.

### Task 4: Ellenőrzés

- [x] Teljes tesztkészlet: 3903 teszt. Három szerkesztős teszt a próbákkal terhelt gépen időtúllépéssel bukott, magában mindhárom átment.
- [x] 12 órás próba (48 erdőév) két gépi erdésszel, végleges dugó nélkül. Átadott fa:

| erdőév | játékos helyén | rivális |
|---:|---:|---:|
| 8 | 107 m³ | 104 m³ |
| 16 | 215 m³ | 214 m³ |
| 24 | 336 m³ | 233 m³ |
| 32 | 444 m³ | 296 m³ |
| 38 | 482 m³ | 340 m³ |

- [x] Ugyanez aszfaltos főúttal a 48. évben 575 és 398 m³, makadámmal 620 és 346 m³. Az aszfalt nem egyértelműen jobb, ezért a makadám marad.
- [x] A rivális gondolkodása: 81 000 szeletből 9 tartott 1 ms-nál tovább, a leghosszabb 5,4 ms.
- [x] Képek a futó játékból 1280×720-on, takarítás.

## A 4. lépésre marad

- A rivális a 18. és a 24. év között alig szállít: a távoli vágásról hosszan vonszol, és a rakodójánál sokat vár. A 38. év után nincs megfizethető szomszédos földje.
- Közös piac, rangsor, hírek, győztes, csőd, három fokozat.
- A földár és a nyers rönk bevétele kiegyenlíti egymást: a cégek a nyereséget a feldolgozásból várják. A 4. lépésben a piaci keret ezt élesíti.
