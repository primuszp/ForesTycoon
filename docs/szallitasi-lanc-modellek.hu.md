# A szállítási és feldolgozási lánc modelljei

A tőtől a kész áruig minden kézbeadásnál áll egy gép. A modelleket a `tools/cad/build_models.py` gyártja, a könyvtár
`own/models` mappájában vannak. Az üzemek és az erdészház be vannak kötve (lásd *Üzemek a telken*), a saját nyerges szerelvény
az alapértelmezett kamion, a `loader-landing` pedig a rakodókra építhető (lásd *Kinek kell rakodógép*). Az áruállások gépei
(`tip-pit`, `tank-loader`, `loading-chute`, `loader-bucket`, `forklift`, `forklift-clamp`, `weighbridge`) és a pótkocsik is működnek a játékban.
A feldolgozógépek (`log-deck`, `debarker`, `chipper-station`, `saw-line`) **még nincsenek bekötve**: rájuk nézve ez a leírás a bekötés terve; hogy melyik üzemnél hol állnak, azt a
[fogadóutak terve](fogadoutak-terv.hu.md) írja le.

## A lánc

| Lépés | Ki végzi | Modell | Mozgó csomópontok |
|---|---|---|---|
| Döntés, közelítés | processzor, forwarder, vonszoló | megvannak | |
| Rakodás a rakodón, **darus** kocsi | a kocsi saját darujával | `truck-crane`, `truck-crane-rear` | `crane`, `boom`, `stick`, `grapple`, `claw_l/r`, `outrigger_l/r` (a hátsó darusé még `cabin`) |
| Rakodás a rakodón, **daru nélküli** kocsi | külön rakodógép | `loader-landing` | `upper`, `cabin`, `boom`, `stick`, `grapple`, `claw_l/r`, `outrigger_0..3`, kerekek |
| Energiafa aprítása a rakodón | vontatott aprítógép, etetője a `loader-landing` | `chipper-mobile` → `semi-chip` | `roller`, `chute`, `spray`, `cargo_0..2` |
| Átvétel | hídmérleg mérőkapuval | `weighbridge` | `light_red`, `light_green` |
| Lerakodás, papírgyár | oszlopos villamos daru | `loader-pedestal` | mint a rakodógépé, talpak nélkül |
| Lerakodás, fűrészüzem | homlokrakodó rönkvillával | `loader-log` | `front`, `arm`, `tool`, `clamp`, `cargo_0..4`, kerekek |
| Adagolás | rönkasztal láncokkal | `log-deck` | `cargo_0..7`, +X felé lépnek |
| Kérgezés | kéregtelenítő dob | `debarker` | `drum`, `cargo_0..2`, `bare` (kérgezett rönk), `belt`, `bark` (kéregkupac) |
| Aprítás | telepített aprító | `chipper-station` | `flywheel`, `cargo_0`, `belt`, `spray`, `chips` (készlet) |
| Fűrészelés | szalagfűrész rönkkocsival | `saw-line` | `carriage`, `knees` (előtoló támok), `cargo_0`, `cant_0..3` (a rönk maradéka), `kerf` (a nyitott vágás), `blade`, `wheel_top`, `wheel_bottom` (X körül), `board_0..3` |
| Apríték, fűrészpor, szén, kaolin mozgatása | homlokrakodó kanállal | `loader-bucket` | `front`, `arm`, `tool`, `cargo_0` |
| Fűrészáru kiadása | targonca | `forklift` → `semi-flat`, `truck-light` | `mast`, `forks`, `cargo_0`, kerekek |
| Papírtekercs kiadása | tekercsfogós targonca | `forklift-clamp` → `semi-paper` | `mast`, `forks`, `cargo_0`, kerekek |
| Vegyszer kiadása | töltőállás | `tank-loader` → `semi-tank` | `arm` |
| Szén, kaolin fogadása | rács a fogadóakna fölött, a szalag a föld alatt fut | `tip-pit` | |
| Szén felrakása | fedett csúszda a silóból a kocsi fölé | `loading-chute` | |
| Önürítő szállítók | a pótkocsi maga | `semi-chip`, `semi-tipper` | `tipper` billen Y körül, `ram` (emelőhenger), `gate` (hátfal, felül csuklós) |

A fatelepen (`timber-yard`) az épület saját bakdaruja rakodik.

## Kinek kell rakodógép

A játékban négy rönkszállító vehető:

| Jármű | Ár | Hol rakodhat |
|---|---|---|
| Régi kék teherautó, 6 m³ (`OldTruck`, `truck-old`) | 37,5%-a | csak ahol rakodógép áll |
| Hátsódarus kocsi, 12 m³ (`CraneRear`, `truck-crane-rear`) | 70%-a | bármelyik rakodón, a saját darujával |
| Darus rönkszállító (`FleetVehicleType.Truck`) | a projekt kamionára | bármelyik rakodón, a saját darujával |
| Nyerges szerelvény, daru nélkül (`Semi`) | ennek 75%-a | csak ahol rakodógép áll; az üzemben a telep gépe szedi le |

- Rakodógép út menti rakodóra építhető, a kamionár feléért: a Járművek ablak *Rakodók* részében, vagy a fuvar kiadásakor,
  ha hiányzik. A mentésben a rakodó `Loader` jelzője; a régi kamionok darusnak számítanak, így a régi mentések változatlanul mennek.
- Egy gép egyszerre egy kocsit szolgál ki. A másik addig áll („A rakodógépre vár”).
- A mozgást mindkét esetben a `TruckCranePose` számolja, a rönkök ugyanazt a fogást követik. A darut (`OwnCrane`) a fogáshoz
  igazítja a gém, a szár és a forgatás szöge; ha a távolság nagyobb, a szár kitolódik. A klipekből a rakodógép csak a
  kitalpalt és a guruló állást használja.
- A darus kocsi daruja a `truck-crane` daruja, a pótkocsi közepén. A rakodógép odagurul a kocsi és a farakás közé,
  munka után 7 métert hátrébb áll, hogy a megforduló kocsi elférjen mellette.
- A fogadóutas üzem rakodógépe (a papírgyárnál és az erőműnél a `loader-pedestal`) mindig ott áll az állásnál. A fogadóút
  nélküli üzemé az első daru nélküli kocsival jelenik meg. Egyik sem kerül a mentésbe.

## Elhelyezés (méter, a gép saját kerete: X előre, Y balra)

- **Rakodó:** a `loader-landing` a kocsi mellett áll, középvonala 6,2 m-re a kocsiétól; a farakás a túloldalán, 7 m-re.
- **Aprító:** a `chipper-mobile` a `semi-chip` mellett, 3,5 m tengelytávra; a `chute` 180°-ot fordul a pótkocsi fölé.
- **Papírgyár:** `loader-pedestal` a rakodóúttól 4,3 m-re. A `log-deck` tőle 8,5 m-re; a vége és a `debarker` tengelye
  közt 5 m, a dob 7,9 m-rel előrébb: a rönk a vályú alacsony peremén gurul be. A `chipper-station` 90°-kal elforgatva a dob
  után, 12,8 m-re. A sor hossza a rönkasztaltól az aprítékkupacig kb. 38 m.
- **Fűrészüzem:** a `log-deck` a `saw-line` +Y oldalán, −90°-kal elforgatva, középpontja (−4,4; +5,6); a rönk a
  csúszdákon gurul a rönkkocsira.
- **Töltőállás:** a `tank-loader` 2,5 m-re a tartálykocsi tengelyétől.

## Forgásirányok

A gém, a szár, a kar, az oszlop és a kerekek a saját Y tengelyük körül fordulnak (`ModelParts` `roll`), az `upper`, `crane`,
`front`, `chute` és `arm` (a töltőállásé) Z, a karmok X körül. A csomópont eltolása a forgáspont. A `grapple`-t a gém és a szár
szögének összegével vissza kell fordítani, hogy függőleges maradjon.

## Alapanimációk

A mozgások név szerinti glTF-klipek magukban a GLB fájlokban; a `tools/cad/animate_models.py` írja bele őket, a
`build_models.py` minden gyártáskor meghívja. A motor a szarvasokéval azonos módon játssza le:
`pose.Evaluate("load", idő)`. A szerkesztő Könyvtár oldalán a **Lejátszás** listából választhatók.

**Közös ütem.** Egy munkaciklus 8 másodperc, ahogy a játék forwarder-klipjéé. A rakományt minden gép a ciklus **32%-ánál**
(2,56 s) fogja meg és a **77%-ánál** (6,16 s) adja át; aki átveszi, attól a pillanattól mutatja. Az együtt indított klipek ezért
összeérnek. A játékban ekkor kell a kocsi `cargoFill` értékét léptetni. Minden kerék 4 m/s-mal gördül; más sebességnél az
idő arányosan szorzandó (a klip `extras.metres` értéke az egy körben megtett út).

| Klip | Mit csinál | Hossz | Ismétlődik | Modellek |
|---|---|---|---|---|
| `drive` | gurul, menethelyzetben | egy kerékfordulat | igen | minden jármű és pótkocsi |
| `drive_empty` | ugyanaz rakomány nélkül | egy kerékfordulat | igen | homlokrakodók, targoncák |
| `steer` | bal véghelyzettől a jobbig: az idő a kormányszög | 2 s | kézzel | teherautók, `trailer-log`, rakodók, targoncák, Timberjack |
| `deploy`, `stow` | talpak le, fülke fel, gém munkába; vissza | 4 s | nem | `loader-landing`, darus kocsik |
| `load`, `unload` | egy rönk a farakásról a kocsira; vissza | 8 s | igen | `loader-landing`, darus kocsik |
| `load_bundle`, `unload_bundle` | ugyanaz köteggel: a rakodógép három, a darus kocsi két rönköt visz | 8 s | igen | `loader-landing`, darus kocsik |
| `grip` | a markoló tárva-nyitvától teljesen zártig: az idő a zártság | 1 s | kézzel | minden rönkmarkolós daru |
| `unload` | egy rönk a kocsiról a rönkasztalra | 8 s | igen | `loader-pedestal` |
| `feed` | egy rönk a farakásról az aprítóba | 8 s | igen | `loader-landing` |
| `pick`, `place` | felvesz; letesz (fél-fél ciklus) | 4 s | nem | homlokrakodók, targoncák |
| `work` | üzemel | 8 s többszöröse | igen | aprítók, `debarker`, `log-deck`, `saw-line`, `tank-loader`, üzemépületek |
| `work_saw` | a rönkasztal a fűrészkocsira adagol, 32 s-onként egyet | 256 s | igen | `log-deck` |
| `tip` | billent, a hátfal kinyílik, a rakomány kicsúszik, mögötte halom nő | 16 s | nem | `semi-tipper` |
| `weigh` | mérlegel, pirosról zöldre vált | 8 s | nem | `weighbridge` |
| `load`, `unload` | a köteg megfogása; elengedése | 8 s | nem | `timberjack`, `timberjack-winch` (`load`) |

A Timberjackek régi klipjei (`arch`, `grapple`, `steer`, `blade`, `winch`, `rotator`) megmaradtak.

Tudnivalók a bekötéshez:

- A sorrend: `drive` → `deploy` → `load` (ahányszor kell) → `stow` → `drive`. A pózok a váltásnál megegyeznek.
- Az egyszeri klipet a hossza **előtt** kell megállítani: a `Pose.Evaluate` a klip végén az elejére ugrik.
- A daruk, karok és villák szülő–gyerek láncot alkotnak, ezért ezeket `ModelParts`-szal nem lehet rajzolni.
- Az animációhoz tartozó `log`, `log_2`, `log_3`, `bare`, `spray`, `cant_*`, `kerf`, `bulk`, `slope`, `pour` és `heap` csomópont nyugalomban nulla méretű, csak a klipben látszik.
- A farakás teteje a `loader-landing` középvonalától balra 7 m-re, 1,5 m magasan van; a darus kocsiké 4,2, illetve 4,4 m-re, 1,1 m
  magasan. A `log-deck` az oszlopos daruval egy vonalban áll.
- A Blenderből újra kiírt modell klipjeit pótolni kell: `python tools/cad/animate_models.py own/models/timberjack.glb`.

**A rönkmarkoló.** A két karom fogai egymás között férnek el, mint az igazi markolókon. Egy rönknél a karmok a rönk alatt
túlzárnak egymáson, és a rönköt a fejhez húzzák; kötegnél addig zárnak, amíg a fa engedi, és alulról ölelik. A szöget a
`grasp()` számolja a fogak rajzából és a rönk sugarából. A markoló a farakás fölött nyit, lassan ereszkedik rá, csak a
letevés után enged, és visszaúton félig csukva megy. Útközben csillapított ingaként leng. A többi rönk csomópontja `log_2`
és `log_3`. Menet közben a rönk alja legalább 25 cm-rel a rakoncák fölött jár.

**A szalagfűrész.** A menet kezdetétől a rönk helyén már a két leendő darab látszik összetéve: `board_k` és `cant_k`. A szalag
így a fa belsejében fut, mögötte a sötét `kerf` mutatja a kész vágást. A menet végén a deszka a görgőkre dől, a kocsi hátramegy,
és a `knees` a következő vágásig tolja a maradékot. A vágások helye: `CUTS`.

**A billentő.** Ürítés közben a `cargo_*` helyett a `bulk` és a `slope` a rakomány, a `pour` és a `spray` a zuhanó anyag, a `heap` a
halom. A halom a klip végén teljes méretű; ha a kocsi elindul, a játéknak onnantól saját halmot kell a helyére tennie.

Az összeérést a `ModelClipTests` ellenőrzi. Több gép közös lejátszása képkockákba:
`ForesTycoon.Diagnostics --play-clips <jelenet.txt> <modellmappa> <kimenet>`; a jelenetfájl leírása a `ModelClipPreview` elején van.

## Üzemek a telken

A telek talaját, sövényét és útcsatlakozását a játék rajzolja (`EstateYards`), ezért az üzemmodellnek **nincs saját
alaplapja, kerítése, sorompója**. A modell homlokzata a −Y oldal; a játék ezt fordítja az út felé (`TimberFrames.Site`), és
ugyanez a keret viszi a rönkkészletet, a targoncát meg az erdészautókat.

- A telek mérete az üzem fajtájától függ (`ForestIndustryNames.PlotSide`): a papírgyár, a szénbánya, a kaolinbánya és a
  vegyiüzem 3×3, az erőmű 4×4, a többi 2×2 csempe. Így minden modell életnagyságú. A régi mentések üzemei a 2×2-es telkükön
  maradnak, ott a 44 m-es modellek 0,64-szeres méretűek, az erőmű helyén pedig a kisebb `biomass-plant` áll.
- Faátvevő üzemnél a homlokzat jobb fele a játék rönkkészleté: x > −2,6 m, a telek szélétől 2–5 m-re. Ide nem kerülhet semmi.
  A készletből legfeljebb három rakás (63 rönk) látszik, ennyi fér a telekre.
- Az üzem elé, a telek és a közút közé egyirányú [fogadóút](fogadoutak-terv.hu.md) kerül, ha van neki hely; a kocsik azon állnak
  meg, a `weighbridge` mérlegen, és a rönk az üzem rakására kerül. A Tab az elhelyezéskor 90°-kal fordítja az üzemet.
- Az erdésziroda egyetlen kapuja a homlokzat bal végén van; a behajtó és a három parkolóhely ehhez igazodik.
- Ha a projekt nem köt mást a szerephez, a könyvtár saját modellje jelenik meg (`WorldContentRenderer.OwnModel`), nélküle a
  megvásárolt, végül a beépített rajz. Az uradalmi fűrészmalom a `water-sawmill`.
- **Kéményfüst:** a modellben a `smoke…` nevű üres csomópont a kémény, a `steam…` a gőz szája; a léptéke a sugara. A generátorban a
  `VENTS` sorolja fel őket, és kötött, idegen modellben is működnek. Csak a dolgozó üzem füstöl (`Sawmill.Running`): az, amelyik
  felépült, és megvan mindene a következő adaghoz; a bánya, a vegyiüzem és a felvásárló mindig. A füst a széllel dől, éjjel elsötétül.
- **Mozgó üzemek:** ha az üzem modelljében van `work` klip, a játék addig játssza, amíg az üzem dolgozik; induláskor és leálláskor 12 s
  alatt gyorsul fel, illetve lassul le (`WorldContentRenderer.Stoke`). Az erdésziroda zászlaja mindig leng.
- A szerelvény alapból `truck-tractor.glb` + `semi-log.glb`; a tartalomkönyvtárban más vontató és pótkocsi is köthető hozzá.

Ellenőrzés a játék saját rajzolójával: `ForesTycoon.Diagnostics --models-in-play <jelenet.txt> <kimenet>`; a jelenetfájl
leírása a `ModelsInPlayPreview` elején van.

## Teljesítmény

A gépek a megvásárolt könyvtár módján készülnek: **mozgó részenként egy háló, egy anyag**, a szín közös palettaképből jön.
Csak az a modell kap sima színt, amelyet a `ModelParts` rajzol (a generátor `PLAIN` listája). A palettás modellt `AnimatedModelRenderer`-rel vagy
`TexturedTruckModel`-lel kell rajzolni; a `ModelParts` csak sima színt olvas, vele fehér lenne.

A modell árnyalója (`modelMaterial`) a kékesszürke színeket ablaküvegnek veszi. A generátor ezért hibával leáll, ha ilyen szín
nem ablakra, kijelzőre vagy vízre kerül (`looks_like_glass`).

Mérve (RTX 5060, 1920×1080, 4× élsimítás, csak a járművek, talaj, árnyék és szimuláció nélkül, 200 darab):

| Modell | Rajzolási hívás | Háromszög | Képkocka |
|---|---|---|---|
| a játék mostani rönkszállítója | 6 600 | 1,78 millió | 3,3 ms |
| `truck-crane-rear`, színenként külön hívással (régi) | 21 000 | 1,17 millió | 15,3 ms |
| `truck-crane-rear`, palettával | 8 200 | 1,86 millió | 4,6 ms |
| `truck-crane` | 6 600 | 1,54 millió | 3,9 ms |
| `loader-landing` | 3 200 | 1,55 millió | 2,1 ms |
| `truck-tractor` / `semi-log` | 1 400 / 7 000 | 0,85 / 1,13 millió | 1,8 / 3,8 ms |

Az üzemek részletesebbek, mert kevés áll belőlük egy pályán: a 2×2-es telken 7–13 ezer, a 3×3-ason 18–25 ezer, az erőműnél
32 ezer háromszög (a megvásárolt épületek 4–15 ezresek). Kilenc üzem egy képen, 600 m szélesen, talajjal és árnyékkal: 13,1 ms, a
harmadakkora régi modellekkel 12,1–12,8 ms. Mérés: `time` sor a `--models-in-play` jelenetében.

A kidolgozottabb kocsik (fülke hátfala, keréktárcsa, légtartályok, szálanként rakott fűrészáru) 10–80%-kal több háromszögből állnak,
ugyanannyi hívással: 240 jármű a játék saját képén 12,5 ms, előtte 12,7 ms. A vasúti kocsi `PLAIN` modell, ott minden szín külön hívás
minden mozgó részen: ezért kap a kerék két, a forgóváz három színt.

A hívások nagy része a külön csomópontú rönk. Ha ez szűk lesz, a teljes rakományt egy hálóba kell vonni, amíg nem mozog.

Mérés: `ForesTycoon.Diagnostics --vehicle-crowd-benchmark <kimenet> <modell.glb> ...`
