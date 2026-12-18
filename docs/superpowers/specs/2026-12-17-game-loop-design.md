# Játékhurok és karcsú motor – terv

**2026. december 17. · `rail-stations` ág, 2216599 · jóváhagyásra vár**

A projekt C#/.NET. A terv a meglévő motorra és a szabályszerkesztőre épít. Két célja van:

- **zárt hurok:** a hálózat nyitja meg a földet, és a tél bevétele finanszírozza a nyarat;
- **egy motor egy szabálykészlettel:** a párhuzamos módok, másolatok és a szállított tesztkód eltűnik.

A számok forrása a kód és a `default.project.json`. A `[FELTEVÉS]` jelölésű értéket mérni kell.

---

## 1. A hurok

```
          ┌──────────── vegetációs idény (III–XI): KIADÁS ────────────┐
          │  út/vasút → részlet → telepítés → ápolás → gyérítés(nyár) │
 Évnyitó ─┤                                                           ├─ Vágási terv
 (III. 1.)│  ◄──────── a tél bevétele fedezi a nyár kiadását ───────  │  (XI. 30.)
          └──────────── vágási idény (XII–II): BEVÉTEL ───────────────┘
                 jelölés → döntés → kihordás → fuvar → üzem → eladás
```

| Réteg | Időlépték | A játékos kérdése | Meglévő rendszer |
|---|---|---|---|
| Hálózat | perc–hónap | Hová vezessek utat vagy vasutat? | `RoadNetworkPlan`, `RailNetwork`, útkopás |
| Részlet | év | Mit kezdjek ezzel a részlettel idén? | `StateOf`, `DueWork`, `StandForecast` |
| Idény | évszak | Mi fér bele a pénzből és az idényből? | `forest.*Season` gráfok, `EstateYear` |
| Piac | vágási idény | Melyik üzemhez vigyem a fát? | `TimberGrades`, `economy.sale`, üzemek |
| Rotáció | évtized | Most vágjak, vagy várjak vastagabb fára? | előrejelzés gyérítési ággal |

### Szabályok

1. **Csak úton vagy vasúton.** Épület, sarang, állomás és részlet csak *bekötött* helyen jöhet létre. A bekötés feltételei:
   - van bejárat: egy élszomszédos hálózati csempe (út, közelítőnyom vagy állomásvég);
   - a bejárat a hálózaton át elérhető erdészettől, erdészet nélkül a gépudvartól.
2. **A részlet a gazdálkodás egysége.** A részleten kívüli erdő nő, újul és ég, de parancsot nem kap. Ha útbontás miatt elvész a bejárat, a részlet `NoRoad` állapotba kerül, de nem szűnik meg.
3. **Két idény, a szabálygráfok szerint.** Az alapértékek a `ForestIndustryTests` szerint:

   | Munka | Hónapok |
   |---|---|
   | telepítés | III–V és IX–XI |
   | ápolás | V–VIII |
   | véghasználat | XII–III |

   A fuvar, az üzemek, a javítás és a tűzoltás egész évben fut.
4. **A pénz szab határt.** Ma a hitelkeret `Economy.UnlimitedCredit`: a kiadásnak nincs tétje, ezért a hurok gazdasági fele nem működik. Az új alapprojekt kezdőtőkét és véges hitelkeretet kap. Az előző tél bevétele dönti el, mennyit lehet ültetni.
5. **A kereslet tesz értelmessé egy döntést.** Új hook: `industry.demand` (bemenete `mill.kind`), évi m³ üzemfajtánként; a fajta dönti el a választékot. Az alapprojektben fűrészmalom 500, hőerőmű 800 m³/év `[FELTEVÉS]`. A kereslet fölötti rész ára az `economy.sale` gráfban a felére esik (`market.surplus` bemenet). Az éves átvétel március 1-jén nullázódik. Szerződés és ármozgás nincs; a papírüzem saját termelés, kereslete nincs.

### Döntési pontok

A hurok két kártyára épül. Mindkettő a meglévő Erdőnaplóban jelenik meg, eseményre, nem képkockánkénti lekérdezésre.

- **Évnyitó (március 1.).** Az `EstateYear` nullázásakor:
  - az előző év mérlege: bevétel, kiadás, m³, ha;
  - az évi célok;
  - az idei keret: egyenleg és hitelkeret.
- **Vágási terv (november 30.).** A bekötött, esedékes részletek listája:
  - becsült m³ választékonként, és melyik üzem veszi a keresletén belül;
  - a jelölés egy kattintás.

  A tél beköszöntekor (december 1.) részletenként egy naplósor: választékbecslés, kattintásra véghasználati kijelölés. Egy összesítő sor mondja meg, mennyit vesz még át teljes áron az egyes üzem. Gyérítés nem kerül a tervbe: annak erélyét a részletpanelen kell megadni.

Az idény sosem csak színnel jelenik meg, mindig ikon és felirat is jár hozzá.

### Gazdasági ritmus `[FELTEVÉS]`

A pacing-tábla a skill módszerét követi: előbb a számok, utána a kód. A cél egy erdőév mérlege az alapprojekt nyitópályáján.

| Tétel | Forrás | Érték |
|---|---|---|
| telepítés | `PlantingCostPerHa` | 1000 eFt/ha |
| ápolás | `TendingCostPerHa` | 150 eFt/ha |
| erdész bére | `ForesterWagePerHour` | 6 eFt/óra |
| tölgy ára | `BuiltinTimberPrice` (C#!) | 55 / m³ |
| kezdőtőke és hitelkeret | új | `[FELTEVÉS]`: egy év telepítési igénye |

A célérték: egy kezdő játékos az első telén annyi bevételt szerezzen, amennyi a következő nyár ültetésének 60–80%-át fedezi. A hiányzó részt hitel vagy jobb fuvarszervezés pótolja. A mérés a meglévő `--simulate-project` nyomkövetéséből jön, a `world.balance` havi mintáival. A hitelkeretet és a kezdőtőkét ebből kell beállítani, nem becslésből.

**Mérve (6. lépés).** A mérés a `--measure-estate-year` próbával készült a tölgyes-fuvar pályán. A próba két erdőévet játszik le a játék saját parancsaival: véghasználat, újratelepítés, ápolás.

- Egy gépsor (processzor, kihordó, rönkszállító) évente kb. 110 m³-t termel le, ez negyed hektár érett tölgyes. A szállított mennyiség kb. 95 m³/év.
- A régi szinten a gépek köbméterenként 69 eFt-ba kerültek: 30 eFt üzemanyag és 38 eFt javítás. Ez több, mint a tölgy ára (55 eFt/m³). A gyűjtés tehát veszteséges volt.
- A 6. lépésben a fogyasztás és a javítási díj a negyedére csökkent: a gépköltség 17,7 eFt/m³ lett, a bevétel 32%-a, a gépsor évi nyeresége kb. 3550 eFt.
- Az eredeti cél („az első tél bevétele a nyári ültetés 60–80%-át fedezi”) nem tartható: egy évnyi újratelepítés a nyereségnek csak kb. 8%-a. Helyette ez a cél: **egy gépsor 3 év alatt térül meg, és a kezdő hitel kb. 4 év alatt visszafizethető.**

**Téli vágás (a 6. lépés után).**

- A nyitó, a két tölgyes és a kettős gerinc pálya eddig „mindig nyitva” idénygráfokat hordozott a régi viselkedés kedvéért. Ezek kikerültek, így ezeken a pályákon az alapprojekt idényei érvényesek: a véghasználat XII–III. Az erdőév pálya saját naptára marad.
- Valódi idényekkel a régi tempó egy tél alatt csak kb. 33 m³-t adott. Egy egész téli részlethez kb. 18-szoros tempó kellett volna. A döntés: egy részlet 2–3 tél alatt fogyjon el.
- A tempó: a járműidő-szorzó 4-ről 20-ra nő (ennyivel gyorsabban mozognak a gépek a képernyőn), a döntés, a processzor lerakodása és a kihordó rakodása négyszeres. Egy gépsor így egy tél alatt kb. 170–200 m³-t termel le, évente kb. 230 m³-t szállít. A 1,34 ha-os tölgyes 3 tél.
- Az álló gép nem kopik: a `control.upkeep` gráfban parkoló gépre nincs kopás. Korábban a munkahelyre kijelölt, de idényen kívül váró gép egész nyáron kopott és javításra szorult.
- Az árszint ugyanazzal a módszerrel készült, mint a 6. lépésben. A gépköltség a bevétel kb. 30%-a (16,4 eFt/m³). A gépsor évi nyeresége kb. 8900 eFt, ez a 6. lépésbeli 2,5-szerese, ezért minden beruházás ára és a hitelkeret is 2,5-szeresére nőtt.
- A gépmechanikai tesztek (rönkciklus, markolás, járműóra) a régi tempót rögzítik maguknak (`ClassicPace`). Ezek a mechanikát vizsgálják, nem a játék tempóját.

| Tétel | Eredeti | 6. lépés | Téli vágás |
|---|---|---|---|
| processzor, kihordó, rönkszállító | 75 000 / 50 000 / 30 000 | 5000 / 3500 / 2000 | 12 500 / 8750 / 5000 |
| erdészet, erdész felvétele, tűzoltóautó | 30 000 / 9000 / 45 000 | 2000 / 600 / 3000 | 5000 / 1500 / 7500 |
| üzem | 10 000 | 10 000 | 25 000 |
| gépi fogyasztás (vágás, üres és rakott menet, daru), l/s | 1 / 0,5 / 0,8 / 0,35 | 0,25 / 0,125 / 0,2 / 0,09 | 0,5 / 0,25 / 0,4 / 0,18 |
| javítás alapdíja, kopásdíja, szervizdíj | 150 / 300 / 200 | 40 / 75 / 50 | 80 / 150 / 100 |
| járműidő; döntés; processzor-lerakodás; kihordó-rakodás | 4×; 1,2; 2; 1 rönk/8 s | változatlan | 20×; 4,8; 8; 1 rönk/2 s |
| hitelkeret | korlátlan | 15 000 | 37 500 |

A telepítés (1000 eFt/ha), az ápolás (150 eFt/ha) és az út (földút 70 eFt/csempe) ára nem változott.

---

## 2. Karcsúsítás

**Elv:** egy szabálykészlet, egy hozzáférés-szabály, egy panel feladatonként. A tesztkód a tesztprojektekben van, nem a játékban.

A két audit számai: kb. **3650 sor** tesztkód szállít a játékkal és a szerkesztővel, és kb. **1300 sor** törölhető vagy összevonható a motorban és a UI-ban. Ehhez jön a pályák másolt szabálykészlete.

### K1. Egy szabálykészlet: a pályák csak eltérést tárolnak

Mind az öt pálya `*.project.json` fájlja a 38 750 soros alapprojekt **teljes másolata**:

- `erdoev`: 39 716 sor;
- `kettos-gerinc`: 43 503 sor;
- `opening`: 39 458 sor;
- `tolgyes-fuvar` és `tolgyes-telepites`: egyenként kb. 38 700 sor;
- további másolat a `docs/references`-ben.

Egy alapszabály javítása így nem jut el a pályákra. Ez a legnagyobb párhuzamosság.

- A pályaprojekt `base: default` hivatkozást, és csak az eltérő hangolást, gráfot és küldetést tárolja.
- A betöltő összefésüli a kettőt. A szerkesztő mentéskor csak a különbséget írja ki.
- Átvételi próba: mind az öt pálya `--validate-project` és `--simulate-project` nyomkövetése bájtra egyezik a mostanival.

### K2. Egy játékmód

| Kapcsoló | C#-ágak | Döntés |
|---|---|---|
| `ForestryOfficeRequired` | 1 | törlés; sehol nem 1 |
| `ForestWorkReach` (0 = szabad játék) | 14 | törlés, az erdész hatótávja (`ForesterReachTiles`) veszi át |
| `SeasonalForestry` + HUD-kapcsoló (`Viewport.Hud.cs:900`) | 7 | törlés; az idény maga a hurok, a gráf dönt |
| a „szabad játék” ág erdészet nélkül (`SupervisionActive == false`) | 5 | a gépudvar számít erdészetnek |

Régi mentés betöltésekor, ha a kapcsoló 0 volt, a betöltő „mindig nyitva” idénygráfot ír a projektbe. Így a régi viselkedés a szerkesztőben is látszik.

Megvalósítva (4. lépés), a tervtől így tér el:

- A három kapcsoló, a `ForestAccess` és a HUD-kapcsoló törölve. A `Condition()` most `TerrainMap.ServiceCondition`.
- A gyérítés saját, szerkeszthető idényt kapott (`forest.thinSeason`). A beépített projektben ez a véghasználat hónapjai.
- Az átállítás a `RuleProject.UpgradeRetiredModes` dolga. Projekt, pálya és mentés betöltésekor fut, és a kulcsokat a végén törli:
  - ha a `SeasonalForestry` 0 volt: a telepítési, gyérítési és véghasználati idény, valamint a vágásforduló „mindig” lesz, az élelemadag 0;
  - ha 1 volt: a gyérítési idény az ápolási idény másolata (ha volt hatótáv), különben a véghasználaté. Így a régi mentés ugyanúgy fut.
- A beépített projekt idényhez kötött. A négy idény nélküli pálya (`opening`, `kettos-gerinc`, `tolgyes-*`) „mindig nyitva” gráfokat kapott. A nyomvonaluk változatlan, csak a projekt-revízió és a törölt kampók katalógussora más. Ha ezeket is idényhez kötnéd, töröld bennük a négy gráfot.
- Egy hozzáférési szabály maradt, a `MeasureAccess`:
  - Ha van erdészet, abból mér, az erdész hatótávján (`ForesterReachTiles`) belül.
  - Ha nincs erdészet, a gépudvarból mér, ép úton, hossztól függetlenül. A régi projektekben a betöltő 1-re állítja a hatótávot, ezért a gépudvarra nem vonatkozik.
  - Ha egyik sincs (régi szabad játék), elég az ép bejárat.
  - A kiértékelés részletenként történik, nem csempénként. A részlet nélküli csempe- és téglalaprendelést nem köti.
  - A felhagyott részlet vágásterületén a processzor addig vár, amíg az út meg nem javul.
- A kitermelés mindig rögzíti a kijelöléskor vágható fákat. A később telepített fa a következő vágásfordulóé.
- A gépudvar csak a hozzáférésben áll az erdészet helyén. A rendelés erdészet nélkül azonnali marad, a `SupervisionActive` továbbra is `Offices.Count > 0`.

### K3. Egy hozzáférés-szabály

Kilenc ellenőrzés helyett egy marad:

- A `ForestryOffices.MeasureAccess` marad, és a gépudvarra is kiterjed.
- A `ForestAccess` törlődik (51 sor + kb. 120 sor hívó). A statikus `Condition()` a `TerrainMap`-re kerül.
- Egy dokkfüggvény marad: `FindNetworkDocks(ids, roadsOnly)`, amely az állomásvéget is hálózatnak tekinti.
- Egy épülethely-ellenőrzés marad, `CheckBuildingSite(tile, kind, out reason)`, amely az editable `build.allow` gráfot hívja. Ezt használja:
  - a gépudvar, az üzem (ma nincs ellenőrzése), az erdészet, a sarang és az állomás;
  - a szerkesztő `BuildingFits` helyett;
  - a játék építési előnézete, amely ma zöldet mutathat ott, ahol az építés elbukik.
- A `DefineCompartment` bejáratot kér.
- A `LogisticsRules.NetworkCost` a gyári gráfot értékeli ki a projekt gráfja helyett: a projekt programjára kell kötni.

Megvalósítva (3. lépés), a tervtől így tér el:

- Nincs új `build.allow` gráf. A közös `BuildingSiteProblem` csak a helyet vizsgálja: lábnyom, út a lábnyomon, sarang, fa, munkaterület, út vagy állomásvég mellett. A meglévő, szerkeszthető `depot.allow` és `mill.placeAllow` gráf továbbra is építéskor dönt. Az előnézet a kirajzolás szálán fut, ott gráfot kiértékelni nem szálbiztos.
- A `ForestAccess` törlése a 4. lépésbe került, mert a `ForestWorkReach` kapcsolóhoz tartozik.
- A `NetworkCost` nem hiba: minden játékbeli útkeresés saját költséggráfot ad át, a beépített érték csak a paraméter nélküli `FindNetworkPath`-ban fut (diagnosztika, teszt).
- A bejáratot csak a játékos új részlete kéri. Mentésből és pályából a részlet úgy töltődik be, ahogy van.

### K4. Egy panel feladatonként

| Ma | Marad |
|---|---|
| részletparancsok: `Viewport.Compartments.cs:46-125` és `UI/CompartmentPanel.cs:90-226`, eltérő idény- és útszabállyal | `CompartmentPanel` |
| idénykijelzés háromszor, két hónapnév-táblával | `ForestYearSurvey.Seasons` + egy közös címkézés a `UI/`-ban |
| birtokcélok: játék és szerkesztő | `EstateGoals.Format` + egy sorwidget |
| „Erdészet” ablak a `Viewport.Hud.cs:875-930` sorokban, a napló másolata | törlés |
| egy 16×16-os mintabirtok háromszor felépítve (`OakHaulScenario`, `ForestYearScenario`, `PaperFreightProbe`) | `OakHaulScenario` a Diagnostics projektben |

Szabály: ablak csak `UI/*Panel` lehet, `(world, callbacks)` paraméterrel. A `Viewport` részosztályok csak elrendeznek.

Megvalósítva (5. lépés), a tervtől így tér el:

- Hogy egy részletparancs mikor adható ki és miért nem, azt egy helyen dönti el a `CompartmentPanel.Blocked`: elérés, a munka idénye, a szálalás nyugalmi ideje, örökerdőben a tarvágás. A terepi kártya és az „Erdőgazdálkodás” panel is ezt kérdezi, a letiltott gomb oka a buboréksúgó. A két felület elrendezése megmaradt; a kártya a gyors, a panel a részletes nézet.
- Egy hónapnév-tábla és egy idénycímke (`UI/WorkSeasons`) szolgál ki négy helyet: a kártyát, a naplót, a dátumot és a szerkesztő birtokpanelét. A célsor egy függvényből jön (`EstateGoals.Format`) a játékban és a szerkesztőben is.
- Az „Erdészet” ablak marad. Csak itt van a fűrésztelep-panel, a vágásterület élelmezése, a birtok pénzügye és a pufferzóna. Az idénysora ismételte a naplót, ez törlődött.
- A három mintabirtok nem másolat: három különböző szállított pályát építenek, csak az úthálózatuk közös. Az összevonás a pályákat írná át, ezért kimaradt.

### K5. A tesztkód kikerül a szállított programokból

- A `ForesTycoon.Desktop/Diagnostics/*` (1464 sor) átkerül a `ForesTycoon.Diagnostics`-ba. Ugyanígy a `Viewport.Capture.cs` (530), a `ForestPreviewWindow`, a `WildlifeHabitatReference` és a profilozók.
- A szerkesztő smoke- és benchmarkfájljai (kb. 1440 sor) a Diagnosticsba vagy a Tests projektbe kerülnek.
- Az öt próbakapcsoló a játékban és a szerkesztőben háromszor van meg. Egy `IViewProbe` marad, a Diagnosticsban.
- A `GameLauncher.Main` próbaparaméterei egyetlen opcionális probe-ra szűkülnek.
- A fejlesztői ablakok (`Viewport.Hud.cs:1173-1318`, `TerrainStudyView`) csak `DEBUG` fordításban maradnak.
- **Hiba, amit javítani kell:** a `tools/verify-oak-cycle.ps1` és öt dokumentum a játéknak `--verify-oak-cycle` kapcsolót ad. A játék ezt már nem ismeri, így az összehasonlító próba csendben csak megnyitja a játékot.

### K6. Halott kód és demó

- **Hivatkozás nélküli tagok:** `SnapshotPatch`, `InvalidateLocal`, `LivingTree`, `GetSharedTiles`, `CanWildlifeWalkAt`, `InsertNode`, `KindHelp`.
- **Csak tesztek hívják:** kb. 150 sor szinkron burkoló. A tesztek a `…Work` változatot hívják, a burkoló törlődik.
- **A demó központi raktár járműútja:** `VehicleSystem` Waiting/Loading állapotgép, `TimberCargoSystem`, `transfer.duration` hook, kb. 90 sor.
- **A no-op `SpawnVehicleCommand`:** csak régi naplókhoz kell. A visszajátszás kihagyja, a típus megszűnik.
- Az `artifacts/*/Program.cs` szkriptek privát mezőket olvasnak reflexióval: törlés.

### K7. Rejtett számok a projektbe

A következő értékek C#-ból a projektbe kerülnek, mert hangolhatónak kell lenniük, és a ritmustábla is ezekből számol:

- `BuiltinTimberPrice`;
- a javasló 6/120-as méretkorlátja és a termőhelyi küszöbei;
- a vasút költségszorzói;
- a szerelvény (12) és a teherautó (25) kapacitása.

### Nem vágjuk

| Elem | Miért marad |
|---|---|
| `RuleFormula`, `GameplayProgram` | egy kiértékelő két homlokzata, nem párhuzamos |
| `ForestCalendar` és `ForestWorkCalendar` | más a feladatuk: sebesség, illetve dátum |
| v0 klíma- és talajgenerátor, vízmodell 0–2 migráció | régi mentések és sok teszt használja |

---

## 3. Sorrend

Minden lépés külön commit, a teljes tesztkészlet zöld, a gyári pályák nyomkövetése egyezik.

| # | Lépés | Átvételi próba |
|---|---|---|
| 1 | K5 + K6: tesztkód ki, halott kód törlése | A játék és a szerkesztő Release fordítása a próbakapcsolók nélkül fut. A Diagnostics minden próbája megmaradt. A `verify-oak-cycle.ps1` valódi összehasonlítást végez. |
| 2 | K1: a pályaprojekt csak eltérést tárol | Mind az öt pálya nyomkövetése egyezik. Az alapgráf módosítása megjelenik a pályán. |
| 3 | K3: egy hozzáférés, egy épülethely-ellenőrzés | Üzem út nélkül nem épül. Állomásvég melletti részlet létrehozható. Az előnézet és az építés azonos eredményt ad. |
| 4 | K2: egy játékmód | Régi mentés azonos eredménnyel fut. Az új alapprojekt idényhez kötött. |
| 5 | K4: egy panel feladatonként | Ugyanaz a részlet a kártyán, a talajon, a naplóban és a szerkesztőben ugyanazt mutatja. |
| 6 | K7 + ritmusmérés, kezdőtőke és hitelkeret | Az első tél bevétele a mérés szerint a következő nyár 60–80%-át fedezi. |
| 7 | Évnyitó és vágási terv kártya, `industry.demand` | Márciusban megjelenik a mérleg, novemberben a terv. Kereslet fölött a gráf szerint csökken az ár. |

Az 1–5. lépés csak töröl és összevon. A 6–7. lépés adja a hurok hiányzó gazdasági felét, kevés új kóddal.

## Döntések

| Dátum | Döntés | Miért |
|---|---|---|
| 2026-12-17 | Egy játékmód; a régi viselkedés a projektben él, a kódban nem. | Minden 0/1 kapcsoló egy második motort tart életben. |
| 2026-12-17 | A pályaprojekt csak eltérést tárol. | Öt teljes másolat mellett az alapszabály javítása nem terjed. |
| 2026-12-17 | Véges hitelkeret az új alapprojektben. | Korlátlan pénz mellett az idényeknek nincs gazdasági tétje. |
| 2026-12-17 | A tesztkód kikerül a szállított programokból. | Kb. 3650 sor; és egy próba már most csendben rossz programot futtat. |
| 2026-12-17 | Az árszint a mért gépteljesítményhez igazodik; ritmuscél: a gépsor 3 év alatt térül meg, hitelkeret 15 000 eFt. | A régi áron a gyűjtés veszteséges volt, a beruházás pedig több száz évig térült volna meg. |
| 2026-12-17 | A vágás téli munka; egy részlet 2–3 tél; az álló gép nem kerül pénzbe. | Egy téli részlethez 18-szoros tempó kellett volna; a 2–3 tél ötszörös időszorzóval és négyszeres munkarátával elérhető. |
| 2026-12-17 | A `RuleCompiler` törlődik; egy szabályfuttató marad, a gráfértelmező. | Egy második motor, amelyet minden szabályváltozásnál két helyen kell karbantartani. |
| 2026-12-18 | A kereslet üzemfajtánként él, a többlet ára felére esik; a két kártya naplóbejegyzés, nem külön ablak. | A választékot az üzemfajta már meghatározza; a napló a meglévő eseményfelület, új ablak nem kell. |

## Nem célok és anticélok

- **Nem cél:** új naptár, időjárásfüggő idény, szerződéses piac, ármozgás, versenytárs, új jármű vagy épület.
- **Anticél:** egy régi mentés vagy gyári pálya másképp viselkedik, mint ma.
- **Anticél:** egy parancs más hozzáférés-szabályt használ, mint a többi.
- **Anticél:** új `if (tuningFlag)` ág a C#-ban egy szabálygráf helyett.
