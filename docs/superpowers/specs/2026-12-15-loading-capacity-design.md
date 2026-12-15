# Rakodók, bekötőutak és forgalmi nézet

2026. december 15. · Tervezési javaslat a `42cdcb5` állapothoz

## Mit nyer a játékos?

A játékos lássa, hol várakoznak a rönkszállítók, válasszon megfelelő fejlesztést, és az átvett fa mennyiségén ellenőrizhesse a döntését. Azonos ideig, elegendő fával és szabad fogadóhellyel a jól kiépített járaton több kamion több fát szállítson. A rövid egysávos bekötés, a megtelt sarang és a lassú kiszolgálás továbbra is valódi korlát.

A [korábbi fuvarfejlesztés mérésében](../plans/2026-12-15-timber-routes.md) és a megismételt próbán 3, 12 és 40 kamionnal egyaránt **264,44 m³** érkezett a két üzembe összesen 1800 lépés alatt. A járművek összes várakozása 176,3, 2336,3 és 9056,3 másodperc volt. A 12 autós futás végén tízen rakodóra vártak. A várakozási összeg önmagában a flotta méretével is nő, ezért az átadott térfogat az elsődleges mérce.

## Megvizsgált lehetőségek

| Megoldás | Következmény |
| --- | --- |
| Csak a túl hosszan tartott foglalás javítása | Kevesebb indokolatlan várakozás, de a járművek továbbra is ugyanazt a rövid utat választhatják, a játékos kevés segítséget kap. |
| Szabad bejárat automatikus választása és célzott építés | A sofőrök kihasználják a hálózatot. A játékos a sor és a forgalom alapján dönt az út vagy a rakodó bővítéséről. Valós helyigényt és biztonságos kihajtást kell vizsgálni. |
| Kézi bejárat-hozzárendelés járművenként | Pontos beosztást adna, de minden útlezárás és flottaátszervezés újabb feladat lenne a játékosnak. |

**A játékos a második megoldást választotta.** A meglévő A–B kapcsolat és a járműkijelölés marad. A jóváhagyott látványirány az áttekinthető, izometrikus erdőbirtok, váltható forgalmi réteggel. Mindkét nézet megmarad, belépéskor a **Csak a kijelölt járat** az alapértelmezés, mellette elérhető a **Teljes úthálózat**. A további műszaki és mérési döntések a javaslat részei.

## Egy fejlesztés menete

1. A **Faanyagfuvar** vagy a gépudvar járatsorából a játékos megnyitja a kapcsolatot. A térképen az A és B jel, a megközelítés, az oda- és visszaút és a tényleges várakozás helye látszik. A sorra kattintva a kamera a problémához ugrik. Az egyedi autókövetés és hazahívás megmarad.
2. A panel együtt mutatja az autók számát, a várakozók számát és okát, a használt helyeket, az úton lévő fát és a fogadónál ténylegesen átadott m³-t. A telep már foglalt lehet akkor is, ha a járatból éppen senki sem rakodik. Az idegen foglalót külön jelezzük. Üres készletnél utánpótlást, megtelt cél esetén szabad tárolóhelyet javaslunk.
3. **Második bekötés** esetén a kiválasztott végpont használható bejárataihoz kötjük az útépítő eszközt. A játékos másik irányból új útágat húzhat ugyanahhoz az állóhelyhez. A közös bejárat továbbra is egyszerre egy szerelvényt fogad. A közös utolsó szűkület látható marad.
4. **Külön rakodóhely** esetén az eszköz a sarang vagy a fogadó épület mellett elérhető, még be nem kötött, alkalmas csempéket mutatja. A játékos kiválaszt egyet és hozzávezeti az utat. A megerősített úttal együtt megjelenik a rakodófelület és a helyjelzés. A rönkszállítók automatikusan használhatják. A meglévő alkalmas csempék eleve használhatók, új díj nélkül. A két fejlesztés egymástól függetlenül is választható.
5. Mindkét művelet a rendes úthúzást, burkolatválasztást és megerősítést használja. Az előnézet jelzi a költséget, a fakivágást, a csatlakozást, az új helyet és a közös konfliktuspontot. Ha a tervezett út csak a megközelítést javítja, ezt külön kiírja. Foglalt vagy érvénytelen terület, elszigetelt ág, hiányzó tároló vagy megváltozott ár esetén a tervet frissíteni kell. Megszakításkor nincs építés vagy terhelés. A visszatéréskor a kiválasztott járat marad fókuszban.
6. Építés után az élő sor és a foglaltság rögtön követhető. A panel az elkészült fejlesztés előtti és utáni azonos időszak átadását és átlagos sorhosszát is kiírja. A látványterv 125, 200 és 225 m³-es számai csak példák. Építés előtt a játék a fizikai változást mutatja, a nyereséget utólag méri. Ha a másik végpont válik akadállyá, a játékos ott folytathatja.

## Mikor szabad egy hely?

- A meglévő `FindNetworkDocks` adja az állóhelyeket a sarang csempéje vagy a teljes épület körül. Ugyanaz a fizikai csempe több irányból és több járatról is egy hely. Külön csempéken két autó párhuzamosan dolgozhat, ha a vontatók, a pótkocsik és a kiszolgáláshoz szükséges mozgástér elférnek. A közös kihajtás csak az áthaladás idejére kizárólagos, amennyiben a másik álló jármű mellett a kihajtás biztonságos. A hely a meglévő készletet használja. Az új állóhely ára a hozzá épített út ára.
- A `VehicleSystem.ReserveRoadSpace` jelenlegi `loadingApproach` feltétele rövid út esetén akár a visszaérkezésig foghatja a forrást. A védelem egyszerű törlése elakadást okozhat. Az állóhelyet a szerelvény végének tényleges távozásáig foglaljuk. Az éppen szükséges kanyart, csomópontot és szűkületet a közös forgalmi szabály kezeli. Kijárat nélkül az autó az utolsó biztonságos ponton vár. Ha két kanyar közé nem fér be egy teljes szerelvény, egyben kell biztosítani az átjutást a következő biztonságos megállásig. A távoli visszaútra nem tartunk fenn üres rakodót.
- A bent lévő jármű biztonságos távozása elsőbbséget élvez. Utána a kiszolgálható igények közül a régebben váró következik, egyezéskor a közelség, majd a stabil járműazonosító dönt. Az állóhelyért és a közös útszakaszért ugyanabban a forgalmi lépésben versenyeznek az érkezők. A sor ne zárja el a kereszteződést vagy a kifelé vezető sávot. A várakozókat a valós helyükön mutatjuk, a még ki nem állt autókat a telep darabszámával.
- Az üres sarangnál tartósan váró autó nem foglalhat előre helyet. A rakodás alatt álló, lerobbant vagy más okból ténylegesen ott álló szerelvény továbbra is fizikai akadály. Megtelt fogadó sarangnál biztosítani kell az elszállítás lehetőségét. A szabad kapacitást a már lekötött bejövő mennyiséggel együtt vizsgáljuk. Csak a ténylegesen kivett, illetve elfogadott tétel számít, a fa választéka, értéke és a küldetés elszámolása megmarad.

### Ha az utánpótlás és az elszállítás ugyanazon a helyen osztozik

**Javaslat az üres járműre.** Ha nincs felvehető fa, az üres autó még a behajtás előtt várjon a gépudvarban vagy az utolsó olyan ponton, ahol az utánpótlás elfér. Ha már bent áll, és egy másik jármű ott tudna lerakodni, elsőként az üres jármű kapjon szabad kihajtást. Engedélyezett úton térjen vissza a gépudvarba, ha nincs a közelben a forgalmat szabadon hagyó várakozóhely. Addig az érkezőt a bejárat előtt kell tartani. A foglalás a fizikai távozásig megmarad. Az üresen megtett út ideje, költsége és kopása is számít.

A kitérés átmeneti. A meglévő hazautat és kiállást használjuk, de a végleges parkoláskor szokásos megbízástörlést csak tényleges hazahíváskor alkalmazzuk. A járat, az ismétlési beállítás, az elszámolás és a sorban szerzett elsőbbség megmarad. Amikor felvehető fa és járható út van, az autó önállóan visszaáll. A kézi hazahívás, a szerviz és a vezérlő kifejezett utasítása elsőbbséget élvez. Ezt az átmenetet mentésből is folytatni kell. Régi mentésben már bent álló járműre ugyanez a szabály érvényes. Fizikailag járható kijárat hiányában az autó helyben marad, a térkép a lezárt kijáratot mutatja, javítás után újrapróbálkozik.

**Javaslat a kihordóra.** A `ForwarderPathWork` szintén a `DestinationDocks` helyeit éri el. Azonos fizikai hely és az oda vezető ütköző belépés esetén a kihordó is a közös foglalásban versenyez. A belépés előtt kell döntenünk, így a gépek frissítési sorrendje nem ad előnyt. Azonos azonosítóknál a járműfajta is része a stabil kulcsnak. Megtelt sarangnál az elszállító, üres sarangnál az utánpótlást hozó jármű kaphat kiszolgálást. A kihordóra is érvényes a bejárat szabadon hagyása és szükség esetén a hely átadása. A már felvett fa a gépen marad. Az erdei nyomvonal, a rakodókar működése és a `ForwarderLoading.Step` szerinti átadás a meglévő gépvezérlésben marad. A közúti találkozáson kívüli munkához nincs új forgalmi szabály.

## Hogyan választ a sofőr?

A `TruckJourneyWork` és az út közbeni újratervezés ugyanazokat a feltételeket vizsgálja. A cél és az eredeti sarang változatlan. Az útvonalnak üresen és a tervezett rakománnyal is engedélyezettnek kell lennie. A jelenlegi legnagyobb engedett tétel és a kisebb rakomány automatikus keresése megmarad. A már felvett mennyiség végig az autón marad.

Azonos rakománynál a menet és a várható várakozás együtt számít. A tényleges foglaló, a korábban érkező igények és a közös szűkület alapján becsüljük a késést. A menetidőt és a késést azonos egységben hasonlítjuk össze, a meglévő útengedélyeket és költségszabályokat megtartva. Egyidejű választáskor az előzőleg kiosztott célhely is számít. Ez tervezési szándék, kizárólagosságot csak a helyi forgalmi foglalás ad. Egyező eredménynél stabil csempesorrend dönt.

Induláskor, visszaútra forduláskor, valódi elágazás előtt tartós torlódásnál és hálózatváltozáskor vizsgáljuk a lehetőségeket. Érvényes menet közbeni út csak legalább 15% előnnyel váltható, az eddigi öt másodperces várakozási és tíz másodperces újrapróbálkozási határral. Ugyanazon csempe másik megközelítése is legyen jelölt. A már elhagyott csomópontra nincs visszaugrás. Rakodás alatt az aktuális hely kötött. Ha megszűnik a kapcsolat, a jármű biztonságosan vár, majd újra próbálkozik. A pótkocsi, a terhelés és az útkopás folytonos marad.

## Mit látunk a térképen?

**Birtok.** A meglévő terepre illeszkedő útfelület, padka, kanyarok és csomópontok kapnak hangsúlyosabb anyag- és fénykülönbséget. Burkolathoz illő útjel, földúton keréknyom, a rakodón tömörített felület, rendezett rönksorok és jól elkülöníthető rakodógép mutatja a funkciót. Az üres és rakott pótkocsi messziről is megkülönböztethető. A rönkök mennyiségét a valós készlet, a gép működését a kiszolgálás vezérli. A díszlet nem módosítja az út geometriáját.

**Forgalom.** A háttér visszafogottabb, az iránynyilak és a jelmagyarázat növelik az olvashatóságot. Türkiz útvonal, borostyán sraffozás és darabszám jelöli a sort, kör a rakodóhelyet, külön akadályjel a lezárást. A színt mindig kiegészíti alak vagy szöveg. A növényzet mögül is kiolvasható jelzések terepre vetülnek, a megfelelő útszinthez kötve. Közelről az egyedi jármű és a hely, távolról összesített sor és csomópont látszik. A címkék kerülik egymást, a kezelőpanelt és a képernyő szélét. Szűk helyen az alacsonyabb prioritású címke összevonható vagy elrejthető.

**Kijelölt járat.** Csak a választott kapcsolat tényleges útvonalai és a rá ható akadályok kapnak kiemelést. Kijelölés nélkül a nézet járatválasztást kínál. **Teljes úthálózat.** A látható közúti hálózat összesített terhelését és torlódásait mutatja az ipari járművekkel együtt. A járatpanel számai továbbra is a kijelölt járatra vonatkoznak. Egy csomópont kiválasztása megmutatja az érintett járatokat. A nézetváltás, nagyítás és szüneteltetés nem módosítja a szimulációt.

## Egyetlen adatforrás

| Terület | Meglévő alap és tervezett változás |
| --- | --- |
| Út és állóhely | A `RoadNetworkPlan.Inspect`, az útépítési előnézet és a `QueueRoadPath` közös ellenőrzését használjuk. Az új hely a hálózatból vezethető le. A bontás is a meglévő szabályok és újratervezés szerint történik. |
| Forgalom | A `VehicleSystem.Traffic` és a `RightOfWay` közös fizikai foglalásából készül a helyzetkép. A jármű és az út azonosítójával dolgozunk. Az útkeresés a meglévő munkaszeletekben fut. A térkép rajzolása nem keres útvonalat. A mintát a lezárt lépés közzétételekor vesszük, így a gyorsítás és a kihagyott képkocka sem torzítja. |
| Járat | A `DepotPanel.DrawHauls` jelenlegi csoportosítását és állapotfeloldását a térkép és a panel egyszer használja közösen. A kulcs a forrás azonosítója és a kanonikus cél. Egy várakozó autó egyszer szerepel a sorban az aktuális fő okával. A forgalmi várakozás, a készlethiány és a szerviz külön ok. |
| Átadás | A `ForestryLogistics.Deliver` által elfogadott mennyiségből növekvő `DeliveredOnOrder` adja az egyedi teljesítményt. A küldetés és az üzemi átvétel jelenlegi elszámolása marad. A járatból kilépő autó korábbi teljesítménye nem jelenhet meg negatív szállításként. |
| Kirajzolás | A `Viewport.TimberHaul`, a `Terrain.OrderOverlay` és a `Terrain.RoadRender` meglévő rajzolási útját, láthatósági szűrését és kötegelt geometriáját bővítjük. Mindkét nézet ugyanabból a lezárt lépésből olvas. Az editor élő próbája ugyanezt használja. |

**Összehasonlítás.** A kijelölt járat az utolsó 1800 lezárt logikai lépésre gyűjti az elfogadott mennyiség növekményét és a lépésenkénti sorhosszt, képkockasebességtől függetlenül. A fejlesztés tényleges befejezésekor az előző teljes ablakot rögzíti, majd az első következő 1800 lépéssel veti össze. Addig „Mérés folyamatban” és az aktuális értékek látszanak. Rövid előzmény, másik járat, flotta- vagy újabb útváltozás, illetve újratöltés esetén jelezze az összehasonlítás hiányát és gyűjtsön új mintát. Az eredmény megfigyelés, a készlet és más forgalom is befolyásolja. A nézetek váltása nem törli a mintát.

**Mentés.** A foglalási sorrendet, újratervezést vagy mozgást befolyásoló új állapot csak akkor kerül a meglévő pillanatképbe, ha a járművekből és a térképből nem állítható elő egyértelműen. Régi mentésnél a fizikailag bent lévő szerelvények biztonságos távozása az első. A változó szimulációs szabályhoz frissül a visszajátszási verzió. A megjelenítési minta nem része a gazdaságnak vagy a mentésnek.

## Elfogadás és sorrend

1. **Kiindulás és biztonság.** A meglévő `--haul-benchmark` marad változatlan kontroll. Külön próba reprodukálja a túl hosszan foglalt forrást és a védelmet igénylő rövid kanyart. Az elsőben a következő kamion még az előző hazatérése előtt rakodik, a másodikban szabad marad a kijárat. Követési távolság, teljes szerelvény, szembejövő forgalom és kereszteződés ellenőrzése minden lépésben.
2. **Bejáratválasztás és építés.** A próbapálya bővített változatán ugyanaz a két üzem, kezdőkészlet, járműtípus, sebesség és rakodási ütem marad. A változatok ugyanabból a kiindulásból, szabályos útépítéssel készülnek. Külön igazoljuk a két úttal elért egy helyet, a valóban párhuzamos állásokat és a két egymást akadályozó helyet. A hosszabb szabad ág használatát, a rövidebb sor idejét és az egyidejű tényleges rakodást is mérjük. Egyhelyes köztes sarangon üres kamionnal, érkező kihordóval és fordított szereposztással is jusson tovább a fa. Próbáljuk ki a kitérést mentésből, majd kijáratlezárással és helyreállítással is.
3. **Többletszállítás.** A 3, 12 és 40 kamionos kontrollban egyik üzem sem állhat le a második félidőre, a jelenlegi 264,44 m³ nem romolhat a mérési pontosságon túl. A fejlesztett pályán 1800 lépés alatt 12 autó több fát adjon át, mint 3 ugyanott, és többet, mint 12 az egybejáratos változaton. A különbség mindkét esetben legalább egy teljes normál kamionrakomány, azaz 25 m³ legyen. A 40 autó torlódási és terhelési próba. Lineáris növekedést nem várunk. A mérés rögzíti az üzemenkénti m³-t, a várakozást okonként és egy autóra vetítve, a kerüléseket és a lépésidő 95. percentilisét.
4. **Térkép és kezelés.** A három állapot, két forgalmi nézet és a Birtok nézet azonos kameraállásból összevethető. 1280 × 720 és 1920 × 1080 méreten ellenőrizzük a feliratokat, a vezérlést, a nagyítást, a takarást, az építés megszakítását és a várakozás okának megkeresését. Az adatpanel értékei egyezzenek a szimulációval. Azonos gépen mérjük a képkockaidő 95. percentilisét és a rajzolási hívásokat is az alapjátékhoz képest.
5. **Hosszú próba.** 7200 lépés, sarangonként további 2000 m³, 40 kamion. Rakodás, helyváltás és sorban állás közben mentünk. A korlátozás nélkül futó diagnosztikai próbában a visszatöltött és megszakítás nélküli világban azonos lépésnél egyezzen a járműhelyzet, a következő foglaló, a készlet, költség és bevétel. Zárt famérlegben az eltérés legfeljebb 0,01 m³. Az összes meglévő teszt, a korábbi 12 járműves keresztpróba és az editor élő próbája is része az átadásnak.

A munka egy összefüggő játékfejlesztés. Külön forgalmi motor, új renderelő, második készletnyilvántartás, új függőség, automatikus építkezés és kézi sofőrbeosztás nem része. Sebességszorzóval, járművek áthelyezésével vagy virtuális átadással elért többlet hibának számít. A megvalósítóra marad a pontos geometriai határok kalibrálása, a rajzolási részletesség váltása, az adatszerkezetek és a próbaútvonalak konkrét csempéinek kiválasztása.
