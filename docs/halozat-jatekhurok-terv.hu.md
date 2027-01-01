# A szállítóhálózat mint a játékhurok középpontja

Ez a terv a [részlet játékhurkára](erdoreszlet-jatekhurok-terv.hu.md), a [tevékenységek tervére](erdogazdalkodasi-tevekenysegek.hu.md) és a [malmi megrendelés tervére](erdogazdasag-jatekmenet.hu.md) épül. Azt rögzíti, hogyan legyen az út- és vasúthálózat az a rendszer, amelyhez minden erdészeti művelet kapcsolódik. A minta a Transport Tycoon: ott a hálózat maga a játék, a többi rendszer okot ad az építésére. Itt az erdő ad okot, a hálózat dönti el, mit lehet belőle kihozni.

## 1. Az alapgondolat

**A fa csak annyit ér, amennyit a hálózat ki tud hozni belőle.** Feltáratlan erdőben a játékos nem jelölhet ki részletet, nem adhat munkát, és a tűzoltó sem ér oda. Minden csempe ára a hálózattól mért távolságán múlik. Minden új útszakasz vagy sínpálya új kezelhető erdőt nyit meg, és ezt a játékosnak előre látnia kell.

Három állítás tartja a tervet:

1. **Minden művelet a hálózaton indul és ott ér véget.** A gép a bejáraton lép be, a fa a rakodón át megy a vevőhöz, az erdész és a tűzoltó az úton közlekedik.
2. **A hálózat költség és befektetés is.** Építeni kell, kopik, és a forgalom terheli. Közben megnyitja és értékessé teszi az erdőt.
3. **A két időlépték a hálózaton találkozik.** Az erdő évtizedek alatt nő, a forgalom percek alatt zajlik. A hálózat bővítése a kettő közti döntés: ma építek, hogy húsz év múlva a vágásérett állomány kijusson.

## 2. Játékhurok

**Gyors kör, a munkanap** (percek):

1. **Feltárás.** A játékos utat, közelítőnyomot vagy sínt épít. Az előnézet mutatja, mennyi élőfakészlet és hány részlet válik elérhetővé. *(Az előnézet új.)*
2. **Részlet.** A javaslat csak az út vagy rakodó pufferzónájában jelenik meg. *(Megvan.)*
3. **Munka.** A gép a hálózaton át a bejárathoz megy, a fát a közelítőnyomon a sarangra hordja. *(Megvan.)*
4. **Fuvar.** A rakodóról teherautó vagy vonat viszi a fát az üzembe, a forgalom a hálózaton torlódik. *(Megvan: követés, elsőbbség, egysávos szakaszok foglalása, sorompós kereszteződés.)*
5. **Bevétel.** Az átvett fa pénzt hoz, a játékos visszaforgatja a hálózatba, gépekbe és üzemekbe.

**Lassú kör, az erdőév** (játékbeli évek):

1. A felmérés frissíti a részleteket (`ForestYearSurvey`).
2. Az esedékes munka kiderül (`DueWork`). A hálózattól távoli esedékes részlet **feltárási igényként** jelenik meg, és a hálózatterv lencséjén látszik. *(Új.)*
3. A forgalom koptatja az utat, az időjárás rontja. A javítás és a fenntartás évről évre visszatérő döntés. *(A kopás megvan, az éves fenntartási áttekintés új.)*

## 3. Egy fogalom mindenhol: az elérhetőség

Ma minden rendszer a maga módján nézi, mi van a hálózat mellett. A részletjavasló az út vagy sín szomszédságát nézi. A megbízás a bejáratot (`Entrances`). Az erdész a 80 csempés hatótávot (`ForesterReachTiles`). A tűzoltás a minimális útállapotot (`MinimumServiceCondition`). Ehelyett **egyetlen elérhetőségi térkép** kell, amelyet minden rendszer olvas. A hálózat változásakor egyszer kell újraszámolni (`NavigationVersion`).

| Osztály | Feltétel | Mit enged |
|---|---|---|
| Hálózaton | út-, nyom- vagy sínpályacsempe | építés, rakodó, állomás |
| Pufferzóna | az út burkolata szerinti pufferzónán belül (alapból 50 m, kb. 3 csempe), vagy a rakodó 50 m-es zónáján belül (`LandingBufferMetres`) | részletfelvétel; a gép a terepen is átmehet, de háromszor lassabban (`OverlandCost`) |
| Erdészeti körzetben | az erdészettől legfeljebb 80 csempe a hálózaton | felmérés, munkairányítás |
| Feltáratlan | egyik sem | csak megtekintés és feltárási terv |

**Döntés (2026-12-18).** A vasút csak a rakodóállomásán tár fel: maga a sínpálya nem nyit zónát, csak az állomás rakodója. Minden út és minden rakodó körül pufferzóna van: az úté a meglévő, burkolatonként állítható pufferzóna, a rakodóé külön beállítás. A zónában a gép a hálózaton kívül, a száraz talajon is mozoghat, de lassabban, ezért több időbe és üzemanyagba kerül. A részlet bejárata a határán lévő út vagy nyom; ha ilyen nincs, az az út vagy rakodó, amelynek zónája eléri. **Kész:** a javasló, a bejárat, a gépek útkeresése és sebessége ezt használja (`ForestryLogistics.Overland.cs`), a menedzsmentnézet „Elérhetőség” lencséje pedig megmutatja (`ReachOf`).

A térkép egy lencse is: a menedzsmentnézetben színezve mutatja az osztályokat. Útépítés közben élőben frissül, így a játékos azt látja, amit a vonal megnyit.

## 4. A hálózat elemei és szerepük

| Elem | Ár (kód) | Szerep | Korlát |
|---|---|---|---|
| Közelítőnyom | 30 eFt/csempe | A kihordó útja a részletben, a sarangig. | Csak gép járhat rajta. Kopik, esőben nyomot vág. |
| Földút | 70 eFt/csempe | Olcsó első feltárás. | Egysávos, a szembejövők a szélére húzódva férnek el. Időjárásfüggő. |
| Makadám | 200 eFt/csempe | A birtok gerince, a rakodók bekötése. | Közepesen kopik. |
| Aszfalt | 650 eFt/csempe | Nagy forgalmú főút a malomig. | Drága, keveset kopik. |
| Vasút | a makadám 1,5-szerese, lejtőn +150 eFt alapozás | Tömeges, nagy távolságú fuvar a rakodóállomástól a malomig. | Csak állomástól állomásig visz. Váltó 400 eFt. Szintbeni kereszteződésnél vár. |
| Rakodó, sarang | — | A hálózat csomópontja, ahol a közelítés és a fuvar találkozik. | Véges hely. Ha megtelik, a kihordó vár. |
| Erdészet | 2000 eFt | Körzetet ad a hálózaton. | Az úthálózaton mért 80 csempés hatótáv. |
| Üzem | — | A hálózat végpontja, ahol a fa pénzzé válik. | Átvételi recept, készlet. |

## 5. Minden művelet a hálózathoz kötve

| Művelet | Hálózati feltétel | Mit ad vissza a hálózatnak | Állapot |
|---|---|---|---|
| Részletjavaslat és -felvétel | feltárt csempe | feltárási igényt, ha még nincs út | javaslat: megvan; felvétel: új |
| Telepítés, ápolás | erdészeti körzet, bejárat | a csemete- és munkásfuvar kis forgalma | megvan (bejárat) |
| Gyérítés, véghasználat | bejárat, közelítési távolság | a fa a rakodóra kerül, a nyom kopik | megvan |
| Vadkerítés | bejárat | anyagfuvar | megvan |
| Közúti fuvar | rakodótól az üzemig járható út | útkopás, torlódás | megvan |
| Vasúti fuvar | rakodóállomás, pálya az üzemig | gyűjtőfuvar a rakodóállomásig | megvan; a gyűjtőfuvar új |
| Tűzoltás | jó állapotú út a tűzig | — | megvan |
| Erdészet, gépudvar | körzet a hálózaton | — | erdészet: megvan; gépudvar körzete új |

## 6. Új mechanikák, fontossági sorrendben

1. **Elérhetőségi térkép és lencse** (3. pont). **Kész** (a négy osztály: hálózat, sín, pufferzóna, feltáratlan; az erdészeti körzet még nem látszik a lencsén). Egy számítás szolgál ki minden rendszert, a játékos előre látja az építés hasznát.
2. **Feltárás előnézete.** Építés közben megjelenik: „Feltár: +1,2 ha · 840 m³ élőfa · +3 részlet”. Ez teszi a hálózatépítést erdészeti döntéssé. **Kész** (`OpeningBy`): az új pufferzóna területe, az ott álló fa és a bejáratot kapó részletek; az átlagos közelítési távolság még hiányzik.
3. **Gyűjtő–továbbító lánc.** A teherautó az erdei rakodóról a vasúti rakodóállomásra visz, onnan a vonat a malomba. Ez a Transport Tycoon csomóponti logikája. A vasút a távoli malomnál fizetődik ki, és a rakodóállomás a hálózat stratégiai pontja lesz. A vonat teherbírása ehhez 12 m³-ről legalább a teherautó 25 m³-ének kétszeresére nőjön. `[ASSUMPTION: 60 m³]`
4. **Feltártsági mutató.** Birtokszinten méterben hektáronként (fm/ha), ahogy az erdészeti irodalom méri, mellette az átlagos közelítési távolság. A mutató célsávja a szabályprojektben szerkeszthető. `[ASSUMPTION: 15–25 fm/ha]`
5. **Éves hálózati mérleg.** Szakaszonként a forgalom, a kopás, a fenntartás költsége és a rajta kiszállított fa értéke. Kiderül belőle, melyik út térül meg, és melyiket érdemes elhagyni.
6. **Forgalmi szűk keresztmetszet jelzése.** Ahol sokan várnak (sorompó, egysávos szakasz, teli rakodó), ott a térkép jelet mutat. A fuvarvárakozás (`TrafficWait`) már ma is mérhető.

## 7. Átvételi próbák

| Lépés | Próba |
|---|---|
| 1 | Egy feltáratlan erdőfoltra nem jön javaslat. Egy út megépítése után a lencse és a javaslat is ugyanazokat a csempéket mutatja feltártnak. |
| 2 | Az előnézetben mutatott „+m³” egyezik a megépítés után a részletekben elérhetővé vált készlettel. |
| 3 | Egy távoli malomhoz két változatot játszunk végig, ugyanabból a mentésből. Az egyikben teherautó viszi az egész utat. A másikban teherautó a vasúti rakodóállomásig, onnan vonat. A második olcsóbb tonnakilométerenként, és ez a mérlegből kiolvasható. |
| 4 | Az éves hálózati mérleg összege megegyezik a könyvelt útépítési, javítási és fuvarköltséggel. |

## Nyitott kérdés

**A közelítőnyom feltár-e?** Ma a részlethez érő nyom is bejáratot ad, de pufferzónát nem nyit (a meglévő 25 m-es nyompuffer csak a famennyiség-becslésben számít). Javaslat: **(a)** maradjon így, a nyom a részleten belüli munka útja; (b) a nyom is nyisson zónát.
