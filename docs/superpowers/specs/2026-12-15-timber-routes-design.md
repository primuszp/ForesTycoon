# Faanyagfuvar A és B között

**2026. december 15. · Tervezési javaslat a 45ded29 állapotra**

A játékos választja ki a rakodót, a fogadóhelyet és a járműveket. A sofőrök önállóan járnak, kitérnek és kerülőt keresnek. A játékos a sorokból, az átadott fából és a várakozás okából látja, hogy érdemes-e utat javítani, kerülőt építeni vagy újabb teherautót küldeni.

## Mi van már meg?

A [korábbi útforgalmi terv](2026-12-12-road-traffic-design.md) alapján már működik a hálózati javaslat és a megerősített építés, a megközelítés, a rakodás, a visszaút és az állandó járat. Az egyenesen jobbra tartás, a kanyarbeli elsőbbség, a követési távolság és a kereszteződés szabadon tartása is létezik. Az elszakadt útvonalat a rönkszállító újratervezi. A szimuláció külön kezeli az erdei gépet, a rönkszállítót, az ipari fuvarozót és a kisvasutat.

A `RoadTrafficTrack` 16 × 16-os próbapályáján három rönkszállító lát el két üzemet. A kezdő 80 m³ készletből és az új fakitermelésből 6000 lépés végére 84,48948 m³ érkezett meg. Az első pozitív másodperces minta a 210., az utolsó növekedés az 1050. lépésnél volt. Ez ismételhető viszonyítási pont. A későbbi változatlan összegből önmagában nem következik torlódás.

## Döntések és alternatívák

A választott irányban a játékos rendelkezik a járművekkel. A teljesen automatikus üzemi igényelosztás egyszerűsítené a kezelést, viszont átvenné tőle a forrás és a flotta kiválasztását. A kizárólag egyedi indítás megtartaná a mai kezelést, de minden további autóhoz újra ki kellene választani ugyanazt a két helyet.

**Műszaki javaslat.** A közös járatnézet a teherautók tényleges megbízásait csoportosítsa. Az utolsó autó hazatérésekor az üres kapcsolat eltűnik. Egy külön tárolt vonal megmaradhatna autó nélkül is, viszont két helyen kellene átvezetni a hazahívást, a szervizt és a célváltást. Az első kiadásban ennek nincs indoka.

A [Transport Fever 2 kézikönyvéből](https://www.transportfever2.com/wiki/gamemanual/linesvehicles.html) a megállókhoz rendelt járművek közös kezelését és a szabad rakodóhely választását érdemes átvenni. A [Cities Skylines II forgalmi leírása](https://www.paradoxinteractive.com/games/cities-skylines-ii/features/traffic-ai) a költségalapú útválasztásra és a sávhasználatra ad mintát. Itt a meglévő faválasztékok (`TimberGrades`), a fogadóüzem igénye, a jármű terhelése és az út állapota számít. A fa értéke megmarad, külön fafajonkénti készlet nem szükséges.

## Egy fuvar a játékos szemével

1. A játékos a **Faanyagfuvar** eszközben a meglévő részlet → sarang → üzem láncot használja, vagy egy már feltöltött sarangról indít A–B fuvart. Ez utóbbihoz nem kell új fakitermelés. B lehet másik sarang vagy fát fogadó üzem. A helyet térképen és listából is ki lehet választani.
2. Az előnézet külön rajzolja a gépudvarból A-hoz vezető utat és az A–B szakaszt. Jelzi az elérhetetlen rakodót, a tiltott burkolatot és az üzem elutasítását. A játékos több szabad rönkszállítót jelölhet ki. Az állandó üzemmód ekkor is látszik, kikapcsolható.
3. Megerősítés után az alkalmas autók kiállnak, sorban rakodnak, leszállítanak és visszatérnek. Egy másik feladat miatt időközben foglalttá vált autó megtartja a feladatát. Az eredmény autónként olvasható. A részlethez kötött eredeti fuvar első járműve és processzora továbbra is együtt indul vagy együtt marad ki. További autók csak a sikeres első megbízás után csatlakoznak.
4. A játékos a kapcsolat sorára kattintva a térképen látja az akadályt és a következő döntési helyet. A sorban váró autókat külön-külön vagy együtt hívhatja haza. A megrakott jármű előbb leadja a fát. Ha ez lehetetlen, megőrzi a rakományt és jelzi a hiányzó kapcsolatot.

Példa a járat kibontott sorára, szemléltető adatokkal

```text
Sarang #1 → Fűrésztelep #214      3 autó    18,0 m³ úton
#2   Rakodik                      6,0 m³    Út miatti felső határ 10,0 m³
#5   Kitér a szembejövőnek       12,0 m³    Mutasd a térképen
#8   Visszaút                     0,0 m³    Hazahívás
```

A szállított mennyiséget csak az átvételi esemény növeli. Az úton lévő mennyiséghez a járművön nyilvántartott tényleges rakomány tartozik, a rakodás animációja nem külön készlet. A teljes birtokra vonatkozó éves érték a jelenlegi küldetések mérőszáma marad. Egy járat számaiba más járat és a kisvasút átvétele nem kerülhet.

## Automatikus részrakomány

A választott működés szerint a sofőr kisebb tétellel is elindul, ha a teljes rakományhoz nincs járható út. A többletfordulók idejének, üzemanyagköltségének és útkopásának ismeretében a játékos eldöntheti, érdemes-e utat fejleszteni. Az előnézetben látszódjon a tervezhető mennyiség, a korlátozó szakasz és a készlethez szükséges becsült fordulószám.

**Mért kiinduló hiba.** A szerkesztett 10 m³-es korlát mellett a mai motor a 85. lépésnél 22 m³-rel mozgó teherautót engedett a 147-es sarang és a 195-ös malom közé. Az [összehasonlító mérés](../../editor-review-2026-12-15.hu.md) alapján a hibát az első fuvarfejlesztésben kell lefedni.

1. A telepről A-hoz az üres járművet tervezzük. A rakodási felső határ az autó kapacitása, az átvehető választék mennyisége és célként választott sarangnál annak szabad helye közül a legkisebb. Az előnézet üres forrásnál is ellenőrizze a lehetséges útvonalat és jelezze az utánpótlásra várást.
2. A `TruckJourneyWork` a rakott szakaszra tervezett mennyiséget adja át a meglévő `RouteCost` függvénynek, az üres visszaútra nullát. A `route.allow` és a `route.cost` ugyanazt a terhelést lássa. Elsőként a teljes elvi tételhez keresünk bármely járható utat. Ha nincs ilyen, csökkentjük a tételt. Azonos rakománynál a kisebb költség, majd a stabil dokksorrend dönt. Az oda- és visszaút eltérhet. Megfordulni továbbra is csak a végponton lehet.
3. **Javasolt felbontás.** Az eredeti pontos mennyiség után a nála kisebb egész tizedköbmétereket vizsgáljuk csökkenő sorrendben, az első engedélyezett tételig. Így 10,04 m³ után 10,0 m³ következik. A 0,1 m³ alatti maradékot is a pontos mennyiségével próbáljuk. A szerkeszthető gráf nem feltétlenül monoton, ezért a felezés kihagyhat engedélyezett tartományokat. A 0,1 m³-nél keskenyebb egyedi sávok kimaradhatnak, ezt a próba jelezze. A teherfüggetlen útengedély és költség egyszeri vizsgálata elég. A keresés munkaszeletekben fusson, csak változáskor, ne képkockánként. A gyári próba teherautós `route.allow` értéke állandó 1. A korlátozás tesztjéhez az editorban szerkesztett gráf kell, a régi pályák járhatóságát ne írjuk át általánosan.
4. A dokknál még egyszer ellenőrizzük a tényleges készletet, a megközelítést és a tervezett rakott utat. A `SourceLoader` legfeljebb a tervből hiányzó részt kérheti a `TimberStack.Take` művelettől. A fizikai teherbírás változatlan. Az alap `loading.depart` a megengedett résztétel elérését is teljes rakodásnak tekintse. Az egyedi indulási feltételek és a vezérlő tiltásai maradjanak érvényesek. Eltérő eredménynél a felület jelezze a visszatartó szabályt.
5. Indulás előtt a tényleges mennyiségre is kell engedély. Ha az út rakodás közben vagy menet közben megszűnik, az autó az aktuális teherrel keres új utat. Sikertelenségkor megőrzi a fát, annak értékét és választékát. Újabb fát csak újra érvényes tervre vehet fel. Az álló jármű nem számol el új fuvart. A többi autó csak a még szabad készletből rakodhat.

**Elfogadási példa.** Egy 25 m³-es autó, 22 m³ alkalmas készlet, a rakott irányban minden útvonalon 10 m³-es korlát, szabad visszaút és fogadóüzem esetén 10 + 10 + 2 m³ az eredmény. Új, teljes teherrel is járható ágon ugyanaz a 22 m³ egy fordulóban érkezik meg. Újratöltés a második rakodás közepén sem változtathat a mérlegen. A két eset költségét a valós útvonal és az üzemeltetés határozza meg.

## A hálózat fejlesztése

A **hálózatterv** továbbra is a teljes birtokra ad javaslatot. A kijelölt A–B fuvarnál az első fejlesztés az odavezető ágak és a megakadás helyének megmutatása. A játékos útvonala mentén kijelölhet egy kerülőágat, vagy javíthatja és erősítheti a meglévő utat. A két végpont útkapcsolatát és a kereszteződéseket a kölcsönös útkapcsolatok alapján kell ellenőrizni. Egymás mellett futó szakaszok önmagukban nem csatlakoznak.

- A játékos rajzolja a szakaszokat. Az előnézet a meglévő terepvizsgálatot használja, feltünteti a létesítés költségét, az érintett fát, a bekötést és az első hibás csempét. Új út csak a játékos jóváhagyására épül.
- A `RoadNetworkPlan` és a kézi előnézet ugyanazokat a lejtési, alapozási, lefoglalt sarokmagassági és foglaltsági feltételeket vizsgálja. Az elfogadás újra ellenőriz. Végrehajtáskor a már létező építési parancs számolja el a pénzt és a kitermelt fát, szakaszonként. A korábban elkészült szakasz megmarad, ha a következő meghiúsul.
- A különbség játék közben mérhető legyen. Azonos kínálat és flotta mellett a jól elhelyezett kerülő csökkentse a veszteglést. Üres sarangnál a rendszer készlethiányt jelezzen. A játékos ne kapjon emiatt útépítési javaslatot.

## Közlekedés

**Közös döntés.** A `VehicleSystem.PlanTraffic` a szimuláció egy lépésének elején már közös helyzetképet készít. Ehhez tartozzon a korlátozó jármű, az érintett szakasz és a megállás oka. A `TrafficLimit` és a kormányzás együtt korlátozza az elmozdulást minden részlépésben. A felület kizárólag a legutóbbi befejezett döntést jeleníti meg.

**Széles út.** A kétsávosnak kijelölt egyenes aszfalt- és makadámúton marad a jobbra tartás. A járművezető féktávot hagy, sorban áll, szabad kijárat nélkül nem hajt be. A haladó teherautót nem előzi. Az azonos irányban tartósan mozdulatlan, meghibásodott járművet csak szabad egyenesen kerülheti ki. Ehhez az egész manőverre kell hely a kihúzódáshoz, a pótkocsi áthaladásához és a visszasoroláshoz. A szembejövő belépését a foglalás védi. Ha a féktáv, a belátható távolság vagy a visszasorolás nem biztosítható, az autó vár vagy másik útra tér. Kanyar, csomópont, rakodó és annak bejárata kizárja a manővert.

**Szűk út.** Első beállításként a földút és a közelítőnyom egy nyomsávos. Az egymáshoz közeli íveknél a jelenlegi `BendDepth` adja az alapot. Az utolsó biztonságos várakozóhelynél a vezető csak akkor kap belépést, ha a következő biztonságos kiállásig szabad a szakasz és a kijárat. Biztonságos hely a teljes szerelvényt befogadó széles rész vagy rakodóhely, a csomópont közepe mindig szabad marad. A bent lévő jármű elsőbbséget élvez. Egy várakozó ellenirányú jármű után újabb azonos irányú belépő már nem hosszabbíthatja a sort. Üres szakaszon a legrégebben várakozó indul, azonos időnél a stabil járműazonosító dönt. Ha a szomszédos szűkületek között nincs elég hely, egyben kell őket kezelni.

**Kerülő.** A `RefreshTruckNavigationWork` ma elfogadja a fizikailag összekötött, megfelelő végpontú utat. A következő változat újra értékelje az út engedélyezését a rakodás, a szabály- vagy hálózatváltozás és a járhatósági határ átlépése után. Tartós akadálynál a következő elérhető elágazás előtt vizsgálja meg a kerülőt. Az első beállítás 5 másodperc fennakadás a járműórán, újabb vizsgálat legkorábban 10 másodperc múlva, kivéve az út tényleges megszakadását vagy helyreállítását. Kalibrálni kell a próbapályán.

A tiltott él kiesik. Érvényes út esetén a meglévő `route.cost` pontszámához a helyi várakozást az adott szakasz szabad áthaladási idejéhez viszonyítva kell hozzáadni. Az új út csak legalább 15% előnynél váltsa le a járhatót. A pontérték és a másodperc közvetlenül nem adható össze. Tervezéskor a pillanatnyi foglaltság rögzített, az eredmény alkalmazásakor a hálózat és a cél még érvényes kell legyen. A folyamatban lévő él, a haladási irány, a rakomány és a pótkocsi helyzete folytonos marad. Ha az autó már elhagyta az elágazást, nem ugorhat vissza. Járható folytatás nélkül megáll és javításkor újrapróbálkozik.

**Rakodó.** Egy önálló állóhely egy elérhető `FindNetworkDocks` csempe. Két bejárat ugyanarra a csempére egy helyet jelent. Külön csempékről párhuzamos kiszolgálás csak akkor megengedett, ha a teljes szerelvények elférnek. A még be nem lépett, kiszolgálhatatlan autó az előző biztonságos helyen vár. A már bent lévő jármű megtartja a helyét, amíg fizikailag el nem hagyja. A megtelt sarangból elszállító autó elsőbbséget kap a szabad dokknál. Ha nincs szabad hely vagy megközelítés, a játékos a pontos akadályt látja. A tényleges rakodás csökkenti a készletet.

**Átmeneti állapotok.** Ha régi mentéskor vagy útátalakításkor szemből már két szerelvény van bent, új belépőt nem engedünk. Az érintettek a korábbi kétoldali nyomvonalon, a meglévő kanyarvédelemmel hagyják el a szakaszt, ha ez fizikailag lehetséges. Egyébként biztonságosan megállnak, a játékos a szükséges útszélesítés vagy helyreállítás helyét látja. A jármű és a rakomány nem helyezhető át. Az átmenet is túléli a mentést.

## Egy helyen tartott logika

| Terület | Meglévő hely és változás |
|---|---|
| Járat | `FleetTruck.Source`, `Destination`, `RepeatHaul`, `HomeRequested`. Csoportosítás sarangazonosító és a fogadóhely kanonikus csempéje alapján. A csoportos művelet a meglévő egyedi parancsokat adja ki stabil sorrendben. Az ismétlést csak a sikeresen hozzárendelt autóra, a megerősített A–B célhoz szabad állítani. |
| Kiszolgálás | A `HaulInService` a teherautós ágon ugyanazt a csoportot kérdezi. Az első kocsi hazahívása után is aktív marad a részlet, amíg van legalább egy odarendelt, munkába tartó vagy dolgozó autó. A hazahívott külön látszik, az utolsó szállítmánya még elszámolandó. A kihordó és a vonat feltételei változatlanok. |
| Kiadás | `Viewport.TimberHaul`, `DepotPanel`, `ForestryLogistics.Orders`, `TimberHaul` és `ForestryLogistics.Fleet` ugyanazt a járművenkénti ellenőrzést és `TruckJourneyWork` útvonalat használja. A részlet és a processzor külön feltétele marad a láncnak. |
| Haladás | A `VehicleRoadRoute.LaneSample` és a meglévő kormányzás végezze az oldalmozgást. A `VehicleSystem.Traffic` döntsön az elsőbbségről és a foglalásról. Az ipari teherautók ugyanitt számítanak. A rakományuk, elszámolásuk és külön útengedélyük az `IndustryFreight` felelőssége marad. |
| Útkeresés | A `FindNetworkPathWork`, `RouteCost`, `RerouteTruckWork` és `Vehicle.ReplaceRoute` használható. A rönk- és ipari fuvarban ismétlődő geometriaépítést egy helyre kell vinni. A keresés munkaszeletekben fusson, csak az érintett ágakon. |
| Editor | A térkép, a gépudvar és az élő előnézet ugyanazt a szimulációt használja. A szabályok és a küldetések ellenőrzését az [editorvizsgálat](../../editor-review-2026-12-15.hu.md) alapján kell egységesíteni. A próbavilágban kiadott megbízást a felület külön jelölje. |
| Mentés | Az ismétlés és a rakomány már mentett. A folyamatban lévő résztétel határa, a döntést befolyásoló várakozási idő, aktív manőver és foglalási sorrend a meglévő járműállapothoz kerül, ha a helyzetből nem vezethető le. A gyorsítótár újraépül. Régi pillanatképnél a foglalt szakaszt a tényleges helyzetből kell indítani. Az új szabályverzióhoz a projekt meglévő visszajátszási korlátja tartozik. |

## Javasolt ütemezés és átadás

| Lépés | Mit lehet utána kipróbálni? | Elfogadási feltétel |
|---|---|---|
| 1. Megbízható pálya | Az editorban szerkesztett szabály, küldetés és úthálózat ugyanúgy fut a játékban. | Az öt gyári pálya nyitható. A négy hibás cél egyértelmű hibát kap. A piszkozat javítható. Mentés, visszavonás és újranyitás után egyeznek a jó adatok. |
| 2. Rakott útengedély | Egy autó önállóan választ kisebb tételt. | Az előnézet és az indulás egyezik. A 22 m³-es példa három, útfejlesztés után egy forduló. Teljes tiltáskor a fa az induló sarangon marad. |
| 3. Közös fuvar | Két autó ugyanarról a sarangról egy üzembe jár. A harmadik eltérő célt kap. | A foglalt autó megbízása érintetlen. Üres készletnél az állandó járat vár, utánpótlásra újraindul. Egyedi vezérlés, szerviz és hazahívás működik. |
| 4. Szűkület és rakodó | Két szemből érkező konvoj és egy kanyarodó szerelvény osztozik az úton. | A teljes vontató és pótkocsi mozgás közben is elfér. Nincs kettős foglalás, kereszteződésben álló sor vagy végtelen elsőbbségi várakozás. A 12 járműves gyorsított keresztpróba továbbra is teljesül. |
| 5. Kerülés és útfejlesztés | Lerobbant jármű mellett elhaladás, elzárt út esetén új ág építése. | Szabad egyenesen sikeres kikerülés, érkező ellenforgalomban várakozás. Hálózati kerülővel azonos indulóállapotból kevesebb a várakozás. Kerülő nélkül a rakomány megmarad, javításkor a fuvar folytatódik. |
| 6. Hosszú játék | Ugyanaz a forgalom normál, gyorsított és visszatöltött világban. | Mentés rakodás, kitérés, kerülés és átadás közben. Azonos logikai lépésnél egyezik az útvonal, a járműhelyzet, a készlet, a bevétel és a küldetés. Nincs újabb áthaladás egy útvonalcsere miatt. |

A bizonyításhoz bővítendő tesztek a `RoadTrafficTests`, `RoadTrafficTrackTests`, `RoadNetworkPlanTests`, `TransportNetworkTests`, `TimberHaulTests`, `EstateGoalTests` és a meglévő editorpróbák. A mennyiségi mérleg zárt próbában a kezdeti sarangkészlet és a beérkezett kitermelés összege, szemben a végső sarangkészlettel, úton lévő fával és az üzemek összes átvételével. Megengedett eltérés 0,01 m³. A szerelvények vizsgálata terjedjen ki a karosszériára és a pótkocsira is.

Terheléspróbán azonos gépen, azonos kiinduló mentésből 3, 12 és 40 teherautóval mérjük a szimulációs lépés 95. percentilisét, az újratervezések számát, a várakozási időt és az átadott m³-t. A 40 jármű új mérési cél. A meglévő háromautós pályát minden ütem után újra kell futtatni. Külön forgalmi motor, új függőség, általános menetrendszer, automatikus útépítés és mozgó járművek előzése kívül esik ezen a változaton. A pontos felületi elrendezés, az adatszerkezetek és a mérés alapján finomított határértékek a megvalósító döntései.
