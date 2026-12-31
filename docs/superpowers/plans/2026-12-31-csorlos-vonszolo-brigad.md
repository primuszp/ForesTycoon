# Csörlős vonszoló és brigádja – megvalósítási terv

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A játékos egy kattintással a jelölt vágásba küldi a vonszolót, és háromfős brigádja a kijelölt fát egész törzsben a rakodóra termeli.

**Architecture:** A brigád (`SkidderCrew`) a `ForestMachine` része, a szimuláció lépteti, a mentés tartalmazza. A gép vezetése, kopása és forgalma a mostani marad; a bekötés, csörlőzés és lerakás új állapotgép. A rajz (`CrewRenderer`, `WinchLoad`) csak a közzétett állapotot jeleníti meg, és semmit nem dönt.

**Tech Stack:** .NET 8, C#, OpenTK, ImGui, xUnit. Figurák: Python + Blender (`bpy`) készítő.

**Spec:** [docs/superpowers/specs/2026-12-31-csorlos-vonszolo-brigad-design.md](../specs/2026-12-31-csorlos-vonszolo-brigad-design.md)

## Global Constraints

- Kötél hatóköre 45 m. Rakomány 7 m³, de egy törzs mindig megy. Óradíj 0,15 eFt/jármű-s, ár 3000 eFt.
- Géppel nyitott nyom: ingyenes, 0,3 kopással indul. Rajzolt nyom mellett nem nyílik új.
- Veszélyzóna: a dőlés felőli félkör, sugara famagasság + 5 m.
- Idők: döntés 9,2 s (2 × 4,6), dőlés 2,4 s, gallyazás 3 × 3,8 s, bekötés 6,4 s, vágás 4,2 s, behúzás 1 m/s, gyaloglás 1,4 m/s, fűrésszel 1,26 m/s, kötelet húzva 0,81 m/s. A `SkidderHandling` szorzó mindet gyorsítja, a gyaloglást nem.
- A készlet minden lépésben megmarad: vágás + gép + lerakott + sarang összege nem változhat 0,01 m³-nél többet.
- Ugyanaz a parancssor és mentés bitre ugyanazt adja (determinisztikus; `Random`, óra, képkockaidő nem használható).
- `CutLog` hossza legfeljebb 5 m marad; a törzs azonos `TreeId`-jű, egymás utáni darabok sora.
- Vásárolt modell nem kerülhet a repóba. A `man-*.glb` saját, kerülhet.
- Minden új szöveg magyar, a meglévő szövegek hangján. Kódmegjegyzés angol, egy sor, csak a miért.
- Commit csak Péter engedélyével. Commit-üzenet angol, társszerző-sor nélkül, és csak a feladat fájljai kerülnek bele (a munkafában 233 korábbi változás van).
- Teszt Windowson: `dotnet test ForesTycoon.Tests -c Release --filter "FullyQualifiedName~<osztály>"`. A teljes csomag kb. 19 perc, csak a 12. feladatban fut.

## Review Focus

1. **Óriás fa** (egy törzs > 7 m³): egyedül viszi ki, nem vár örökké. → 7. feladat
2. **Elérhetetlen vágás** (víz között): a parancs magyarázattal elutasít, félbehagyott nyomot nem hagy. → 2. feladat
3. **Munka közben elbontott nyom vagy rakodó:** a gép okkal vár, helyreállítás után folytatja. → 9. feladat
4. **Másik gép elviszi, vihar ledönti vagy elpusztul a kiszemelt fa:** a favágó újat választ. → 4. feladat
5. **48× tempó és mentés séta közben:** ugyanaz az eredmény, mint megszakítás nélkül. → 9. feladat

## Fájlok

| Fájl | Szerep |
|---|---|
| Új `ForesTycoon.Simulation/World/Cargo/SkidderCrew.cs` | Adatok: brigád, ember, feladat, mentési rekord |
| Új `…/Cargo/ForestryLogistics.SkidderPlan.cs` | Célválasztás: vágás, álláspont, nyom, rakodó; parancs |
| Új `…/Cargo/ForestryLogistics.CrewWalk.cs` | Gyaloglás, kikerülés, veszélyzóna |
| Új `…/Cargo/ForestryLogistics.CrewFelling.cs` | Favágó |
| Új `…/Cargo/ForestryLogistics.Winching.cs` | Kötöző, behúzás, a vonszoló állapotgépe |
| Új `…/Cargo/ForestryLogistics.CrewLanding.cs` | Lerakás, darabolás |
| Új `ForesTycoon/Rendering/Scene/CrewRenderer.cs` | Emberek, gallyas törzs |
| `…/ForestMachineRenderer.cs`, `WinchLoad.cs`, `OwnSkidder.cs` | Kötelek és törzsek; az oszlop és csiga törlése |
| Új `ForesTycoon.Tests/SkidderCrewTests.cs` | Minden szimulációs teszt, saját pályaépítővel |

---

## A · Küldés és bejárás

### Task 1: Számok, adatok, mentés

**Files:** Create `SkidderCrew.cs`, `SkidderCrewTests.cs`. Modify `GameTuning.cs`, `ForestryLogistics.Machines.cs` (`SkidderCapacity`, `ForestMachine`), `LogisticsCheckpoint.cs`, `WorldCheckpointData.cs`, `WorldSaveData.cs`, `WorldSaveSerializer.cs`.

**Interfaces – Produces:**
```csharp
internal enum CrewRole : byte { Faller, Choker, Bucker }
internal enum CrewTask : byte { Aboard, Idle, Walk, Fell, Limb, HaulRope, Choke, StandClear, Unhook, Buck }
internal enum SkidderPhase : byte { ToStand, AwaitStems, Choke, Winch, ToLanding, Unhook, Finished }
internal sealed class CrewMember { CrewRole Role; CrewTask Task; PlanPoint At; double Yaw, Time; PlanPoint? Goal; ulong Stem; int Round; double Blocked; }
internal readonly record struct LyingStem(int Tile, ulong Id);
internal readonly record struct LandedStem(CutLog[] Pieces, PlanPoint Butt, PlanPoint Tip);
internal sealed class SkidderCrew { SkidderPhase Phase; int Stand = -1; CrewMember[] Members; List<LyingStem> Choked; double Winched; List<LandedStem> Landed; }   // Members: Faller, Choker, Bucker
ForestMachine.Crew            // null, ha nem vonszoló
Tune.SkidderRope              // "Vonszoló: a kötél hatóköre", m, 45, 10..120
```
`SkidderCapacity` alapérték 7, `SkidderHourCost` 0,15. A vágás a meglévő `ForestMachine.Site`, a rakodó a meglévő `Destination`.

- [ ] **Step 1: Tesztek.** Pályaépítő `Build(bool trail, int thinning = 0)` a `FleetTests.Build` mintájára (út `u` irányban, tölgyes, malom, telephely, vonszoló).
  - `NewNumbersOfTheSkidder`: `Capacity == 7`, `Tuning[Tune.SkidderHourCost] == .15`, `Tuning[Tune.SkidderRope] == 45`, vételár 3000.
  - `ACrewSurvivesASave`: kitöltött brigád (minden mező nem alapértékű) → `Capture` → JSON → `Restore` → `Capture`, a két JSON azonos.
  - `AnOldSkidderOrderIsPutDownAndGoesHome`: sarang→sarang megbízású, 2 m³-rel megrakott vonszoló `Crew = null` mentésből betöltve, 300 s után `AtHome`, a 2 m³ a célsarangon, `Status` tartalmazza: „új munkarend”.
- [ ] **Step 2:** Futtatás, várt: fordítási hiba.
- [ ] **Step 3: Megvalósítás.** `ForestMachineCheckpoint` új, elhagyható mezője `SkidderCrewCheckpoint Crew`. `CurrentRuntimeRulesVersion = "forestycoon-simulation/2026-12-31.1"`, és a `(21, "…/2026-12-28.2")` pár felkerül az átalakítható régi mentések közé. Régi megbízásnál a meglévő `HomeRequested` út fut végig. A régi rakodási ciklus kódja a betöltött rakomány lerakásáig marad.
- [ ] **Step 4:** Zöld. Ezen kívül `FleetTests`, `HaulEconomicsTests`, `WorldSaveSerializerTests` is: az `ASkidderHaulsLikeAForwarder…` teszt törlendő (megszűnt munkarend), a `HaulEconomicsTests` rakományhatára 7 m³-hez igazodik.
- [ ] **Step 5:** Commit (ha engedélyezett): `Add the skidder crew's data and save format`

### Task 2: Célválasztás

**Files:** Create `ForestryLogistics.SkidderPlan.cs`. Modify `CrewDispatch.cs` (`UpperLandingWork`), `SimulationWorld.CommandWork.cs`.

**Interfaces – Produces:**
```csharp
internal sealed record SkidderPlan(string Problem, HarvestSite Site, int Stand, int[] NewTrail, int Landing, bool NewLanding);
internal IEnumerable<int> PlanSkidderWork(ForestMachine machine, int tile, WorkResult<SkidderPlan> result);   // csak olvas
internal IEnumerable<int> BestStandWork(HarvestSite site, int from, WorkResult<int> result);                   // -1: nincs nyom a kötél hatókörén belül
internal Func<int, int, WorkResult<int[]>, IEnumerable<int>> OpenTrail { get; set; }                           // a világ adja: jelölés + sávtisztítás
```
Szabályok, amelyeket a tesztek nem döntenek el:
- Álláspont csak nyomcsempe lehet, út nem. A legtöbb elérhető jelölt térfogat nyer, holtversenyben a rövidebb út, majd a kisebb csempeszám.
- Ha nincs ilyen, a nyom a vágás hálózathoz legközelebbi fás csempéjéig nyílik. A jelölteket közelség szerint próbálja, az első összefüggő nyer.
- A rakodó az a hely, ahol a nyom útba torkollik: a meglévő `UpperLandingWork` keresése, amely sarang helyett csempét kap. Új rakodónál előbbre való, ahol az út mentén a szomszéd csempe is fa nélküli.

- [ ] **Step 1: Tesztek.**
  - `ADrawnTrailIsUsedAndNoneIsOpened`: `NewTrail` üres, `map.IsSkidTrail(Stand)`.
  - `WithoutATrailThePlanReachesTheStand`: `NewTrail` nem üres, utolsó eleme a vágásban van, és a terv után `SkidTrailCount` változatlan (csak olvas).
  - `AnUnmarkedForestIsRefused`: `Problem == "Előbb jelöld ki vágásra."`
  - `AStandBehindWaterIsRefused`: `Problem` tartalmazza: „nem lehet nyomot nyitni”, `Stacks` és `SkidTrailCount` változatlan.
  - `TheStandWithMostTimberInReachWins`: két nyomcsempe, 2 és 6 jelölt fával 45 m-en belül → a második.
- [ ] **Step 2:** Bukik. **Step 3:** Megvalósítás. **Step 4:** Zöld, `CrewDispatchTests` is.
- [ ] **Step 5:** Commit: `Plan where a skidder works`

### Task 3: Parancs, kijutás, felület

**Files:** Modify `ForestryLogistics.SkidderPlan.cs`, `SimulationWorld.CommandWork.cs` (`SendVehicle`), `Viewport.Orders.cs`, `Viewport.Hud.cs`, `Viewport.TimberHaul.cs`, `ForestryLogistics.Orders.cs`, `ForestryLogistics.Machines.cs` (`Working`, `UpdateMachinesWork`), `ModelsInPlayPreview.cs`.

**Interfaces – Produces:**
```csharp
internal IEnumerable<int> AssignSkidderWork(ForestMachine machine, int tile, WorkResult<bool> result);
private IEnumerable<int> UpdateSkidderWork(ForestMachine machine, double dt);   // a Winching.cs-be költözik a 7. feladatban
internal static string SkidderStatus(ForestMachine machine);                    // a géplap szövege a spec szerint
```
A parancs a meglévő `SendVehicle` marad: `A` gép, `B` a vágás csempéje, `C` 0. `Working` igaz, ha `Skidder && Site != null`. A belső `AssignForwarder` a vonszolóra a 12. feladatig megmarad, mert a szerkesztő és a próbapálya addig azt hívja; a játékos parancsa már nem éri el.

- [ ] **Step 1: Tesztek.**
  - `OneClickSendsTheSkidderToTheStand`: `QueueSendVehicle(id, tile, -1, false)` után 200 s-on belül `Tile == Crew.Stand`, `Phase == AwaitStems`, favágó és kötöző `Task != Aboard`, helyük 6 m-en belül a géptől.
  - `ATrailItOpenedStartsWorn`: minden új csempén `GetSkidTrailWear >= .3f`, `Expenses` változatlan.
  - `ASkidderNoLongerTakesAStack`: sarangra küldve `Working == false`, `Status == "Előbb jelöld ki vágásra."`; a fuvarlista vonszolót nem kínál.
  - `StatusTextNamesTheWait`: `AwaitStems` alatt „Döntésre vár · 0/…”.
- [ ] **Step 2–4:** Bukik, megvalósítás, zöld. A célzó egy kattintásos, a jelölt vágások világítanak, a `NewTrail` szaggatott útvonal, a rakodó jelölve.
- [ ] **Step 5: Kép.** A `ModelsInPlayPreview` új sorai: `fell u v u v` (vágás jelölése), `send u v` (vonszoló oda). Film: a gép kimegy és megáll. Elfogadás: a gép a nyom sávjában áll, fába nem lóg.
- [ ] **Step 6:** Commit: `Send the skidder into a marked stand with one click`

---

## B · Favágó

### Task 4: Gyaloglás és döntés

**Files:** Create `ForestryLogistics.CrewWalk.cs`, `ForestryLogistics.CrewFelling.cs`. Modify `ForestryLogistics.TimberContacts.cs`.

**Interfaces – Produces:**
```csharp
private bool Walk(ForestMachine machine, CrewMember man, PlanPoint goal, double dt);           // igaz, ha odaért (0,15 m)
internal bool FallIsSafe(PlanPoint stump, double angle, double height);                        // minden gép és minden brigád
private IEnumerable<int> UpdateFallerWork(ForestMachine machine, double dt);
internal IEnumerable<LyingStem> ReadyStems(ForestMachine machine);                             // fekszik, legallyazva, hatókörben, nem foglalt
```
Szabályok:
- Séta: egyenesen a cél felé; ha a következő 1 m foglalt (állófa sugara + 0,35 m, gép 1,8 m, ember 0,5 m, fekvő törzs a sajátja kivételével), ±15°-onként a legkisebb eltérés, a megkezdett oldalt megtartva. 10 s elakadás után átmegy.
- A favágó a fa törzsétől `0,63 m + sugár` távolságra, a dőlés iránya mögül balra áll: ehhez készült a `fell` mozdulat.
- Fa választása: jelölt, hatókörben, nem foglalt, a legközelebbi, amelynek van biztonságos iránya. A 36 irányból először azok jönnek, ahol a törzs egyik vége a gép felé néz (±30°). Korona- és úttiltás a `FindClearFall` szerint; annak közös magja kiemelendő, a processzor viselkedése nem változhat.
- Ha egy fának sincs iránya, és a gép áll, a gép egy csempét hátrál a nyomon (`Stand` megmarad), majd visszatér.
- Gallyazás a törzs felső felén három egyenlő helyen. Félbehagyott gallyazás után a törzs kész törzsnek számít.
- Legfeljebb két rakománnyal dolgozik előre. Az idény- és ellátásszabály a processzoré (`CampOpen`, `ConsumeCampRation`, `access.Serves`).

- [ ] **Step 1: Tesztek.**
  - `TheFallerFellsAndLimbsTheMarkedTrees`: 600 s után legalább 2 `ReadyStems`, jelöletlen fa egy sem dőlt ki.
  - `NobodyStandsWhereATreeFalls`: minden döntés pillanatában minden ember és gép kívül van a félkörön (sugár = magasság + 5).
  - `ATreeBesideTheMachineIsStillFelled`: egyetlen jelölt fa 6 m-re a nyomtól → kidől, a gép előtte hátrált.
  - `AVanishedTreeIsReplacedByAnother`: a célfa törlése séta közben → új `Stem`, nincs kivétel, nincs megállás.
  - `TheFallerWalksRoundTrunks`: végig ≥ sugár + 0,3 m minden állófától, képkockánként ≤ 1,4 m/s × dt.
  - `ThinningLeavesUnmarkedTrees`, `OutOfSeasonHeWaits` (szöveg: „Idényen kívül szünetel”).
- [ ] **Step 2–4:** Bukik, megvalósítás, zöld; `GroundTimberTests`, `MachineContactTests`, `CrewDispatchTests` változatlanul zöld.
- [ ] **Step 5:** Commit: `Let a faller work ahead of the skidder`

### Task 5: Mozdulatok a földön fekvő törzshöz

**Files:** Modify a készítőben (`own\ember_proba\keszito`): `munkak.py`, `kellek.py`, `gyart.py`. Kimenet: `own\models\man-*.glb`, `ForesTycoon/Assets/Models/man-*.glb`, `mozgasok.json`.

A `limb` és `buck` most 0,42 m magas törzshöz készült, a játékban a törzs a földön fekszik. `TREES`: `limb.z = .20`, `buck.z = .20` (középvonal). A `fell` és `choke` marad.

- [ ] **Step 1:** Új magasságok, a testtartás keresése magától mélyebbre megy. Új mozdulat a darabolónak: `unhook` = a `choke` visszafelé, 3,2 s.
- [ ] **Step 2:** `python3 metsz.py ki/man-faller.glb` → a `limb` és `buck` sorban legfeljebb 20 mm. `python3 meres.py` → csúszás 0, záródás 0 cm. A lánc a törzset éri: a vezetőlap alja a `buck` 0,7-es fázisában legfeljebb 3 cm-re a talajtól. A figura nem igazodik a törzs vastagságához: 0,12–0,30 m sugárnál a lap legfeljebb 10 cm-rel tér el, ezt `shortcut:` jelöli.
- [ ] **Step 3:** Közeli kép (`nezd.py`), majd másolás. A régi változat az `elozo\magas_torzs` mappába.
- [ ] **Step 4:** Commit: `Add the crew figures`

### Task 6: Emberek és gallyas törzs a képen

**Files:** Create `CrewRenderer.cs`. Modify `ForestMachineRenderer.cs`, `SimulationWorld.Publication.cs`, `Viewport.Loading.cs`, `Viewport.Audio.cs`.

**Interfaces – Produces:**
```csharp
internal readonly record struct CrewPose(CrewTask Task, PlanPoint At, double Yaw, double Time, ulong Stem, int Round);
CrewMember.Presentation : Presented<CrewPose>
internal static (string Clip, bool Loop) CrewRenderer.ClipOf(CrewRole role, CrewTask task);
```
Fűrésszel jár a favágó és a daraboló (`walk-saw`), a kötöző `walk`, kötéllel `haul`. A séta mozdulatideje a megtett útból jön, nem az órából, így a talp nem csúszik. Feladatváltásnál 0,2 s átmenet. 0,5 m-nél kisebb képmagasságtól lefelé (kb. 12 képpont) nem rajzolódik.

- [ ] **Step 1: Tesztek.** `EveryTaskOfEveryRoleHasAClip` (a glb-ben létező név), `AMissingFigureLeavesTheWorkRunning` (fájl nélkül nincs kivétel).
- [ ] **Step 2–3:** Megvalósítás. A dőlő és gallyas fa a meglévő `HarvestedTree`; a gallyazott hossz a favágó `Round` és `Time` értékéből jön. A processzor fűrészhangja a favágónál is szól.
- [ ] **Step 4: Film** közelről: döntés, dőlés, gallyazás. Elfogadás: a lap a törzset éri, a talp a talajon, senki nem lóg fába.
- [ ] **Step 5:** Commit: `Draw the crew at work`

---

## C · Kötöző és csörlő

### Task 7: Bekötés, behúzás, vonszolás

**Files:** Create `ForestryLogistics.Winching.cs`. Modify `ForestryLogistics.Machines.cs`, `RigPresentation.cs`, `TimberFrames.cs`, `ForestryLogistics.TrailManners.cs`.

**Interfaces – Produces:**
```csharp
internal List<LyingStem> ChooseLoad(ForestMachine machine);                        // Capacity-ig, de legalább egy
private bool WinchStep(ForestMachine machine, double dt);                          // Crew.Winched 0..1
internal static IEnumerable<ArraySegment<CutLog>> Stems(CutLog[] pieces);          // azonos TreeId, egymás utáni Start
```
Szabályok:
- `AwaitStems` → `Choke`, ha a kész törzsek elérik a 7 m³-t, vagy a favágónak nincs több fája az álláspontról.
- A `ChooseLoad` előbb a szabad vonalban fekvőket veszi (0,4 m-en belül nincs állófa a kötél vonalában), azon belül a közelebbit.
- A kötöző egyszer húzza ki a kötelet, és törzsről törzsre jár. Utána 4 m-re félreáll, csak akkor indul a csörlő.
- A készlet a behúzás kezdetén kerül a földről a gépre (`ExtractTimberWork` + `CutLog.Feed`). A behúzás ideje a legtávolabbi törzs távolsága / 1 m/s.
- A vonszolás ellenállása, a barázda és az úti viselkedés a mostani; a `RoadContacts` a leghosszabb törzzsel számol.

- [ ] **Step 1: Tesztek.**
  - `AFullLoadLeavesForTheLanding`: `ToLanding` kezdetén `Cargo` 7 m³ alatt van, és még egy kész törzs nem férne bele; a teljes készlet ±0,01 m³.
  - `AGiantStemIsHauledAlone`: 9 m³-es törzs → `Cargo ≈ 9`, elindul.
  - `StemsStayWhole`: a `Stems` csoportjai hosszra (±0,05 m) egyeznek a földön feküdt törzsekkel.
  - `TheChokerStandsClearWhileTheWinchPulls`: `Winch` alatt ≥ 3 m a kötelek vonalától.
  - `TheFallerWorksWhileTheMachineIsAway`: `ToLanding` alatt nő a kidöntött fák száma.
- [ ] **Step 2–4:** Bukik, megvalósítás, zöld; `TrailMannersTests`, `FleetKinematicsTests` is.
- [ ] **Step 5:** Commit: `Choke, winch and skid whole stems`

### Task 8: Kötelek és egész törzsek a képen

**Files:** Modify `WinchLoad.cs`, `OwnSkidder.cs`, `ForestMachineRenderer.cs` (`DrawOwnSkidder`), `WinchLoadTests.cs`.

**Interfaces – Produces:** `WinchLoad.Advance(..., List<(Vector2 At, float Radius)> trunks)`; `WinchLoad.Piece` hossza a teljes törzs. Törlendő: `Piece.Block`, `Stem.Block`, az oszlop és csiga rajza.

- [ ] **Step 1: Tesztek.** `AStemSlidesRoundAStandingTrunk` (a 0,2 m sugarú fába legfeljebb 3 cm-re hatol, 10 s alatt megérkezik), `ALongStemReachesThePlate` (22 m-es törzs, 40 m-ről), a meglévő 6 teszt a csiga nélkül is zöld.
- [ ] **Step 2–4:** Megvalósítás: a szabad kötél vége a kötöző jobb keze; bekötött törzs a saját kötelén, lazán; behúzáskor a `Winched` szerint rövidül. Csak a kötelek sávjába eső 12 legközelebbi fa számít.
- [ ] **Step 5: Film:** kötélhúzás, bekötés, behúzás gyérítésben is, indulás.
- [ ] **Step 6:** Commit: `Pull whole stems in on their ropes`

---

## D · Rakodó

### Task 9: Lerakás, darabolás, továbbállás

**Files:** Create `ForestryLogistics.CrewLanding.cs`. Modify `ForestryLogistics.Winching.cs`, `ForestryLogistics.Stacks.cs` (`StackInUse`), `TimberFrames.cs`.

**Interfaces – Produces:**
```csharp
private bool UnhookStep(ForestMachine machine, double dt);
private void UpdateBucker(ForestMachine machine, double dt);      // darabonként Receive(Destination, …)
private IEnumerable<int> NextStandWork(ForestMachine machine, WorkResult<bool> found);
```
Szabályok:
- A gép a rakás mellett, az úttal párhuzamosan áll. Lerakni csak akkor rak, ha az előző rakomány már fel van darabolva.
- Leoldás törzsenként 3,2 s, a daraboló végzi; az első rakománnyal jelenik meg a gép mellett.
- Vágás 5 m-enként a tőtől; az utolsó darab a maradék. A darab a vágás végén kerül a sarangra.
- Teli sarangnál a fel nem fért darab a földön marad, a gép vár.
- Vágás vége: `BestStandWork` új álláspontja; ha nincs, új nyom; ha az sem, vége. Törzshöz nem köthető fát (`UnattributedTimber`) az utolsó forduló visz 5 m-es rönkként.
- Befejezés és hazahívás: a letett fát feldarabolják, az emberek 6 m-en belül felszállnak, a gép hazamegy.

- [ ] **Step 1: Tesztek.**
  - `AMarkedStandEndsOnTheLanding` (nyommal és anélkül): a sarang térfogata = a kijelöléskor mért jelölt térfogat ±0,05 m³ (+ a sáv fája), minden rönk ≤ 5 m, a `Site` kikerül a listából, a gép `AtHome`.
  - `AFullLandingStopsTheWorkAndEmptyingItGoesOn`: szöveg: „A rakodó megtelt, ürítésre vár”.
  - `ARemovedTrailIsExplainedAndRepairable`: a nyom elbontása vonszolás közben → `PathBlocked`; újrahúzás után befejezi.
  - `HomeRequestFinishesTheLoad`: hazahívás `Winch` alatt → a fa a sarangon, a gép otthon.
  - `EverySaveContinuesTheSameWork`: mind a 7 fázisban és séta közben mentés → betöltés → 60 s, a megszakítás nélküli és a visszatöltött világ JSON-ja azonos.
  - `FastForwardGivesTheSameWood`: 1× és 48× tempóval azonos számú szimulációs lépés után ugyanaz a mentés.
- [ ] **Step 2–4:** Bukik, megvalósítás, zöld.
- [ ] **Step 5:** Commit: `Buck the stems at the landing and finish the stand`

### Task 10: Rakodó a képen

**Files:** Modify `CrewRenderer.cs`, `ForestMachineRenderer.cs`.

- [ ] **Step 1:** Letett törzsek egyben, a vágás helyén résnyire nyílva. A levágott darab 1,5 s alatt a sarangbeli helyére gördül (`TimberStack.Seat`), forgása a megtett útból.
- [ ] **Step 2: Film** új és régi, szűk rakodón, teherautóval egyszerre. Elfogadás: a törzs nem lóg az útra és fába. Ha mégis, az 1. javítás a rakodóválasztás szabad sávja (Task 2), nem a rajz.
- [ ] **Step 3:** Commit: `Show the bucking at the landing`

---

## E · Beillesztés

### Task 11: Brigádgomb, két vonszoló, meghibásodás

**Files:** Modify `CrewDispatch.cs`, `Viewport.Hud.cs`, `ForestryLogistics.SkidderPlan.cs`, `CrewDispatchTests.cs`.

- [ ] **Step 1: Tesztek.**
  - `WithoutAProcessorTheOrderSendsTheSkidder`: a processzor törlése után a parancs a vonszolót küldi, a teherautó a rakodójára áll, `Status` tartalmazza: „vonszoló”.
  - `WithNeitherTheOrderNamesBothMachines`: „Nincs szabad processzor vagy vonszoló”.
  - `TwoSkiddersShareAStand`: nincs közös `Stem`/`Choked`, mindkettő visz fát, a vágás elfogy.
  - `ABrokenSkidderLeavesTwoLoadsAtMost`: elromlott gépnél a kész törzsek ≤ 2 × 7 m³ + egy törzs.
  - `AnotherMachineTakingTheStemsDoesNotStopIt`: a kiválasztott törzs eltűnik bekötés előtt → újraválaszt.
- [ ] **Step 2–4:** Bukik, megvalósítás, zöld. A `LandingAwaitsTruck` a vonszoló rakodóját is nézi.
- [ ] **Step 5:** Commit: `Let the crew order use a skidder`

### Task 12: Költség, teljesítmény, szerkesztő, dokumentáció

**Files:** Modify `HaulEconomics.cs`, `HaulEconomicsTests.cs`, `CurrentGameRules.cs`, `Catalog/current-game-rules.json`, `MotionTrial.cs`, `VehicleGeometryView.Motion*.cs`, `MotionTrialTests.cs`, `ForwarderCraneTests.cs`, `TrafficEstate.cs`, `README*.md`, `docs/erdei-daruk.hu.md`, `docs/vehicle-depot-design.md`, `docs/ismert-hibak.hu.md`.

- [ ] **Step 1: Mérés:** ugyanaz a vágás 2, 5 és 10 csempére, vonszolóval és processzor + forwarder lánccal; eFt/m³ és m³/óra. Cél: 5 csempéig a vonszoló nem drágább. Hangolható: `SkidderHandling`, `SkidderHourCost`. Ha a 0,15 változna, előbb szólni kell.
- [ ] **Step 2:** `HaulEconomics.Skidder(t, tiles)` = brigádidő + út. Teszt: a becslés a mérttől legfeljebb 25%-kal tér el. A szabálykatalógus újraírása a meglévő eszközzel.
- [ ] **Step 3: Szerkesztő:** a vonszoló fel- és lerakodási próbája a teljes bekötés–behúzás és lerakás–darabolás; a forgalmi próbapálya vonszolója vágásba megy.
- [ ] **Step 4: Teljesítmény:** `time` a jelenetben 10 látható brigáddal és nélkülük: különbség ≤ 3 ms.
- [ ] **Step 5: Teljes csomag:** `dotnet test ForesTycoon.Tests -c Release` → 0 hiba.
- [ ] **Step 6:** Dokumentáció; a `ismert-hibak` elavult vonszolós tételei törlődnek. Zárófilm a teljes munkáról.
- [ ] **Step 7:** Commit: `Balance and document the skidder crew`

A filmkockák minden film után törlődnek.
