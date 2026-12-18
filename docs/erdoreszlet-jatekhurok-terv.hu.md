# Erdőrészlet: fogalom, játékhurok és terepi megjelenés

Ez a terv a meglévő [erdőrészlet-tervre](erdoreszlet-terv.hu.md), a [tevékenységek tervére](erdogazdalkodasi-tevekenysegek.hu.md) és a [játékfelület tervére](jatekfelulet-terv.hu.md) épül. Azt rögzíti, mi a részlet a játékban, milyen körben dolgozik vele a játékos, és ehhez milyen jelek kellenek a terepen.

## 1. Mi az erdőrészlet?

**A valóságban.** Az erdőrészlet az erdőtervezés legkisebb, azonosítóval nyilvántartott egysége. Termőhelyben, faállományban és kezelésben nagyjából egységes, a határa a terepen megtalálható. Egy részletre egy időben egy beavatkozást írnak elő. Több részlet alkot egy erdőtagot. A tag állandóbb egység, határa jellemzően út, nyiladék vagy gerinc. A FAO tervezési útmutatója ugyanezt a kettősséget írja le. A *compartment* állandó, terepen felismerhető egység. A *sub-compartment* a külön kezelést igénylő alegység, amely akár ideiglenes is lehet. A magyar szabályozás például a véghasználat után visszahagyott, 0,5 hektárnál nagyobb hagyásfacsoportot is külön részletként tervezi. Egy egységes, de eltérő kezelésű folt tehát külön részletet kap.

**A játékban** ebből négy szabály következik.

| Szabály | Miért | Állapot |
|---|---|---|
| Egy csempe legfeljebb egy részlethez tartozik. | Egy helyre egyszerre egy beavatkozás vonatkozik. | megvan |
| A részlet egybefüggő és lyuktalan, a határa csempeszélen fut. Kézzel bármilyen alak festhető, a javaslat konvex. | Követheti az utat és a vízpartot, mégis egyetlen munkaterület marad. | megvan (2026-12-18) |
| Mérete 3 és 120 csempe között van. | Az apró folt nem ér egy gépvonulást, a túl nagy már nem egységes. | a javaslatnál megvan, a kézi rajznál bevezetendő |
| Munkát csak úttal elért részletre lehet kiadni. | A gép és a fa a bejáraton megy ki és be. | megvan: bejárat nélkül a szimuláció elutasítja a megbízást |

**Homogenitás.** A javasló ma termőhely (termékenység × nedvesség), fő fafaj és 20 éves korosztály szerint csoportosít. Ugyanez kell legyen a részletkártyán az egységesség mérőszáma: azonos kulcsú csempék aránya. 70% alatt a kártya felajánlja a megosztást, mert a részletben eltérő beavatkozást igénylő foltok vannak.

**Döntés (2026-12-16): A.** A javasló a homorú foltot konvex darabokra vágja. Minden darab a legkisebb szabad csempéjéből nő, és csak akkor vesz fel szomszédot, ha a középpontok burka pontosan a saját csempéit fedi. A minimumnál kisebb maradék szomszédos darabhoz csatlakozik, ha az konvex marad, különben szabad terület marad. A két mérlegelt lehetőség:

- **(A)** A javasló konvex darabokra vágja a foltot, több kisebb részletet ad. Ez illik a „csak konvex” szabályhoz. Ezt javaslom.
- **(B)** A konvexitás csak a kézi rajzra vonatkozik.

**Döntés (2026-12-18): ecset és nyugodt terep.** A sarokpontok húzása kényelmetlen volt: egy sarok sok csempét mozdított, egyet viszont nem lehetett állítani, és a konvex szabály sok húzást elutasított.

- **Ecset.** A területen kívül kezdett húzás csempéket ad hozzá, a belül kezdett elvesz. A körberajzolt terület belseje kitöltődik. Egy húzás egy visszavonható lépés. Idegen részlet csempéje kimarad. Ha a részlet kettészakadna, kilyukadna, vagy kerítésbe, munkaterületbe ütközne, az egész húzás visszaáll, és a játék megmondja, miért.
- **Tárolás.** Ha a sarokpontok burka pontosan visszaadja a területet, a mentés sarokpontokat tárol, mint eddig. Különben a csempék listáját, a végén `-1` jellel. A régi mentések változatlanul betölthetők.
- **Megosztás és összevonás.** Nem kell konvexnek lennie az eredménynek, csak egybefüggőnek és lyuktalannak.
- **Megjelenés.** A részlet belseje nem színes: alaphelyzetben vékony vonal és név jelöli, az egér alatt a vonal vastagszik. A kijelölt részlet körül a terep sötétedik el. Színezés csak a teendőknél, a javaslatoknál és az eszköz téglalapjánál van, mert ott a szín jelent valamit.
- **Elvetve:** konvex részlet, egész oldalak húzásával. Kisebb munka, de egyes csempéket nem lehet vele állítani.

## 2. Játékhurok

Két időlépték fut egymás mellett. A már meglévő elveket lásd a [játékmenet-tervben](erdogazdasag-jatekmenet.hu.md).

**Lassú kör, az erdőév:**

1. **Felmérés.** Az évi felmérés (`ForestYearSurvey`) frissíti minden részlet állományadatait.
2. **Esedékesség.** Az állományból adódik az esedékes beavatkozás:

   | Állapot | Esedékes beavatkozás |
   |---|---|
   | üres terület | ültetés |
   | csemetés, 0–10 év | ápolás |
   | fiatalos, sűrű | tisztítás vagy gyérítés |
   | középkorú, záródott | gyérítés |
   | vágásérett | fakitermelés (véghasználat) |

3. **Terv.** A játékos rendel munkát a részlethez, vagy elfogadja az ajánlottat. A terv a részleten marad (`StandTreatment`).

**Gyors kör, a munkanap:**

1. **Feltárás.** Ha a részlethez nem vezet út, előbb utat kell építeni.
2. **Végrehajtás.** A gép a bejáraton lép be, elvégzi a munkát, a faanyag a saranghoz, onnan a rakodóhoz kerül.
3. **Elszámolás.** Megjelenik a kitermelt térfogat, a költség és a maradó állomány.

A lassú kör a következő évben a megváltozott állományból indul újra.

**Részletállapotok.** A felület ezek szerint jelez.

| Állapot | Feltétel | Mit tehet a játékos |
|---|---|---|
| Nincs feltárva | `NoRoad` | utat tervez (ajánlott nyomvonallal) |
| Erdészet nem éri el | `TooFar` | erdészetet épít közelebb, vagy utat a meglévőhöz |
| Pihen | feltárt, nincs esedékes munka | semmi; a kártya mutatja, mikor lesz esedékes |
| Esedékes | feltárt, van ajánlott munka | munkát rendel |
| Tervezett | van terv, nincs gép rajta | gépet rendel, vagy vár |
| Folyamatban | gép dolgozik | követi, megállíthatja |
| Elvégezve | a munka idei, lezárt | eredményt néz |

## 3. Terepi megjelenés

Alapelv: **minden részletjel a talajon fekszik.** A terepháromszögeket követi, a lomb eltakarhatja. A képernyőtérben csak a címke és a fogópont van. Ez ma a saját és a javasolt részletekre is így működik (`Terrain.DrawCompartmentPlates`).

| Elem | Talajjel | Címke |
|---|---|---|
| Rögzített részlet | a saját színének halvány kitöltése, teljes színű határ | szám, közelről fafaj és kor |
| Javasolt részlet | fél erősségű kitöltés: zöld, ha úttal elért, piros, ha nem | csak rámutatáskor: „3. tölgy, 40–60 éves” |
| Rámutatott részlet | a kitöltés és a határ kivilágosodik | „12. részlet · tölgy 45 év · 3,2 ha · gyérítés esedékes” |
| Kijelölt részlet | borostyán, vastagabb határ | kártya a panelen, a terepen csak a szám |
| Állapotjel | kis ikon a részlet számcímkéjén: út nélküli, esedékes, tervezett, folyamatban, kész | — |
| Bejárat | kapujel azon az útcsempén, ahol a gép belép | — |
| Hiányzó út | a legközelebbi hálózattól a részlet széléig szaggatott „szellemút” | „Út kell · 7 csempe · ~X eFt” |
| Munka előnézete | a kijelölt törzsek talajgyűrűje (megvan) | „8 jelölt fa · 30%” |

**Távolság szerinti részletezés.** Távolról csak a kitöltés, a szám és az állapotjel látszik. Közelről a határ, a bejárat és a törzsjelek is.

**„Teendő” lencse.** A menedzsmentnézet új lencséje az esedékes munka szerint színezi a részleteket. Egy pillantásra látszik, hol kell ápolni, gyéríteni vagy vágni. Ugyanez a lencse jelenik meg halványan, amikor a játékos egy munkaeszközt választ.

## 4. Interakciók

1. **Kattintás egy részletre** bármely erdészeti eszközzel az egész részletet jelöli ki, nem a csempét. A panel a részletkártyát mutatja:
   - azonosító, terület, termőhely, állomány, egységesség;
   - az ajánlott munka kiemelve, alatta az Ápolás, Gyérítés és Fakitermelés gomb.
2. **Ha nincs út,** a munkagombok tiltottak, és megjelenik az indok. Helyettük egy **„Út tervezése”** gomb a szellemútból indítja az útépítő eszközt.
3. **Munkaeszköz előbb.** Ha a játékos előbb eszközt választ (például Gyérítést), csak az alkalmas és feltárt részletek világítanak, a többi elhalványul. Kattintásra jön az előnézet, Enterre a megbízás.
4. **Részletlétrehozás.** Szabad erdőre kattintva a panel felajánl két utat:
   - „Javaslat ide”: a környék javaslata;
   - „Kézi határ”: ecsettel festett, szabad alak, amely megvan.

   A talajon lévő javaslatra kattintva a játékos felveheti azt. Ehhez nem kell a listát nézni.
5. **Megosztás és összevonás.** A kártyán indítható. Megosztásnál egy egyenes vonal vágja ketté a részletet. Mindkét félnek és az összevont részletnek is egybefüggőnek kell lennie.

## 5. Megvalósítási sorrend

| Lépés | Tartalom | Átvételi próba |
|---|---|---|
| 1 | A javaslatok a talajon jelennek meg. **Kész.** | A javaslat a fák mögött takarásban van, nem úszik a lomb fölött. |
| 2 | A munkamegbízás tiltása út nélkül, az indok és az „Út tervezése” gomb. **Kész.** | `NoRoad` részletre nem megy ki parancs. Út építése után ugyanaz a gomb él. |
| 3 | Kattintásra az egész részlet kijelölődik, rámutatáskor kivilágosodik és címkét kap. Az erdészeti eszközök téglalapja is a talajon fekszik. **Kész** (az esedékes munka a címkéből még hiányzik, a 4. lépés hozza). | Bármely csempére kattintva ugyanaz a kártya nyílik. |
| 4 | Esedékesség az állományból, állapotikon és „Teendő” lencse. **Kész:** az évi felmérésből jön az erdész javaslata (`DueWork`), ebből és a hozzáférésből a részlet állapota (`StateOf`). A névcímke mellett állapotikon, rámutatáskor az állapot szövege. A Teendő lencse állapot szerint színezi a részleteket, munkaeszközzel csak az arra a munkára esedékes részletek maradnak teljes színben. | Egy 45 éves tölgyes „gyérítés esedékes”, egy friss ültetés „ápolás esedékes”. |
| 5 | A javasló konvex darabokra vág (az A döntés), ehhez méretkorlát. **Kész.** | Minden javaslat konvex, és határon belül felvehető. |
| 6 | Szellemút és bejáratjel. **Kész:** út nélküli részlet kártyáján a legközelebbi úttól a részlet széléig tartó földút szellemként fekszik a talajon (`RoadNetworkPlan.ToCompartment`), az „Út építése” gomb pontosan ezt a szakaszt építi meg. A kijelölt részlet bejáratán gépikon áll. | A szellemút ugyanazt a nyomvonalat adja, mint a megépített út. |
| 7 | Megosztás és összevonás. **Kész:** a kártyán a „Megosztás” a hosszabbik tengely közepén két konvex félre vágja a részletet (az egyik megtartja a számot, a másik új részlet lesz), a „+ #N” gomb összevonja a szomszéddal, ha az unió konvex marad. Vadkerítés, munkaterület, kezelési terv, erdészi munka vagy fuvar esetén a gomb tiltott és megmondja, miért. A számozás 1..N marad. | A mentés visszatöltése után a határok és a tervek megmaradnak. |

## Források

- [FAO – erőforrás-meghatározási útmutató (compartment, sub-compartment)](https://www.fao.org/4/w8212e/w8212e05.htm)
- [FAO – erdőgazdálkodási tervezési útmutató](https://www.fao.org/3/w8212e/w8212e07.htm)
- [69/2016. (X. 14.) FM rendelet (0,5 ha feletti hagyásfacsoport külön részletben)](https://njt.jog.gov.hu/jogszabaly/2016-69-20-11)
- [45/2015. (VII. 28.) FM rendelet (erdőtervezési elvek)](https://njt.jog.gov.hu/jogszabaly/2015-45-20-11)
- [Erdészeti Lapok, 1994 – feltártság fm/ha](https://erdeszetilapok.oszk.hu/01367/pdf/EL_129_07_1994_230-231.pdf)
- [Erdészeti Lapok, 1986 – optimális útsűrűség és közelítési távolság](https://erdeszetilapok.oszk.hu/00820/pdf/EL_1986_05_206-209.pdf)
