# Forgalmi szimuláció és szállítás

A viszonyítási alap az [Eclipse SUMO](https://github.com/eclipse-sumo/sumo). Az összevetés a modellekre és a mérési módszerekre terjed ki. A Fenyves pályát a saját motor futtatja, a két programon azonos hálózattal végzett kalibráció még hiányzik. A szimulátorok kódja itt olvasási segédlet, a játék saját járműrendszerét használja.

## Mit kell mérni A és B között?

| Terület | SUMO és szakirodalom | ForesTycoon | Következő ellenőrzés |
| --- | --- | --- | --- |
| Hosszanti mozgás | A [követési modellek](https://eclipse.dev/sumo/docs/Car-Following-Models/index.html) megkülönböztetik a minimális rést és a követési időt. | A kamion a tényleges szerelvény kiterjedésével számol. A szolgálati személyautók és furgonok egyenes sorban az állóhelyzeti rést, a vezető jármű sebességét és a saját fékezési korlátjukat használják. A szerkesztőben az Állóhelyzeti rés és a Követési idő már állítható. | Az álló sor hossza, elindulási késedelem, sebességkülönbség és vészfékezések terhelten és üresen. |
| Csomópont | A [SUMO belső útjai](https://eclipse.dev/sumo/docs/Simulation/Intersections.html) az egyes manőverek útját írják le. | A játék közös csempékből, belépési vonalakból és a pótkocsi helyigényéből számít. Az egyenrangú helyzeteket a [négyirányú döntés](keresztezodesek.md) tárgyalja. | Üres kereszteződés foglalási ideje, kanyarodó szerelvény által lefedett terület, kijárat megtelése. |
| Rakodás és fuvar | A SUMO külön kezeli a [konténer útjának szakaszait](https://github.com/eclipse-sumo/sumo/blob/main/docs/web/docs/Specification/Containers.md). | A készlet és fogadóhely, a rakodó, az üres visszaút és a forduló helyigénye a játék része. A kiinduló készlet, a felrakott fa és az átvett köbméter külön mérőszám. | Rendelésenként indulás, sorban állás, kiszolgálás, átvétel és üres futás. A már úton lévő rakományt a mérési ablak elején külön kell venni. |
| Személyforgalom | A [közösségi közlekedés](https://eclipse.dev/sumo/docs/Simulation/Public_Transport.html) modelljében külön utasok, járatok és megállók vannak. | Az irodák között ingázó autó célba érését számoljuk, a terepi munkát külön kezeljük. Egy járműérkezésből az utasok száma nem állapítható meg. | Üléskapacitás, felszállás, várakozási idő és teljesített utazások személyenként. |
| Útválasztás | A [SUMO útvonaltervezése](https://eclipse.dev/sumo/docs/Simulation/Routing.html) időfüggő élköltséget és újratervezést is kínál. | Az elérhetőség, az út állapota és a szakaszonként [tanult késés](#tanult-útvonalválasztás) része a döntéseknek. | Menetidőbecslés útszakaszonként, kerülő csak tartós előny esetén. Miközben a kamion a csomópontban van, a foglalása maradjon érvényes. |
| Biztonság | A [SUMO SSM](https://eclipse.dev/sumo/docs/Simulation/Output/SSM_Device.html) az ütközésig hátralévő időt (TTC) és az azonos konfliktuspont egymás utáni használata közti időt (PET) is méri. | A Fenyves-próba a kamionok, pótkocsik és szolgálati autók ütközőtesteit ellenőrzi lépésenként. | Külön mérni a kis híján bekövetkezett ütközéseket és kiterjeszteni a páronkénti ellenőrzést a munkagépekre is. |

## Forráskód és tanulmányok

- [SUMO, MSVehicle.cpp](https://github.com/eclipse-sumo/sumo/blob/82ccecb8bcffde1c7af523a77c9fd25f7834f5db/src/microsim/MSVehicle.cpp#L3021-L3044) és [MSLink.cpp](https://github.com/eclipse-sumo/sumo/blob/82ccecb8bcffde1c7af523a77c9fd25f7834f5db/src/microsim/MSLink.cpp#L1185-L1206) a körkörös várakozást és a belépési szándékokat kezeli. Az [A/B Street döntési kódja](https://github.com/a-b-street/abstreet/blob/0964f29315820c91b171b585eb51e300164e9197/sim/src/mechanics/intersection.rs#L845-L880) a kérések újraértékeléséhez hasznos. [Dresner és Stone](https://www.cs.utexas.edu/~aim/papers/JAIR08-dresner.pdf) időben és térben foglalja le a kereszteződést.
- A [Godot Traffic Simulator C# követési kódja](https://github.com/AndreasBurbach/godot-traffic-simulator/blob/72555ef4018e87874180026c424c6e7c1f8d2994/simulation/DrivingModel/IdmCalculator.cs), a [megállási logika](https://github.com/AndreasBurbach/godot-traffic-simulator/blob/72555ef4018e87874180026c424c6e7c1f8d2994/simulation/Engine/SimulationEngine.cs#L102-L160), az [IDM képletei](https://traffic-simulation.de/info/info_IDM.html) és a [követésről szóló tanulmány](https://www.mtreiber.de/publications/ACC_TRC_final.pdf) segítenek a fékezés értelmezésében. A [MOBIL](https://mtreiber.de/publications/MOBIL.pdf) sávváltásnál a többi vezetőre kényszerített fékezést is értékeli. A játékban a szembejövők szabad úthossza további feltétel.
- [Coulter pályakövetése](https://publications.ri.cmu.edu/implementation-of-the-pure-pursuit-path-tracking-algorithm) a célpont és a kormányzás, a [Hybrid A* pótkocsis példája](https://github.com/ompugao/HybridAStarTrailer) a kis helyen végzett manőver tervezésének háttere. Az erdei utak sebességbecsléséhez lásd [Jackson és Sessions](https://trid.trb.org/View/288169), valamint [Simwanda és munkatársai](https://doi.org/10.5849/forsci.14-059) közleményét.
- A [korábbi járműterv](superpowers/specs/2026-12-27-jarmumozgas-es-forgalom-design.md) mellett a megvalósítás fő belépési pontjai a [közös elsőbbség](../ForesTycoon.Simulation/World/Vehicles/VehicleSystem.SharedRoad.cs), a [zónafoglalás](../ForesTycoon.Simulation/World/Vehicles/VehicleSystem.Claims.cs), a [rakodó](../ForesTycoon.Simulation/World/Vehicles/VehicleSystem.RightOfWay.cs), a [forduló](../ForesTycoon.Simulation/World/Vehicles/VehicleSystem.Clearance.cs) és a [szolgálati autó](../ForesTycoon.Simulation/World/Cargo/ServiceCar.cs).

## Megismételhető mérés

A projekt gyökeréből, a játékban használt modellkönyvtárral, új kimeneti mappában futtassuk.

```sh
dotnet run --project ForesTycoon.Diagnostics -c Release -- --mixed-traffic-estate artifacts/forgalom-proba
```

A [pályateszt](../ForesTycoon.Diagnostics/TrafficEstate.cs) az 1650. lépésnél ment és visszatölt. A `traffic.tsv` 150 lépésenként összesít, a `contacts.log` páronként és lépésenként rögzít. Azonos érintkezés több sor is lehet. A [várakozásmérés](../ForesTycoon.Diagnostics/TrafficMetrics.cs) a [SUMO TripInfo](https://eclipse.dev/sumo/docs/Simulation/Output/TripInfo.html) 0,1 m/s-os határát követi. A [SUMO QueueOutput](https://eclipse.dev/sumo/docs/Simulation/Output/QueueOutput.html) lassan guruló sort is mérhet, ezért az ottani sorhossz ettől eltér.

A `waits.tsv` egy sorban egy folyamatos megállást mutat. A hely és az akadály a megállás kezdetére vonatkozik. A kamionnál az érintett csempe, ennek hiányában az útszakasz kezdete szerepel, az autónál a jelenlegi csempe. A −1 ismeretlen vagy hiányzó adat. A folyamatban lévő megállás megfigyelt része is beleszámít. A rakodási, ürítési, munkavégzési és megfordulási fázis kimarad. A telephelyi összeg a fuvar közben félreállított kamionokra vonatkozik. A konzolon a p95 legalább egy másodperces megállásokból készül, a teljes várakozás járműmásodpercben értendő. A `shuttleArrivals` mindkét irány érkezéseit számolja.

### Mentett forgalom visszamérése

Az alábbi próba a 12 malmos Fenyves pálya 1650. lépésben készített mentéséből indul. A bemeneti mentést változatlanul hagyja. A második útvonal egy új kimeneti mappa legyen.

```sh
dotnet run --project ForesTycoon.Diagnostics -c Release -- --replay-mixed-traffic-estate artifacts/forgalom-proba/fenyves.json artifacts/forgalom-visszameres
```

A 18 000. lépésig tartó visszajátszás négyszeres járműidővel 36 perc 20 másodperc a közlekedésben. A `traffic.tsv` utolsó oszlopa a világ létrehozása óta átvett fa mennyisége. A konzolon a `deliveredDuringRun` csak a mérési időszakban beérkezett fát jelenti. A két adat különbsége a mentésben már leszállított mennyiség. A példa az első parancs által készített mentést használja. Eltérő rakodási szabályok mellett az eredmények külön mérési sort alkotnak.

### A rakodási idők hatása a teljesítménypróbára

A régi Fenyves mentés saját szabályokat hordoz. A két mérési sor összevetésekor ugyanazt a mentést, modellkészletet és időablakot kell használni. A [kis próbapálya tesztjeiben](../ForesTycoon.Tests/RoadTrafficTrackTests.cs) a mennyiséghez kötött két eredeti próbához a felrakás 32, a lerakás 12 másodperc. A korábbi küszöbök és mérési idők változatlanok. Az új alapbeállítással egy tele szerelvény két kiszolgálása összesen 100 másodperc. Ezzel külön is lefutnak a próbák kétszeres mérési idővel és ugyanazokkal a köbmétercélokkal. Az eredmény így a fuvarok folytonosságát igazolja, az azonos idő alatti teljesítmény összevetésére a kétféle küszöbteszt önmagában nem alkalmas. A 12 és 20 kamionos tartós tesztek az aktuális darusebességgel, az eredeti időablakokkal ellenőrzik mindkét üzem ellátását, a famérleget és a szerelvények érintkezését.

## Fenyves mérési eredményei

A pálya 64 × 64 csempén 792 útcsempét, 12 üzemet és 48 kamiont tartalmaz. A próbában 26 szolgálati autó és furgon mozgott, 9 munkagép dolgozott. A fő összehasonlításhoz ugyanazt a mentést töltöttük be ugyanazokkal a járműméretekkel. Az első 313,1 m³ már a mentésben szerepel. A korábbi várakozási adatok lépésenként naplózott, három tizedesre kerekített sebességből származnak, ezért közelítő értékek. Az új mérés a motor teljes pontosságú értékét használja.

| A 1651–18 000. lépésben | Korábbi | Javított |
|---|---:|---:|
| A mérés alatt átvett fa | 5411,9 m³ | 5886,4 m³ |
| Legalább 1 másodperces megállások 95. percentilise | 54,4 s | 42,5 s |
| Legalább egyperces megállások | 91 | 51 |
| Leghosszabb megállás | 345 s | 154,9 s |
| Telephelyi sorban várakozó kamionok összesen | 8363 s | 7495 s |
| Úton várakozó kamionok összesen | 19 639 s | 15 421 s |
| Várakozó személyautók és furgonok összesen | 9925 s | 8648 s |
| Megkezdett előzések az autóforgalomban | 62 | 40 |
| Érintkező közúti járműpárok lépésenként összegezve | 0 | 0 |

A javított próbában 361 irodaközi járműérkezés történt. Az előzések száma csökkent. Ebből önmagában nem következik, hogy az előzési lehetőségek vagy az utazási idők hogyan változtak. Az érintkezésvizsgálat a közúti járműtestekre terjed ki. A munkagépek és az épületek teljes geometriai ellenőrzése külön feladat.

Két további mentésnél a 10 800. lépésben a kumulált átvétel 3555,8-ról 3571,6 m³-re, illetve 3550,0-ról 3672,2 m³-re nőtt. Mindkét javított visszajátszásban nulla érintkezést mértünk. A harmadik mentésben a 4847. lépésnél külön ellenőriztük az 5-ös kamion visszafordulását a 36-os pótkocsija mellett.

Az új alapbeállításokkal frissen indított 24 perces próbában 2875,4 m³ érkezett meg, mind a 12 malom kapott fát, és 221 irodaközi járműérkezést mértünk. A 95. percentilis 79,6 másodperc volt. A 38-as kamion a 812-es csomópontnál a 42-es miatt kezdett várni, a megállás 326,7 másodperc után ért véget. Ez a szakasz további vizsgálatot igényel. A napló a megállás kezdeti akadályát tárolja, így a teljes várakozás nem írható egyetlen jármű terhére.

## Szomszédos kapuk és a kanyarzóna

A vegyes próbában körkörös várakozás alakult ki. Az 1-es kamion belépett egy kanyarzónába, bár a célkapuja melletti kapu foglalt volt. A 33-as az ő zónájára várt, a 23-as pedig a 33-as miatt nem hagyhatta el a szomszédos kaput. A zónafoglalás nem ismerte a szomszédos kapuk szabályát, ezt csak a későbbi helyfoglalás alkalmazta.

A két döntés most ugyanazt a szabályt használja (`NextDoorOwner`). A kamion csak akkor lép be a kanyarzónába, ha a szomszédos kaputól is beállhat. A kapuban álló, induló kamion megvárja a zónába már beengedett érkezőt.

Öt, kissé eltérő indítás átlaga az 1650. és a 9000. lépés között:

| Mutató | Előtte | Utána |
| --- | ---: | ---: |
| Futások legalább 10 s-os körkörös várakozással | 3 / 5 | 1 / 5 |
| Úton várakozó kamionok összesen | 8608 s | 7838 s |
| Udvarban várakozó kamionok összesen | 3643 s | 4468 s |
| Leszállított fa | 2478 m³ | 2502 m³ |

Az utána mért egyetlen kör a következő mintavételre (150 lépésen belül) feloldódott. A várakozás egy része az útról az udvarba került. A leszállított mennyiség különbsége a futások szórásán belül van.

## A 2–3 perces megállások okai

A hosszú megállások mögött hét külön ok volt. A legtöbb ugyanarra az elvre vezethető vissza (Dresner–Stone):
csomópontba csak az hajthat be, aki el is tudja hagyni, és annak nem kell elsőbbséget adni, aki úgysem tud elindulni.

| Ok | Javítás | Teszt |
|---|---|---|
| A kanyarban megállt szerelvény 0,08 m/s-mal araszolt. A kormányzási szorzó minden lépésben újra csökkentette az előző, már csökkentett sebességet. | `RigPathFollower`: a kanyar korlátozza a sebességet, nem szorozza. | `ATruckStoppedInABendPullsAwayBehindAQueue` |
| A padkáról visszaforduló erdészautó és a mögé érkező autó egymásra várt. | `ServiceCar`: a még meg nem fordult autó nem követendő jármű, a karosszériáját továbbra is ellenőrizzük. | `CarBehindOneWaitingToTurnBackDrivesPastAndFreesTheTurn` |
| A kapuban megforduló szerelvényt egy egyenes vonalú becslés is megállította, pedig a valódi fordulóíve szabad volt. | `CheckClearance`: fordulás előtt csak a valódi ív számít. | `RemoteReturnsLeaveRoomForOlderLoadsOnTheExpandedTrack` |
| Elsőbbséget kapott az a szerelvény is, amelyet a következő csomópont úgyis megállított. | `StopAtBlockedExits` az elsőbbség előtt is lefut. | `CrowdedTrackKeepsServingBothMillsThroughALongRun` (20 autó) |
| Az út közepén járó szerelvény nem látta a rakodónál éppen megfordulót, későn húzódott félre, és ferdén elállta az utat. | `KeepSideWhenMeeting` a megforduló szerelvényt is figyeli. | `ATruckKeepsToTheSideForARigStillTurningAtItsDoor` |
| A foglalt kijárat miatt a szegélynél álló szerelvény a szolgálati autók számára már a csomópontban lévőnek számított. | `PrepareSharedRoad`: amíg a kijáratát sor foglalja, nincs bent. | `OncomingCarPassesATruckHeldAtTheCurbByAQueueBeyondTheBend` |
| Ugyanez a kamionok zónafoglalásában: a szegélynél álló szerelvény megtartotta a csomópontot, amelybe nem tudott behajtani. Az emiatt álló harmadik szerelvény mögött a kapuból sem lehetett kijönni. | `HeldAtCurb`: a szegélynél álló nem kap automatikus foglalást, és az engedélyt kapott, más úton távozó szerelvény nem ad neki elsőbbséget. | `ATruckHeldAtTheCurbLetsTheOneFromItsExitTurnFirst` |

Mérések a szomszédos kapuk javítása előtti kódhoz képest:

| Próba | Előtte | Utána |
|---|---:|---:|
| Vegyes birtok, 10 800 lépés, leszállított fa | 2910,8 m³ | 3143,1 m³ |
| Vegyes birtok, leghosszabb megállás | 348,8 s | 273,3 s |
| Vegyes birtok, járművek érintkezése | 0 | 0 |
| Zsúfolt pálya, 12–21 autó hat hosszú futása, összesen | 8795 m³ | 10 340 m³ |
| Ugyanitt: 240 s-os szakasz, amelyben egy üzem nem kapott fát | 12 | 1 |

Öt, kissé eltérő indítás átlaga az 1650. és a 9000. lépés között:

| Mutató | Előtte | Utána |
|---|---:|---:|
| Leszállított fa | 2478 m³ | 2609 m³ |
| Futások legalább 10 s-os körkörös várakozással | 3 / 5 | 0 / 5 |
| Leghosszabb megállás (a futások szélső értékei) | 155–419 s | 177–191 s |
| Úton várakozó kamionok összesen | 8608 s | 8387 s |
| Udvarban várakozó kamionok összesen | 3643 s | 4810 s |
| 60 másodpercnél hosszabb megállások száma | 56 | 59 |

Ezeken a pályákon a végleges elakadások megszűntek és több fa ér célba, de a hosszú megállások száma nem csökkent.
A bővített pályán maradtak elakadások, ezeket a következő fejezet tárgyalja.

A megmaradt leghosszabb várakozások az udvaron vannak:

- Több autó áll sorban egyetlen kapunál, és egymás után várják ki egymás 60–85 másodperces kiszolgálását.
- Az 1850-es és az 1914-es kapu szomszédos, ezért egyszerre csak az egyiknél lehet be- vagy kiállni. Az ott végzett szerelvény akár 165 másodpercig is várhat, amíg két-három másik sorra kerül.

Két szélesebb változatot is kipróbáltunk az utolsó javításhoz, amely minden érkező megállóvonalát a szegélyhez tette. Mindkettő végleges elakadást okozott a 800-as csomópontnál, ezért csak a már álló szerelvényre vonatkozik a szabály.

## Elakadások a bővített pályán, hirtelen fékezés és mentés

A bővített pálya hosszú futásai (6–28 autó, 108 000 lépés) megmutatták, hogy az előző javítások után is maradtak
percekig vagy végleg tartó elakadások. A javítások mintája az A/B Street („csak az hajthat be, aki ki is tud jönni”) és a SUMO
(`keepClear`, illetve aki már nem tud megállni, annak az engedélye nem vonható vissza).

| Ok | Javítás | Teszt |
|---|---|---|
| A kapuban álló, el sem indult szerelvény lefoglalta a túlsó rakodó megközelítését, és ezzel azt tartotta fel, akire várt. | `ReserveRoadSpace`: az udvarban várakozó nem foglal megközelítést. | `NoMillWaitsLongForTimberOnTheCrowdedExpandedTrack` |
| A kiállásában akadályozott szerelvény megtartotta a csomópontot, amelyre az útjában álló kamion várt. | `DepartureHeld`: akit az előző lépésben a kapuban tartottak, az úton lévők után kap engedélyt. | ugyanaz |
| Két szerelvény kölcsönösen megállította egymást, mert a kapuba visszaküldött a kisebb azonosítójú számára még úton lévőnek számított. | `CheckClearance`: előbb minden kiállás eldől, utána jönnek a térközök. | ugyanaz |
| A kapuban parkoló, engedély nélküli kamion foglalta a csomópont mögötti szabad helyet. | `CanPass`: amíg nincs engedélye, nem számít az úton állónak. | ugyanaz |
| A torlódás miatti áttervezés egy közelebbi kapuhoz irányította a már kanyarodó kamiont. | `RerouteTruckWork`: a közelebbi megállás is a kijárat megváltoztatása. | ugyanaz |
| A telephelyről kihajtó a kapu előtt már elhaladó elé állt. | `Passing`: a kihajtó megvárja, aki a kapu mezőjét elérte. | `ATruckLeavesTheDepotOnlyBehindTrafficAlreadyPassingTheGate` |
| A csomópont engedélyét fékúton belül is vissza lehetett vonni, ezért a kamion egyetlen lépés alatt megállt. | `CannotStop`: aki teljes fékezéssel sem áll meg a vonalnál, megtartja az engedélyét. | `ATruckTooFastToStopKeepsItsWayThroughTheJunction` |
| A szolgálati autó a kamion mozgás előtti méreteivel számolt, betöltés után viszont a frissekkel, ezért a mentett játék lassan eltért. | `Vehicle.Update`: mozgáskor a tárolt méret érvényét veszti. | `ServiceCarsMeasureTheRigWhereItStandsAfterItsMove` |

| Mérés | Két javítási kör előtt | Az első kör után | Most |
|---|---:|---:|---:|
| Bővített pálya, 16 futás, leszállított fa | 24 505 m³ | 24 866 m³ | 29 575 m³ |
| Ugyanitt: szakasz, amelyben egy üzem nem kapott fát | 16 | 35 | 7 |
| Ugyanitt: futás 600 s-nál hosszabb állással | 10 / 16 | 14 / 16 | 5 / 16 |
| Ugyanitt: leghosszabb állás | 3274 s | 3338 s | 970 s |
| Zsúfolt pálya, 12–21 autó hat futása, leszállított fa | 8795 m³ | 10 340 m³ | 11 283 m³ |
| Vegyes birtok, 10 800 lépés, leszállított fa | 2910,8 m³ | 3143,1 m³ | 3115,0 m³ |
| Vegyes birtok, leghosszabb megállás | 348,8 s | 273,3 s | 294,5 s |
| Vegyes birtok, járművek érintkezése | 0 | 0 | 0 |
| 3 m/s-nál gyorsabbról egy lépés alatt nullára álló kamion (7350 lépés) | – | 46 | 15 |

Az állások mindhárom oszlopban a telephely kapujában várakozók nélkül értendők.

Négy különböző lépésnél mentve a betöltött és a megszakítás nélküli futás 1700 lépésen át minden vizsgált járműadatban azonos.

Ami nem javult:

- A birtokon öt indítás átlagában az úton várakozás 8387-ről 5197 másodpercre csökkent, az udvari viszont 4810-ről
  10 130-ra nőtt (ezt a következő szakasz részben javítja). A kamionok a kapuban várnak, nem az úton; a leszállított fa gyakorlatilag azonos (2626 m³).
- A járművek számítási ideje 48 kamionnal és 26 autóval lépésenként 6,1-ről 7,6–8,6 ms-ra nőtt.
- A maradék 15 hirtelen megállás többféle: késői elsőbbségadás, foglalttá váló kijárat, szolgálati autó és a kapuban
  megforduló vagy rakodó szerelvény. A térközfigyelés fékútig nyújtása ezek egy részét megszüntette, de a zsúfolt
  pályán újra elakadásokat okozott, ezért kimaradt.

Kipróbált és elvetett: a kiállásra két percnél tovább várók visszasorolása a rendes sorrendbe (26 467 m³ a bővített pályán).
A `RemoteReturnsLeaveRoomForOlderLoadsOnTheExpandedTrack` referenciapróbája 1800 helyett 14 400 lépést mér, 1200 m³-es
küszöbbel: négy perc alatt egy félig lerakott rakomány is eldöntötte az eredményt.

## Szomszédos üzemkapuk és körbevárás

- A szomszédos kapuban legalább 60 másodperce visszatartott üres szerelvény a következő rakomány előtt megy
  (`OverdueNextDoor`), ha legalább annyit várt, mint a rakomány.
- A csomópontot megkapó kamion visszaadja az engedélyt, ha olyan autóra vár, amely maga is másra vár (`Yielding`).
  E nélkül az első szabály egy indításban 472 másodperces körbevárást okozott.

| Birtok, tíz indítás átlaga (9000 lépés) | Előtte | Utána |
|---|---:|---:|
| Leszállított fa | 2643 m³ | 2680 m³ |
| Várakozás az udvarban | 10 145 s | 8649 s |
| Várakozás az úton | 5138 s | 5738 s |
| A megállások 95%-a ennél rövidebb | 113,7 s | 92,8 s |
| Leghosszabb megállás, indításonként | 259–272 s | 225–383 s |

Az úton várakozás és a legrosszabb indítás leghosszabb megállása tehát romlott. A bővített pálya eredménye változatlan.
Elvetett változat: a szegélynél visszatartott szerelvény ne számítson bent állónak; két indítást 336 és 780 másodpercre rontott.

## Villogás és akadozó mozgás a képernyőn

Egy szimulációs lépés több képkocka alatt készül el. A rajz és a feliratok csak kész lépés állapotát olvashatják.

| Ok | Javítás |
|---|---|
| A forgalmi állapot a lépés elején törlődik, ezért a kamion és a felirat több képkockára eltűnt vagy megjelent. | `Vehicle.Traffic`: a lépés végén közzétett állapot. |
| A daru, a vonat, a sorompó, az állatok és a telephelyi mozgás a késő lépésnél megállt, majd ugrott. | `Presented<T>`: egy lépéssel késleltetett, folyamatos mozgás; a darunál a mozgás a késő lépés alatt is folytatódik. |
| Az udvarból induló kamion az udvari várakozása miatt egy pillanatra „Fennakadás” feliratot kapott. | A felirathoz csak az úton töltött várakozás számít. |

Mérés a játék tempójában, 40 másodpercen át, 60 képkockával: a lépésen belüli eltűnések és feliratváltások száma nulla.
3000 lépés alatt az egy másodpercnél rövidebb feliratok száma 60-ról 2-re csökkent.

## Tanult útvonalválasztás

A SUMO újratervező eszközének mintájára minden irányított útszakasz megjegyzi, mennyi időt veszítenek rajta a kamionok
([RoadDelays](../ForesTycoon.Simulation/World/Vehicles/VehicleSystem.RoadDelays.cs)). A veszteséget 60 másodpercenként
átlagoljuk, 0,2-es súllyal simítjuk, és az útköltséghez adjuk. A kiállásban várakozó kamion 10 másodpercenként újra
választ útvonalat. A tanult késések a mentésbe is bekerülnek; a korábbi mentések betölthetők maradnak.

A hosszú mérések közben talált és javított elakadások:

| Ok | Javítás |
|---|---|
| Rövid, kétkanyaros úton a rakodó az előző kamion teljes fordulója alatt foglalt maradt. | Csak addig foglalt, amíg a kamion el nem hagyja a kiállás utáni kanyart. |
| Az érkező kamion elvette a kiállást attól, amelyik még kifelé tartott belőle. | A kiálló szerelvény visszakapja a foglalását. |
| A foglalt kijárat miatt váró kamion kifordult fülkével, a másik útjában állt meg. | Szembejövő autónál a fordulóvonalnál, közös ívnél a kanyarvonalnál áll meg. |
| A kamion túl közel állt meg a megforduló autóhoz. | A megfordulás íve körül 70 cm szabad marad. |
| Az autó olyan jármű elé fordult vissza, amely már nem tudott megállni. | Indulás előtt a közeledő autó fékútja is számít. |
| Az autó közvetlenül kanyar vagy kereszteződés előtt fejezte be az előzést, és ferdén állt meg. | Az előzés után 2,75 csempe egyenes út kell. |
| A lerobbant kamiont kerülő autó orr-orr ellen találkozott a szembejövővel. | A szembejövő autó a kikerülési szakasz előtt megáll. |

| Mérés | Előtte | Utána |
|---|---:|---:|
| Bővített pálya, 16 terhelés összesen | 29 575 m³ | 35 530 m³ |
| – elmaradt célérték / 600 s feletti megállás (futás) | 7 / 5 | 4 / 5 |
| – leghosszabb megállás | 970 s | 855 s |
| Birtok, tíz indítás 16 200 lépésig: leszállított fa | 4675 m³ | 4694 m³ |
| – kamionok várakozása az úton | 11 405 s | 10 618 s |
| – kamionok várakozása az udvarban | 18 034 s | 15 465 s |
| – autók várakozása | 5543 s | 6850 s |
| – ingázó autók érkezése | 370 | 315 |
| – leghosszabb megállás | 382 s | 369 s |

A birtokon tehát a szállítás gyakorlatilag változatlan, a kamionok kevesebbet, az autók viszont többet várnak. A bővített
pályán 600 másodpercnél hosszabb megállás továbbra is előfordul.

Elvetett változatok: a késés figyelembevétele csak az út elején (két indítás 587 másodpercre elakadt), illetve a fél súllyal
számított késés. A kiállásból való újratervezés tanulás nélkül nem hozott javulást.
