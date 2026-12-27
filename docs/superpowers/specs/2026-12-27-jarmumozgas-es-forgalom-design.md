# ForesTycoon – járműmozgás és forgalomirányítás

**Jóváhagyott műszaki terv · 2026. december 27. · Kiindulás a b2797b6 verzióból**

A rönkszállító időben lassítson a másik mögött, férjen el a pótkocsijával együtt, és várjon ott, ahol a szembejövő még el tud haladni. A játékos lássa, mi tartja fel a fuvart, hol segítene egy kitérő, és építés után csökkent-e a várakozás. Az editorban ugyanezt a helyzetet lehessen kipróbálni a saját szabályokkal.

**Rögzített döntések.** A meglévő rendszert fejlesztjük. Megőrizzük a működő fizikai mozgásokat és animációkat. A használható kiszélesedéseket a járművek felismerik, a játékos külön kitérőt is építhet. Régi pályán kitérő építése nélkül is lehessen fuvarozni. Az alábbi technikai megoldások és számszerű küszöbök javaslatok.

## Hogyan működik ma?

A fájlnevek a ForesTycoon.Simulation/World könyvtárhoz viszonyítottak, ahol más projektet nem jelölünk.

| Terület | Jelenlegi működés | A változás helye |
|---|---|---|
| Útvonal | A ForesTycoon.Map/Terrain/TerrainMap.Network.cs súlyozott Dijkstra-keresést ad. A szállítás a route.allow és route.cost szabályokat használja. A RoadPathfinder egyszerű szélességi keresése más feladatot lát el. | Cargo/ForestryLogistics.Navigation.cs a feltartó járművet, a várakozást és az újratervezés késleltetését is ismeri. |
| Idő | SimulationWorld.Tick.cs a műszak idejét és a teherautó adatait mintavételezi. A gépek előbb mozognak, a teherautók a VehicleSystem.UpdateWork során kapják meg a skálázott időt. | Megmarad a sorrend, a megszakítható munka és az egyetlen időskálázás. |
| Forgalom | Vehicles/VehicleSystem.Traffic.cs a telephelyi kijárat, a ClaimZones, a közös csempék, a gépek, a kikerülés, a követés, a sorompó, a ReserveRoadSpace, a csomópontok és a CheckClearance döntéseit összesíti. | A Limit által megadott legközelebbi megállási határ minden sebességparancsnál erősebb. A követés most 2,15 csempét von le a referenciapontok távolságából. Ugyanez a szám a rakodó védelmét is szolgálja. |
| Mozgás | Vehicles/Vehicle.cs legfeljebb 1/30 s hosszanti lépésekben célsebességet, vonóerőt, menetellenállást és fogyasztást számol. A RigPathFollower az így tervezett utat követi, majd a tényleges tengelyhelyzetből adja vissza a haladást. | A követési igény a VehicleDynamics.Step előtt lép be. A mozgást továbbra is egy helyen integráljuk. |
| Kormányzás és látvány | RigPathFollower, VehicleKinematics, RigPresentation, Depot.Motion és a játék VehicleVisualMotion, TruckGroundAlignment, VehicleRenderer kódja együtt adja a tengelyeket, csuklókat, rugózást és interpolációt. | A már működő ívek, megállás irányváltáskor, kerékfordulat, modellkötés, rakodás, rönkök lengése és a fogás időzítése védett viselkedések. |
| Editor | ForesTycoon.Editor/VehicleGeometryView.cs öt lapot kezel. A Pályapróba geometriát mér, a Mozgáspróba valódi kis világban fut, szerkesztett és alkalmazott szabályokkal. A RuleBookView.Traffic áthaladásonkénti útállapot-változást vizsgál. | Az új esetek a Mozgáspróbába kerülnek. A járműparaméterek a jelenlegi szabályprojektben maradnak. |

**Két fontos különbség.** A makadám és a földút középvonalas, az aszfalt kétsávos. A ForestTransport csak a földutat és a közelítőnyomot jelöli kizárólagosan foglalandónak. A makadám padkáján ma is találkoznak teherautók. A VehicleSystem.Machines jelenleg térbeli közelségre is kihúzódhat, így egy párhuzamos úton haladó jármű is befolyásolhatja. Ezt külön teszteljük. A kódbeli Bay rendszerint rakodó vagy állás, a közúti kitérő neve PassingPlace legyen.

## Döntések és indokok

A teljes útra előre kiosztott időpontok sűrű forgalomban több egyidejű mozgást engednének, de egy elhúzódó rakodás vagy lerobbanás sok távoli döntést érvénytelenítene. A puszta csempefoglalás olcsó, viszont eltérő szerelvényhosszaknál indokolatlanul lezárhat egy kijáratot. **Javaslatom a jelenlegi zónák megtartása a közeli ütközési helyek időbeli és geometriai ellenőrzésével.** A közúti belépésről egy helyen dönt a VehicleSystem. Az út keresése, a szabálykiértékelés, a mentés és a képernyő a meglévő adatokat használja. Nincs külső szimulátor, második úthálózat, külön editorfizika vagy új képkockaóra.

## 1. Követés és fékezés

1. A PlanTraffic azonos irányú, ténylegesen közös útszakaszon válassza ki a legközelebbi vezetőt. Azonos pár több csempén is látszhat. Az elágazást már elhagyó szerelvény csak addig számít, amíg a vége belóg. Összefutó ágakon az elsőbbségi döntés előzze meg a követést. A szembejövő, a mellékúton váró és a külön szintű jármű ne legyen vezető.
2. A lépés elején rögzítsük az azonosítót, az út menti szabad rést méterben és az elöl haladó sebességét m/s-ban. A saját orr és a vezető leghátsó pontja a RoadBoxes aktív geometriájából vetüljön a közös nyomvonalra. Kanyarban a csuklós egységek teljes burkolóját ellenőrizzük. A frissítés ne olvassa a már elmozgatott szomszédot. A BeginTrafficStep törli az átmeneti mintát.
3. Csak követéskor korlátozzuk a meglévő, útállapottal és tapadással korrigált célsebességet. Az IDM-ből az alábbi gyorsulási igény adódik. A pozitív sebességkülönbség utolérést jelent.

```text
v, u = saját és vezető sebessége (m/s)        s = szabad rés (m)
v0 = meglévő célsebesség (m/s)                h = fizikai részlépés (s)
s* = s0 + max(0, v T + v (v − u) / (2 √(a b)))
igény = a [1 − (v / v0)^4 − (s* / s)^2]
cél = min(v0, max(0, v + h × igény))
```

A képletet csak pozitív véges nevezőkkel értékeljük. Elfogyott rés vagy nulla cél esetén a cél nulla. Több részlépés alatt a mintából a saját megtett utat levonjuk, a vezető útját legfeljebb a rögzített sebességgel becsüljük. Az előrejelzés sosem tolja ki a kemény határt. Szabad úton pontosan a régi számítás fusson. A gyorsulást, fékerőt és fogyasztást továbbra is a VehicleDynamics.Step számolja. A sebességet egyetlen alkalommal váltsuk át csempe/s-ról m/s-ra ezen a határon.

4. A mozgó vezetőhöz tartozó 2,15 csempés levonást a két tényleges túlnyúlás és az állóhelyzeti rés váltsa fel. Hiányos geometria esetén marad a konzervatív régi határ. A BayLine és a rakodási, kijárati szabályok maradjanak külön. A TrafficLimit, a zárt sorompó, a rakodó, a foglalt udvar és a fizikai ütközésvizsgálat felülírhatja az IDM-et. A korlát, indok, csempe és akadályazonosító mindig egy döntéshez tartozzon, akadály nélküli szigorításkor a korábbi azonosító törlődjön.
5. Kezdő hangolás a teherautóhoz a GameTuning és a SampleTruck útján. Állóhelyzeti rés 2 m, követési idő 1,7 s, kívánt gyorsulás 0,3 m/s², kényelmes lassulás 2 m/s², utóbbi legfeljebb az üzemi fékhatár. Ezek próbapadi értékek. Az editor véges, pozitív értékeket fogadjon el. A telepített és a felhasználói vehicle.routeSpeed, vehicle.targetSpeed gráfok bemenetei maradjanak kompatibilisek.

## 2. Találkozás és építhető kitérők

```text
nyugati kapu ── keskeny A ── [ szabad kitérő ] ── keskeny B ── keleti kapu
rakott →                         üres vár ←
```

A várakozó helyét és a másik szerelvény áthaladási sávját együtt kell ellenőrizni. Ha a pótkocsi kilógna a keskeny A szakaszra, a nyugati kapu továbbra is foglalt.

- **Közös keresztmetszet.** A Terrain.RoadRender.cs szélességadatai a térkép közös lekérdezésébe kerüljenek. Ma az aszfalt 7,2 m, a makadám 3,5 m, a földút 3 m, az utóbbi kettő koronája 6,6 m. A burkolat, a használható padka, a forgalmi engedély és a kitérő hossza külön adat. A VehicleRoadRoute.LaneSample, az útvég átmenete, a kirajzolás és az építési előnézet ugyanazt a profilt kapja. A tényleges csempeméret miatti szélességkorlát is érvényes.
- **Automatikus felismerés.** Az útvonal mentén csak összefüggő, átjárható, egyenes, megfelelő hosszúságú hely választható. A két oldalt, a be- és kihúzódási ívet és a tényleges szerelvényeket a meglévő RigBox vizsgálattal, oldalanként 0,25 m tartalékkal ellenőrizzük. Két szabványos, 2,55 m széles kocsi ±1,8 m nyomvonallal a 6,6 m koronán ezzel a tartalékkal már nem fér el. Ezért a padkás találkozásnál a középtől mért kitérést a rendelkezésre álló helyhez igazítjuk, a normál kétsávos úton marad az eredeti eltolás. A földút padkája önmagában nem ad találkozási engedélyt. Rakodó, kapu, átjáró és csomópont nem várakozóhely.
- **Építés.** A játék Útépítés eszközében és az editor Térkép oldalán a Kitérő eszközzel egyenes, már meglévő földút vagy makadám szakasz húzható ki. A burkolat anyaga, állapota és a gráf élei megmaradnak. A teljes szélességű részen kétsávos a keresztmetszet, mindkét végén egy-egy csempés átmenettel. Az előnézet mutassa a hasznos hosszt, a szerelvény helyigényét, a költséget és az elutasítás okát. A minimális hossz a szabványos rönkszállító teljes hosszából és a kétvégi állóhelyzeti résből adódjon, egész csempére felfelé kerekítve, plusz a két átmenet. Hosszabb jármű csak ellenőrzött illeszkedéssel állhat be.
- **Ár és állapot.** Javasolt ár csempénként az azonos burkolat építési árának és a hozzáadott burkolatszélesség arányának szorzata, az átmenetekre fél szélesítéssel. A RoadNetworkPlan előnézete és a SimulationWorld.CommandWork ugyanazt számolja. Érvénytelen szakasz, elégtelen pénz, idegen építmény vagy foglaltság esetén sem részleges építés, sem levonás nem történhet. Az ismételt azonos művelet ingyenes és hatástalan. A kitérő külön bontható, az út marad.
- **Egyetlen tárolt jelölés.** A RoadNetwork a szélesített csempéket tartsa nyilván. A végeket és a hasznos hosszt a folytonos szakaszból számítsuk. Azonos szélességű kitérőhöz közvetlenül hozzáépíteni csak egyesítve lehessen. Részleges bontás, útág bevágása vagy újraburkolás után a maradék csak akkor használható várakozásra, ha újra megfelel a vizsgálatnak. Útbontáskor és aszfaltozáskor a felesleges jelölés törlődik. Foglalt szakasz szűkítését és bontását utasítsuk el.
- **Bekötés.** A TerrainCommands.cs és WorldSaveData.cs új, a meglévő azonosítók után fűzött PassingPlace parancsa a két végpontot és a bontás jelzőjét hordozza. A WorldCommandFactory, a parancs végrehajtása, a WorldInteractionController, a Viewport.Hud és a Terrain.RoadPreview ugyanazt a vizsgált szakaszt használja. Az editor MapEditorView.Structures, a RuleFormula.cs forgatókönyve és a SimulationWorld.Scenario az utak felépítése után végpontpárokkal adja meg a kitérőket. Térképtörlés, másolás és visszavonás ezeket is kezelje. Változáskor frissüljön a NavigationVersion, a látvány és a már úton lévők RefreshLanesWork eredménye. A geometria frissítése ne tegye át a tengelyt másik helyre.

## 3. Elsőbbség, szűkület és csomópont

A ClaimZones csoportosítsa a megállásra túl közeli akadályokat. A ReserveRoadSpace ugyanezeket a fizikai szakaszhatárokat használja, a rakodók megtartják a jelenlegi saját feltételeiket. A szakasz kulcsa a térképi csempe és a csatlakozó élek, nem a fuvar útvonalának sorszáma. A kapu és a következő biztos megálló közötti teljes folyosót vizsgáljuk akkor is, ha hosszabb a mai kilenccsempés előrenézésnél. Kitérő nélküli régi úton a kijárat vagy a szabad fogadóhely a következő biztos pont.

**Döntési sorrend minden szimulációs lépésben**

1. A bent lévő jármű és a már megkezdett udvari, kitérési vagy kikerülési manőver védelmet élvez, amíg az utolsó szerkezeti elem el nem hagyta a területet. A zárt átjáró új belépést tilt. A már bent lévők kijutását az Occupies és a vasúti biztosítás együtt védi.
2. Csak az a jármű indulhat be, amelynek a kijáratánál is elfér a teljes szerelvény. A kijáratot ugyanebben a döntésben kell lefoglalni. Az egymást blokkoló zónákat egyben vizsgáljuk, részleges foglalást elutasításkor nem hagyunk hátra.
3. Azonos irányban több jármű haladhat, ha mindnek külön kilépési hely marad. Ellenirányú várakozó megjelenése lezárja a sort az új belépők előtt. Kiürülés után a hosszabban váró nyer. Egyenlő várakozásnál rakott, közelebbi, majd kisebb stabil azonosítójú jármű élvez elsőbbséget. A rakodói BayPriority változatlan. Az irányváltás ne függjön a kollekció bejárási sorrendjétől.
4. A közös csomópontnál a be- és kimenő élpár alapján a meglévő íven vizsgáljuk a várható belépést és a szerelvény végének kilépését. Véges pozitív sebességnél a hátralévő távolság és az elérhető gyorsulás adja a legkorábbi érkezést. Bizonytalan távozásnál foglaltnak tekintjük a helyet. Egymást metsző pályák időbecslés alapján önmagában soha nem kapnak egyszerre engedélyt. A későbbi jármű előre lassíthat. Párhuzamos áthaladást csak igazoltan különálló söpört területeknél engedünk. Az ExitFree és CheckClearance marad az utolsó ellenőrzés.
5. Leálláskor a megszokott TrafficReason, BlockingVehicle, TrafficTile, TrafficWait mutassa az okot. Tartós akadálynál marad a jelenlegi kerülőkeresés és késleltetés. Ha nincs kerülő, a játék mutassa a kényszerű várakozást. Időtúllépés önmagában nem törölhet fizikai foglalást. Mindkét irányból már bent álló régi mentésnél tiltsuk a további belépést, először a bizonyíthatóan szabad kijárat felé engedjünk mozgást. Ha csak tolatás lehetséges, az 5. szakasz ellenőrzött manővere kell. Nem mozdítunk át vagy törlünk járművet.

A VehicleSystem.Passing és a ForestryLogistics.RoadManners továbbra is az álló akadály kikerülését intézi. Csak ellenőrzött visszatérési hellyel és szabad szembesávval indulhat. A MOBIL biztonsági elvéből azt vesszük át, hogy a manőver másokat se kényszerítsen a megengedettnél erősebb fékezésre. Mozgó jármű előzése egy forgalmi sávon nem része a tervnek.

## 4. Minden jármű és modell

A közös követelmény azonos helyzetkép, következetes elsőbbség és a ténylegesen megjelenített testnek megfelelő helyigény. Az erdei gépek és szolgálati autók előtt is ismertnek kell lennie a behajtási engedélynek. A közös keskeny szakasz kérelmeit a mozgatások előtt, a Logistics.UpdateWork elején kell összegyűjteni. A VehicleSystem a már létező foglalási döntést egyszer hozza meg, a gépek és az autók saját mozgáskódja ugyanazt a határt olvassa. A teherautók későbbi közeli ellenőrzése csak szigoríthat. A közvetlenül hívott VehicleSystem.Update és az editor is pontosan egyszer készítsen döntést a saját lépésére. A közúti találkozás megszűnik, amint a gép ténylegesen letért és a hátulja is szabad.

| Típus | Megőrzendő működés és ellenőrzés |
|---|---|
| Rönkszállító, ipari és tranzitfuvar | A merev log-truck.glb és a csuklós log-truck-textured.glb külön eset. Szóló, félpótkocsis és forgózsámolyos profil, üres és rakott indulás, visszafordulás, kikerülés, kapu, rakodás és mentés. A merev hálón nincs külön mozgatható pótkocsi. A hiányzó kötést jelezni kell, a fizikai szerelvényt megtartva. |
| Forwarder | Derékcsukló, két tengelycsoport, daru, markoló, terhelt ív, kihúzódás és lerakás. A rakomány térfogata és a lengés fázisa változatlan. |
| Harvester / processzor | Kerékkormányzás és aktív csukló, döntés, feldolgozás és lerakás. A Mozgáspróba kamerájában végig látszódjon a gép és az aktív munkahely. |
| Vonszoló | Skidder vagy tractor_001 kötés, eltérő keréksugarak, vontatott fatörzs, közútról nyomra fordulás. A kilógó fa is foglal. |
| Tűzoltóautó | ServiceCar, víztömeg, kasztnidőlés, érkezés a tűzhöz, szembeforgalom és sorompó. Sürgős út sem írhatja felül a foglalt területet. |
| Erdészautó | Iroda, kiszállás, hazatérés, rövid tengelytáv, négy kerék, megállás a lassabb gép mögött. |
| Kisvasút | Saját vasúti gráf, mozdony, faanyagos, ömlesztett és tartálykocsi. Forgóvázak, kapcsolás, váltó, hátramenet és a sorompó kétoldali biztosítása. A közúti IDM itt nem fut. |
| Dózer és billencs | A RoadWork megjelenítési idővonalán maradnak. Irány, lánctalp vagy kerék, terepkövetés, egymás utáni munkafázisok. A kitérő építése ne hozzon létre fiktív közúti forgalmat vagy ismételt terhelést. |
| Telepi rakodó és targonca | A jelenlegi DrawYardMachines telepi díszleteit is ellenőrizzük elhelyezésre és átfedésre. Önálló fuvarfeladatot nem kapnak. |

**Modellvizsgálat.** ContentFiles, MachineModelFile, VehicleModelSurvey és a meglévő modellkötés marad a forrás. Megkülönböztetjük a játékhoz rendelt modellt, a hiány esetén használt helyettesítőt és a csak könyvtárban elérhető jelöltet. Az editor mutassa a ténylegesen kiválasztott fájlt, hiányzó vagy többször kötött csontot, tengelycsoportot, csuklót és a helyettesítés okát. A merev részt nem szabad nem létező csonttal animálni. Modellcsere és hiányzó külső könyvtár mellett se változzon meg egy futó fuvar útvonala vagy rakománya. A megvásárolt fájlok a külső könyvtárban maradnak.

**A megmentett fizikai méret az elsődleges.** A foglaláshoz használt testméreteket és tengelyprofilt az aktív szerelvénnyel együtt rögzítjük. Modellváltáskor a kirajzolás ehhez igazodik. Ha az illesztés hibás, a bevált helyettesítő marad a telephelyi profilváltásig. A v20-as mentésből hiányzó testméretekhez a mentett profil, a kötés és a verzióhoz tartozó alapméret legyen a determinisztikus alap. A megváltozott helyi fájl nem írja felül a foglalást.

**Az engedély érvényessége.** A ForestryLogistics.UpdateWork az UpdateMachinesWork előtt egyeztet. Az engedély az adott lépésre, szereplőre, útvonalra, irányra és NavigationVersion értékre szól. A lépésen belül induló vagy újratervező jármű az új közös zóna előtt a következő döntésig vár. A CloseCrossings után újra ellenőrizni kell a még be nem lépett járművek sorompóját. A vonatot az átjáróban lévő gép vagy szolgálati autó is megfogja. A DisasterSystem saját ütemében a DriveCar csak aktuális engedéllyel léphet be, elavult döntésre megáll. A még érvényes bejutást a tényleges bent tartózkodás védelme váltja fel. Ezt sorompózárással egyidejű útvonalváltás és tűzoltó-riasztás is tesztelje.

## 5. Manőverezés és erdészeti sebesség

**Helyi Hybrid A\*.** A bevált Depot.Motion ív, a MachineGuide útvezetése és a RigPathFollower az első választás. A jelenlegi követő már a minimális sugárhoz igazítja az előretekintést. Új keresés csak statikus geometriai akadálynál vagy igazolt visszatolatási kényszernél induljon. A keresés a területre korlátozott, állapota a referenciatengely helye, iránya, csuklószögei, kormányszöge és menetiránya. A jelölteket a VehicleKinematics másolatán, a tényleges kormánysebességgel és söpört testekkel ellenőrizzük. A hátramenet és az irányváltás többletköltséget kap. Irányváltáskor teljes megállás kötelező. A keresés legfeljebb 4096 állapotot bontson ki, 64 után adjon vissza vezérlést. A kiválasztott ívet a meglévő követő hajtja végre. Sikertelenség esetén a jármű állva marad, az ok megjelenik. A foglalás a teljes manőverre él, új akadály megállítja.

**Sebesség és menetidő.** A meglévő vehicle.routeSpeed és vehicle.targetSpeed szabály mellett mérjük a sebességet egyenesben, ívben, fel- és lejtmenetben, három burkolaton, üres és rakott állapotban. A felület, károsodás, lejtés és tömeg hatását csak egyszer számoljuk. A görbületi sebességhatár alapja a mért sugár és a megengedett oldalgyorsulás. Előre fékezéshez a hátralévő úttal visszaszámított sebességhatárt használjuk. Azonos karakterisztikából becsüljük a szakasz menetidejét a route.cost alapgráfjában, a meglévő felhasználói költséggráf felülírása nélkül. A szakcikkek mérési szempontokat adnak. Helyi mérési adatok híján az értékek játékhangolásnak minősülnek.

## 6. Editor, mentés és átvétel

A Járművek → Mozgáspróba meglévő választójába kerüljön a követés és hirtelen fékezés, a kitérős és kitérő nélküli találkozás, a foglalt kijárat, a vegyes géposzlop, az átjáró, a lerobbanás és a telephelyi tolatás. A játékos a kiválasztott járműnél rövid indokot, az editorban részletes adatokat lásson. Példa a próba egy pillanatára, szemléltető számokkal.

```text
Mozgáspróba    Kitérő két rönkszállítóval      Rakott     Összehasonlítás
Szerkesztett szabályok                       Érvényes szabályok
Sebesség  12 km/h     Szabad rés  8,4 m       Kívánt rés  9,1 m
Várakozás oka   A 7. jármű pótkocsija még a kitérő bejáratában van.
```

A próba újrafuttatható, megállítható és visszatekerhető. Összevetéskor azonos szimulációs idő és kezdőállapot kell. Az alkalmazásig a játék változatlan. A járművek után a HaulTraffic már létező előtte–utána mérése mutassa az átlagos sort és az elszállított mennyiséget.

A RoadCheckpoint új opcionális jelölése alapból hamis. A WorldSystemsCheckpoint őrizze meg a TrafficWait, Passing, DetourCooldown, mechanika és aktuális manőver mellett a csak múltból ismert döntést is, például a már elkötelezett kitérőt és irányt. A pillanatnyi vezető, időbecslés és geometriai gyorsítótár újraszámolható. Mentés közben félkész keresés nem mozgathat járművet. A régi mentéseket azonosítható verzióból teszteljük. Az új programban a mentett és a folyamatos futásnak azonos parancsok mellett azonos állapotra kell jutnia.

**Mentések verzióhatára.** A WorldSaveData jelenlegi 20-as verziója és a forestycoon-simulation/2026-12-19.1 futtatókörnyezet legyen a migráció rögzített bemenete. Az új formátum és futásidejű verzió saját azonosítót kapjon. Az ismert v20-as teljes pillanatkép másolaton, a szerkezeti ellenőrzések megtartásával migrálható. Más verziók védelmét nem lazítjuk. Ha a pillanatkép után további lépések következnek vagy kizárólag parancsnapló van, az új szabályok szerinti ismétlés eltérhet. Ilyenkor külön jelzett import készülhet új mentésbe, eredeti fájl felülírása és azonos eredmény ígérete nélkül. Sikertelen betöltéskor az aktív világ érintetlen marad. A régi térkép és szabályprojekt ettől függetlenül használható.

## A kiinduló verzió ellenőrzése

2026. december 27-én macOS arm64 gépen a Release tesztcsoportokban 541, 167 és 379 sikeres futás volt, hiba és kihagyás nélkül. A szűrések átfedhetik egymást. A korábbi tesztek az új funkciókat még nem igazolják.

A diagnosztikai editor mind a 33 támogatott mozgáspróbája lefutott az alapértelmezett tartalommal és a külső könyvtár bekapcsolásával is. Mindkét sorozatban a mozgás negyedénél, felénél és háromnegyedénél készült kép. A két napló időtartamai egyeznek, figyelmeztetés nem érkezett. A külső könyvtár 45 jármű-, pótkocsi- és eszközmodelljét külön is betöltötte és kirajzolta a motor. Az önálló előnézet csak a betölthetőséget és megjelenítést igazolja. A könyvtári jelölteket a szerepükhöz illő tényleges kötéssel, a vasúti tehervagonokat a nekik megfelelő rakománnyal is próbálni kell.

**Reprodukálható hiba.** A 2-es típus Unloading próbájának 25 és 50 százalékos mintáján a gép mindkét készlettel kiesik a képből. Tágabb nézetben a gép látható. A MotionTrial.Focus a WorkAnimationSample.StackTile kezdeti 0 értékét is érvényes célként kezeli, amikor a harvester még csak a köteget helyezi le és a Capture hamar visszatér. Az első javításban a tényleges célhelyet kell használni, ennek hiányában az aktív gépet követni. A 0 azonosítójú valódi csempe továbbra is érvényes. Méretarányos próbában és visszatekeréskor is ellenőrizendő. A fizikai parkolási mozgáshoz a kamera miatt nem kell hozzányúlni.

A vizsgálat megismétlésének egy példája a projekt gyökeréből, a külső modellkészlethez a FORESTYCOON_CONTENT_DIR folyamatváltozóval.

```sh
dotnet run --project ForesTycoon.Diagnostics -c Release -- --editor --motion-trial 2 Unloading artifacts/traffic-check '25%,50%,75%' 6
```

## Megvalósítási sorrend és ellenőrzési feltételek

| Sorrend | Ellenőrizhető eredmény | Elsődleges tesztek a ForesTycoon.Tests projektben |
|---|---|---|
| 1 | Mind a kilenc típus összes próbájának alapesete, modellkötés, időbeli visszatekerés és a feltárt kamerahiba javítása. A teszt ellenőrizze a láthatóságot is. | MotionTrialTests, OwnModelTests, MachineModelBindingTests, GlbTruckTests, VehicleVisualMotionTests, RigPresentationTests |
| 2 | Követés biztonságos fékezéssel, változatlan szabad haladással. Azonos kezdőállapot és azonosító mellett fordított tárolási sorrend is ugyanazt adja. | VehicleDynamicsTests, VehicleResponseRuleTests, RoadTrafficTests, VehicleRoadPhysicsTests |
| 3 | Szélesség, automatikus felismerés, építés, bontás, költség, mentés, térképszerkesztés és visszajátszás együtt. | RoadNetworkPlanTests, RoadNetworkFuzzTests, EditorSceneCommandsTests, WorldInteractionControllerTests, WorldSaveSerializerTests |
| 4 | Teljes szerelvény, vegyes forgalom, konvoj, sorompó és szabad kijárat. Egyetlen rövid sziget sem lehet téves kitérő. | RoadTrafficTests, RoadMannersTests, FleetKinematicsTests, ForestRailTests, ForestFireRouteTests |
| 5 | Helyi manőver és visszatolatás. Érvényes út esetén végrehajtás, lehetetlen geometriánál ütközésmentes megállás megnevezett okkal. | VehicleKinematicsTests, FleetKinematicsTests, TransportMotionTests, TimberCollisionTests |
| 6 | Sebességprofil, menetidő és editoros összehasonlítás. A régi egyedi szabályprojekt és a visszatöltés is működik. | MotionTrialTests, TransportRuleTests, HaulEconomicsTests, RoadTrafficTrackTests, WorldSaveSerializerTests |

Minden lépés először reprodukálható tesztesetet kap. A továbblépés feltétele az érintett és a korábban védett esetek sikere. A záró ellenőrzés teljes Release tesztfutás, majd mindkét modellkészlettel grafikus próba. Azonos szimulációs időnél 1×, 4×, 16× és 48× mellett egyezzen a forgalmi sorrend, a rakomány és a végállapot. Ellenőrizzük a tényleges megérkezést, a teljes szerelvények közötti nulla átfedést, a várakozás végét és a szállított fa mérlegét. Álló jármű kereke ne forogjon, a kormányzás és a csukló ne ugorjon.

Teljesítményvizsgálat azonos pályán 10, 50 és 100 járművel, 3 ismétlésben. A PlanTraffic időigényének 95. percentilisét és az allokációt az induló verzióhoz mérjük. Javasolt vizsgálati határ 10% lassulás. A meglévő trafficIndex környékén szűrjük a jelölteket, és csak mérés alapján optimalizáljunk. A --traffic-benchmark az úthasználati szabályokhoz ad kiegészítő adatot, a tényleges forgalomhoz külön a PlanTraffic idejét kell mérni.

## Források

- Az IDM számítása és a megállás kezelése a [Treiber-féle leírásban](https://traffic-simulation.de/info/info_IDM.html) és a [C# példában](https://github.com/AndreasBurbach/godot-traffic-simulator/blob/main/simulation/DrivingModel/IdmCalculator.cs) követhető.
- A helyfoglalás alapját [Dresner és Stone tanulmánya](https://www.cs.utexas.edu/~aim/papers/JAIR08-dresner.pdf) adja. A játék saját csempéihez igazított elsőbbség és kitérőszabály a terv javaslata.
- A pályakövetéshez [Coulter leírását](https://publications.ri.cmu.edu/implementation-of-the-pure-pursuit-path-tracking-algorithm), a pótkocsis manőverekhez a [Hybrid A* példát](https://github.com/ompugao/HybridAStarTrailer) vettük alapul.
- Az erdei sebességvizsgálathoz [Jackson és Sessions](https://trid.trb.org/View/288169) és [Simwanda és munkatársai](https://doi.org/10.5849/forsci.14-059) közleménye ad támpontot.
