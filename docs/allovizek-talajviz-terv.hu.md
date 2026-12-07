# Állóvizek, talajvíz és elöntés – terv

Cél: a csatornák és tavak hassanak a környezetükre, és a víz mennyisége változzon az időjárással.

- A víz körül egy **parti sávban** emelkedjen a talajvíz, és ez hasson a fákra.
- A parti sáv legyen látható a térképen és a 3D nézetben is.
- Sok eső után **emelkedjen a tavak vízszintje**, és mélyebb területeket elönthessen.
- Egy fennsíkon, ahol medence van és a talaj agyagos, **kis tó alakulhasson ki**.

Ellenőrizve: 2026-12-01.

## 1. Ami már megvan

A legtöbb építőelem már megvan a játékban. A terv ezeket köti össze, és nem épít új, párhuzamos rendszert.

| Elem | Hol van | Mit tud ma |
|---|---|---|
| Csempénkénti vízkészletek | `EnvironmentSystem`: korona-, felszíni, gyökérzóna- és mélyvíz | Fix 0,5 s-os lépés, a vízmérleg ellenőrzött, az eső és a források is be vannak kötve |
| Vízáramlások | `water.precipitation`, `.infiltration`, `.runoff`, `.drainage` … szerkeszthető gráfok | A víz a szomszédokra folyik le. **Állóvízbe érve viszont kifolyik a rendszerből, elvész.** |
| Talajfüggő beszivárgás | talajprofil (`soil.profile`) | Agyagon lassú, homokon gyors |
| Hatás a fákra | `water.stress`, `water.drought`, `water.waterlogging` | Vízhiány és pangó víz is csökkenti a növekedést, fafajtól függő érzékenységgel |
| Medencék vízmegosztása | `BasinStorage` | Ha adott vízmennyiség van egy medencében, kiszámolja a vízszintet. Két medence a közös küszöbük felett ér össze. |
| Megtartott vízmélység | `Hydrology.RebuildWork(retainedDepths)`, ellenőrzőpont | A tavak vízmélysége terepszerkesztés és mentés után is megmarad |
| Pocsolya megjelenítése | `Terrain.FloodRender`, a felszíni víz legalább 3 mm-től | A felszíni víz kék filmként látszik |
| Víz lencse | `ManagementView.Lens.Water`, három alréteggel, a 3D nézetre és a térképre is | Vízellátottságot, aszályt és pangó vizet mutat |

**A hiányzó láncszem:** a talajvíz-szimuláció (`EnvironmentSystem`) és a tavak vízszintje (`Hydrology`) nem cserél vizet egymással.
- A lefolyó víz az állóvízbe érve **elvész**. Ezért az eső nem tudja megemelni a tó szintjét.
- A tó vize nem szivárog ki a part felé. Ezért a tónak nincs hatása a környezetére.

## 2. Terv: egy körforgás, két irányban

```
eső ─► felszín ─► lefolyás ─┬─► állóvíz tárolója (medence térfogata) ─► BasinStorage ─► vízszint, elöntés
                            │                         ▲          │
                            └─ beszivárgás ─► gyökérzóna ◄── parti szivárgás ◄┘ (lejt a parttól)
                                                      │
                                                      └─► water.stress ─► fák
```

### 2.1 Medencék vízkészlete (új állapot, egy szám medencénként)

- **Befolyás:** a `water.runoff` gráf ma az állóvizekbe érő vizet könyvelt kifolyásnak számolja. Ehelyett **a medence vízkészletét növelje**. A víz így nem vész el, a vízmérleg zárva marad.
- **Kifolyás:**
  - a tó felszínéről párolgás, ugyanazzal a párologtató igénnyel, mint a csempéken;
  - a parti szivárgás (2.2 pont);
  - túlfolyás a küszöbön. Ezt a `BasinStorage` adja: a térképszélre nyitott medence elvezeti a többletet.
- **Új vízszint:** minden vízórában, vagyis 60 játék-másodpercenként, a medencék új vízkészlete átváltódik csomóponti mélységekre. Ezekből a meglévő `Hydrology.RebuildWork(retainedDepths)` szeletelve kiszámolja az új vízszintet. A medencéken belüli vízmegosztást és a küszöbök feletti összeolvadást a `BasinStorage` már tudja.
- **Elöntés:** ha egy tó vízszintje a pereme fölé emelkedik, a `BasinStorage` a vizet átadja a szomszéd, mélyebb medencének. Az így víz alá kerülő csempék állóvíz-csempék lesznek: kék vízfelszín, part, nedvesség.
  - Árvíz-szabály: elöntött erdőcsempén a `water.waterlogging` már ma is károsít.
  - Új elem nem kell, csak az, hogy a víz valóban ráfolyjon a csempére.
- **Apadás:** szárazságban a párolgás és a szivárgás csökkenti a vízkészletet, így a víz visszahúzódik. Enélkül a tavak csak nőnének.

### 2.2 Parti szivárgás és parti sáv

- **Új szerkeszthető gráf:** `water.bankSeepage`, áramlás az állóvíz tárolójából a csempe gyökérzónájába.
- **Bemenetei:**
  - távolság a legközelebbi állóvíztől: `water.bankDistance`, csempében;
  - a csempe talaja milyen magasan van a tó vízszintje felett: `water.bankHeight`, méterben;
  - a talaj vízvezető képessége (`soil.profile`);
  - a gyökérzóna szabad kapacitása.
- **Kiinduló képlet, csak becslés:**
  `szivárgás = 0,6 × max(0, 1 − távolság/3) × max(0, 1 − magasság/2 m) × vezetőképesség` mm/óra.
- **A „parti sáv” nem külön állapot.** Ahol a képlet nagyobb, mint 0, az a parti sáv. Így nincs mit szinkronban tartani, és terepszerkesztés vagy vízszint-változás után a sáv magától követi a vizet.
- **A távolság-mező:** a hidrológia minden újraszámolásakor (`Publish`) egy legfeljebb 3 csempe sugarú, szélességi bejárás számolja ki. Mindig ugyanabban a sorrendben fut, ezért determinisztikus. Csempénként két érték: távolság és a legközelebbi víz szintje.
- **Hatás a fákra:** nem kell új kód. A gyökérzóna több vizet kap:
  - a szárazságtűrő fafajok kevesebb aszályt kapnak;
  - a pangó vízre érzékeny fafajok közvetlenül a parton víztöbbletet. Ez a lucot sújtja, az égert és a fűzt nem, ha lesz ilyen faj.

### 2.3 Tó a fennsíkon

Ehhez nem kell külön szabály, a 2.1 pontból következik:

1. Agyagon lassú a beszivárgás, ezért a felszíni víz megmarad.
2. A lefolyás a zárt mélyedés aljára gyűjti, ahol pocsolyaként már ma is látszik.
3. **Új szabály:** ha egy zárt medence aljának felszíni vize átlép egy küszöböt (kiindulásnak 150 mm), a víz átkerül a medence vízkészletébe. Ettől kezdve rendes tó: vízfelszín, part, parti sáv.
4. Szárazságban a 2.1 pont apadása visszaalakítja pocsolyává, majd száraz talajjá.

A küszöb azért kell, hogy nem minden zápor után legyen tó. A csatorna-eszközzel egy ilyen tó le is ereszthető, ehhez semmi új nem kell.

## 3. Megjelenítés

- **Víz lencse, új alréteg „Parti hatás”:** a meglévő vízrámpával színezi a `water.bankSeepage` aktuális értékét. A lencse már most is megjelenik a térképen és a 3D nézetben (`DrawManagementOverlay`), új kirajzolás nem kell.
- **A 3D terepen magától is látszik:** a parti sáv nedvesebb talajszínt kap, mert a terepszín már a csempe nedvességéből számolódik.
- **Vízszint-változás:** a vízfelszín magassága a meglévő újraszámoláskor változik, vagyis vízóránként egy lépés. Ha ez ugrásnak hat, a vízfelszín magassága 2–3 másodperc alatt átúszhat az új szintre. Ezt csak akkor építsük meg, ha tényleg zavaró.
- **Napló:**
  - „A *X* tó vize kilépett a medréből”, amikor először lép elöntés;
  - „Kis tó alakult ki”, amikor a 2.3 pont küszöbe teljesül.

## 4. Amit szándékosan nem építünk

- **Igazi talajvízáramlás-modell**, rétegekkel és csempék közti víznyomással: drága, és a játékos nem látná a különbséget. A parti szivárgás ugyanazt a hatást adja egy szerkeszthető gráfból.
- **Külön elöntés-szimuláció:** a `BasinStorage` már kezeli a térfogatot, a küszöböket és az összeolvadást.
- **Külön parti sáv állapot vagy festés:** a sáv a szivárgás mezőjéből származik.
- **Minden vízlépésben újraszámolt tavak:** túl drága lenne. A tavak vízórában frissülnek, a csempék vízkészlete továbbra is 0,5 s-onként.

## 5. Mentés és visszajátszás

- **A medencék vízkészlete** a `TerrainMap` ellenőrzőpontjába kerül, a csomóponti mélységek mellé.
  - Mentett mező: a `StandingWaterVolume` medencénként, az alsó csomópont azonosítójával kulcsolva, így egyértelmű.
  - Régi mentésben ez a mező hiányzik. Ilyenkor a mentett vízmélységekből számoljuk ki, így nem kell átalakítási ág.
- **A szimulációs verzió** emelkedik (`forestycoon-simulation/…`), mert a lefolyás már nem kifolyás.
  - A régi, ellenőrzőpont nélküli mentések a régi viselkedéssel játszódnak vissza, a meglévő verziókapu szerint.
- **A szeletelés marad:** a medencék frissítése a vízóra munkaszeleteiben fut. Egy lépésben lefutó számítást nem használunk (lásd a csatorna-hibát).

## 6. Sorrend és elfogadás

**Állapot (2026-12-01):** az 1–2. lépés kész.
- A tavak már nem kifolyók.
- A felszíni vizüket vízóránként (`EnvironmentSystem.LakeSettleSeconds`) a `TerrainMap.ExchangeStandingWaterWork` a csomóponti mélységekbe teszi. A nyílt vízfelszín párolgását levonja.
- Utána a `Hydrology.RebuildWork(settle: true)` rendezi a vizet a meglévő `BasinStorage`-dzsal.
- Új mentett mező nem kellett. A futtatási verzió `2026-12-01.1`, a `2026-11-28.3` mentései állapotként betölthetők.
- Teszt: `StandingWaterExchangeTests`.

A 3. lépés is kész.
- Ha egy nem tó csempén a felszíni víz eléri a `TerrainMap.PondThresholdMillimetres` értékét (150 mm), ugyanaz a vízórás folyamat begyűjti.
- Zárt mélyedésben ebből tó lesz. Lejtőn a rendezés tovább folyatja a mélyebb medence felé, ezért külön „zárt-e a mélyedés” vizsgálat nem kell.
- Az, hogy agyagon tó lesz és homokon nem, a talajok beszivárgási képességéből adódik. Erre még nincs külön világszintű teszt.
- A 150 mm egyelőre rögzített érték, nem gráfparaméter.

A 4. lépés is kész.
- A `TerrainMap.BankFieldWork` minden hidrológiai újraszámolás után kiszámolja a parti sáv mezőjét, azonosító sorrendben, legfeljebb 3 csempéig. Az eredményt a `tile.bankDistance` és a `tile.bankHeight` szabálymező olvassa.
- Az új `water.bankSeepage` kezdőszabály ezekből a gyökérzónába juttat vizet: `0,6 × lecsengés a távolsággal × lecsengés a magassággal` mm/óra.
- Egyszerűsítés: a szivárgás nem csökkenti a tó vízkészletét.

Az 5. lépés is kész.
- A Víz lencse új „Parti sáv” alrétege a térképen és a 3D nézetben is látszik.
- Az erdőnaplóba két bejegyzés kerülhet: „Egy tó vize kilépett a medréből…” és „…kis tó alakult ki.” Mindkettőből legfeljebb egy két percenként. A `TerrainMap.FloodsStarted` és a `PondsFormed` számlálók nem mentődnek.

**6. lépés – mérés (2026-12-01).** Release build, egy tórendezés lankás, 10 szintes pályán, 20 mm esővel a tavakon.
A szeletek 256 munkaegységesek, és a mérés a tóoldali munkát nézi, nem a teljes képkockát.

| Pálya | Szárazság | Eső | Munkaegység esőben | Legrosszabb szelet |
|---|---|---|---|---|
| 64² | 26 ms | 100–130 ms | 0,27 millió | 2–3 ms (egy 28 ms-os kiugrás) |
| 128² | 100 ms | 0,8–1,1 s | 3,2 millió | 3–4 ms (szárazságban egyszer 11 ms) |
| 256² | 100–120 ms | 2,5–3,5 s | 48 millió | 1–8 ms (szárazságban egyszer 18–22 ms) |

- **A költség forrása:** a `BasinStorage` a teljes medencefán végigviszi a teli, folyó táplálta tavakról átbukó vizet. Az, hogy a tenger és a talajvízszintű tavak esője már nem indít rendezést, alig csökkentette.
- **Javítás:** a rendezés ritkább nagy pályán. A `SettleEveryHours` értéke `max(1, csempe / 4096)`: 64²-ig minden vízórában, 128²-n 4, 256²-n 16 vízóránként. A közben esett víz a mentett felszíni tárolóban vár, a párolgás az eltelt órákkal számol. Így 256²-n esőben átlagosan kb. 0,2 s jut vízórára, vagyis 60 játék-másodpercre.
- **A kiugrások:** a 10–28 ms-os egyszeri szeletek az első futásnál vagy szemétgyűjtéskor jelentek meg, nem ismétlődtek. Profilozással nem bontottam szét őket.
- **Ha ez kevés:** a `BasinStorage` csak a megváltozott medence részfáját rendezze. Ez nagyobb átalakítás.

1. **Lefolyás a medencébe, párolgás és túlfolyás.** A vízmérleg-teszt zárva marad. Egy zárt medencében az eső mennyiségével arányosan nő a vízkészlet.
2. **Vízórás vízszint-frissítés.** Teszt: sok eső után a tó szintje emelkedik. Ha átlépi a küszöböt, a szomszéd mélyedés megtelik (elöntés), szárazságban visszahúzódik. Determinisztikus: egyben és szeletelve futtatva pontosan ugyanaz jön ki.
3. **Tó a fennsíkon.** Teszt: agyagos, zárt mélyedésben tartós eső után tó lesz, homokon nem.
4. **Parti szivárgás és távolság-mező.** Teszt:
   - a parttól távolodva a gyökérzóna vize csökken;
   - a lucfenyő-szárazság a parton kisebb;
   - csatorna ásása után a mező a csatornát is követi.
5. **„Parti hatás” lencse, naplóbejegyzések, füstteszt-kép.**
6. **Nagypályás mérés** (`--site-response-benchmark`): a vízórás frissítés 256×256-os pályán. Szeletelve kell futnia, a képkocka-csúcsot külön mérni.

Minden új szám (a 150 mm-es küszöb, a 3 csempés és 2 m-es lecsengés, a 0,6 mm/óra) játékparaméter, nem mért erdészeti érték, és a gráfokban szerkeszthető.
