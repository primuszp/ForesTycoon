# Járműmozgás és forgalom – megvalósítási terv

**Cél** A meglévő közlekedés és a vele közös editor fejlesztése a jóváhagyott [terv](../specs/2026-12-27-jarmumozgas-es-forgalom-design.md) alapján.

**Szerkezet** A VehicleSystem dönt, a jármű saját fizikája hajtja végre a döntést. A térképen a közúti gráf egészül ki, a szimuláció és a kirajzolás azonos szélességgel dolgozik. .NET 8, C#, OpenTK, ImGui, xUnit.

## Kipróbálás

- **Játék** · Az útépítésnél a **Kitérő** eszközzel húzz ki egyenes szakaszt meglévő földúton vagy makadámon. A két végén egy-egy csempe az átmenet. Az előnézet mutatja a fennmaradó hasznos hosszt és a költséget. A **Kitérő bontása** csak a szélesítést távolítja el. Foglalt úton a játék elutasítja a munkát. Vasúti átjáró létesítése előtt előbb bontsd el az érintett szélesítést.
- **Pályaszerkesztő** · A Térkép nézetben a **Kitérő** eszköznél kattints a már megépített út két végpontjára. A művelet visszavonható. A kitérő külön szerepel a forgatókönyvben, az alapút burkolata és kopása megmarad.
- **Járműszerkesztő** · A **Járművek → Mozgáspróba** alatt válaszd ki a tehergépkocsit. A **Találkozás kitérő nélkül** és a **Találkozás kitérővel** ugyanazt a forgalmi feladatot hasonlítja össze. A **Követés** próbában a mért és kívánt rés figyelhető. A fékezési próbában az áthaladó vonat fogja meg a sort.
- **Régi mentés** · A 20-as verzió 2026-12-19.1 futásidejű, teljes pillanatképe közvetlenül betölthető. Mentéskor már a 21-es formátum készül. Csak parancsnapló vagy a mentésnél korábbi pillanatkép esetén az új szabályokkal történő ismétléshez külön import szükséges. A célfájl ne létezzen. Más régi verziók nem kerülnek automatikus átalakításra.

```sh
dotnet run --project ForesTycoon.Diagnostics -c Release -- --import-legacy-save regi.json uj.json
```

## Közös követelmények

A határfeltételek és az értékek a terv azonos sorszámú munkarészei szerint érvényesek. Az ellenőrzés öt kritikus esete a nulla sorszámú csempe, a nulla követési rés, a rövid sziget, a belógó pótkocsi és a régi futásidejű verzió. Minden rész előtt a hibát mutató teszt, utána ugyanaz zölden, majd kapcsolódó regressziós csomag következik.

- [x] **1. Editor és modellek.** MotionTrialTests ellenőrizze a 2-es típus lerakodásának 25 és 50 százalékát. MotionTrial.Focus a munka tényleges helyét kövesse. A VehicleGeometryView.Motion és a MotionTrial.Motions mind a kilenc típushoz vizsgálja a próbákat és a kiválasztott modellt. Ellenőrzés mindkét készlettel a terv diagnosztikai parancsával.
- [x] **2. Hosszanti mozgás.** VehicleSystem.Traffic, Vehicle, VehicleDynamics, GameTuning. Azonos vezető távolságánál a nagyobb zárósebesség nagyobb fékezést váltson ki. A mintát a BeginTrafficStep törli, a korlát a meglévő Step bemenete. Szabad úton egyezzen a korábbi mérés. A vezető nélküli korlát törölje a korábbi akadály azonosítóját.
- [x] **3. Kitérő.** RoadNetwork és TerrainMap, RoadNetworkPlan, TerrainCommands, WorldCommandFactory, térképes eszközök és forgatókönyv. Egyetlen jelölés, változatlan burkolat, visszafordítható szélesítés. Egy csempét, vasutat és fedezet nélküli építést vissza kell utasítani. Ellenőrzés a RoadNetworkPlanTests és WorldInteractionControllerTests körével.
- [x] **4. Foglalás.** VehicleSystem.Claims, RightOfWay, Machines, Passing, Clearance és ForestryLogistics. Kétirányú forgalom, konvoj, gép és sorompó esetén a teljes testnek szabad kijárat kell. RoadTrafficTests és RoadMannersTests vizsgálja a várakozás végét és a térbeli átfedést.
- [x] **5. Mentés és manőver.** WorldSaveData, WorldSystemsCheckpoint, RigPathFollower és Depot.Motion. Vizsgálni kell az eltérő mentésverziót, a manőver közbeni visszatöltést és a szűk fordulót. A helyi keresés nem írhat a futó mechanikába.
- [x] **6. Integráció.** A közúti tempó mérése és a diagnosztika után minden próbát megismétlünk. A záró ellenőrzés a `dotnet test ForesTycoon.Tests -c Release` parancs, az editoros próbák, a mentési és a terhelési mérések. A tényleges eredményt és az eltéréseket külön jegyezzük fel.


## Kipróbálás

1. A játék útépítő eszközei között válaszd a **Kitérő** gombot. Húzd végig egyenes, összefüggő földúton vagy makadámon. A két végén egy-egy csempe az átmenet. Az előnézet jelzi a használható hosszt, a költséget és az akadályt. A **Kitérő bontása** csak a szélesítést szedi fel. Meglévő kiszélesedéshez nem kell új jelölés.
2. A térképszerkesztő **Kitérő** eszközével kattints a két végpontra. A szélesítés a forgatókönyv része lesz. Kitérő nélküli pályán a szűk szakaszt a két irány felváltva használhatja.
3. Az editorban a **Mozgáspróba** lapon válaszd ki a típust és a helyzetet. A kamionnál hasonlítsd össze az egysávos utat a kitérőssel. Figyeld meg a feltartó járművet és a várakozás idejét. A modell adatai között a hiányzó kötések is megjelennek.
4. A teljes v20-as pillanatkép közvetlenül betölthető. Ha a mentéshez naplót is újra kell játszani, külön fájlba importálható a `dotnet run --project ForesTycoon.Diagnostics -c Release -- --import-legacy-save regi.json uj.json` paranccsal. Az új fájlnév még ne létezzen. A napló az új szabályokkal fut le, így az eredménye eltérhet a korábbi programétól.

### Vontató és félpótkocsi cseréje

Az editor tartalomkönyvtárában nyisd meg a kívánt modellt. A **Szerep** részen válaszd a **Rönkszállító vontató** vagy a **Rönkszállító félpótkocsi** szerepet. A választható vontatók a `truck_001`–`truck_004`, a két félpótkocsi a `truck_trailer_001` és a `truck_trailer_004`. A 001-es nyitott alvázú, a 004-es rakoncás. A kötés a szabályprojektben marad, az eredeti GLB fájlok érintetlenek.

- Ha csak vontatót választasz, a 004-es félpótkocsi kerül mögé. Ha csak félpótkocsit választasz, a 001-es vontató húzza. A két kötés törlésekor visszaáll a szokásos teljes modell.
- A rönkök a könyvtár `log_002.glb` fájljából készülnek. Hiányzó alkatrésznél a játék az elérhető teljes szerelvényt használja. A Mozgáspróba jelzi a helyettesítést.
- A 12 külön kerék forgását és a félpótkocsi fordulását a meglévő járműfizika vezérli. A fizikai tengelyprofil beállításait a modell kiválasztása önmagában nem változtatja meg.
- A `cart_001` kézi talicska. Telepített modell esetén a fűrészüzem udvarán jelenik meg a targonca mellett. Önálló fuvarfeladatot nem kap.

## Megvalósítási megjegyzések

Az útkereső a becsült menetidőt a teherautó alapértelmezett költséggráfján keresztül kapja. Az egyedi gráf megmarad. Egy gráfél értékelésekor az előző útszakasz iránya nem ismert. Ezért a fékezés becsléséhez egységesen 6,3 csempe áll rendelkezésre. A tényleges kanyar és a cél előtti lassítás a jármű útvonala alapján történik. Kellően hosszú egyenes szakaszon a padkára húzódást a rendelkezésre álló koronaszélesség korlátozza a szabványos, 2,55 méteres modellnél. Szélesebb, tükröket is tartalmazó fülkénél a testek elválasztása elsőbbséget élvez.

A foglalás minden döntéskor a fizikai helyzetből épül fel. A csomóponti időbecslés csak a sorrendet befolyásolja. A szerelvény végét, a sorompót és a szabad kijáratot külön ellenőrzi a rendszer. Az út nélküli tolatásra nincs engedély. A helyi keresés legfeljebb 4096 állapotból, legfeljebb 32 méteres manővert állít össze. A bejárható útkoronát és a teljes szerelvény mozgását is ellenőrzi. Sikertelen kereséskor a jármű megáll. A korrekció az aktuális nyomvonalra tér vissza. Egy már eleve egymással szemben beszorult régi járműpár automatikus kimentése tetszőleges útgeometrián nem garantált.

A kirajzolás a meglévő kormányzásra, futóműre, kerékforgásra, csuklókra, rakományra és munkafázisokra támaszkodik. Merev helyettesítő modellnél a követő jármű a fizikai szerelvény utolsó kerekének is hagy helyet. A mentett testméretek a modellcsere után is mérvadók. A csereháló arányosan kicsinyíthető a mentett méretekhez. A merev háló részeit önálló kötés nélkül nem lehet külön forgatni. A dózer és a billencs az útépítés munkafázisait követi. A targonca és a telepi rakodó továbbra is az udvarban látható.

## Ellenőrzés és mérések

- A záró Release futásban 3244 teszt sikerült, 0 hiba, 0 kihagyás. A külső modellkönyvtár bekapcsolásával mind az 57 célzott modell-, megjelenítési és csomaglista-teszt is sikerült, köztük a nyolc párosítás. A két futás átfed. A hat fuvarpróba megismétlésekor a mennyiségek, várakozások és útvonalváltások száma megegyezett.

- A játék és az editor külön Windows x64 Release fordítása is sikerült. A grafikus ellenőrzés macOS arm64 gépen, OpenGL-lel történt. A közút, a kamion és a mentés diagnosztikai próbái is sikerültek.
- Az eredeti b2797b6 kód 130. lépésénél írt v20-as világot betöltöttük. Az egyik futás közvetlenül haladt tovább. A másikban 31 lépéssel későbbi végidőt megadva külön import készült, majd a v21-es változat újra betöltődött. További 300 közös lépés után a két mentés mind az 1 301 775 bájtja megegyezett. Ez a mérés az új kód folytatásait hasonlítja össze.
- A kitérős teszt 1×, 4×, 16× és 48× mellett mindkét kamion célba érését és az átfedés hiányát ellenőrzi. A kitérő nélküli próbában két kamion azonos várakozási idővel indult. Minden vizsgált sebességnél a rakott érkezett elsőként, és a 132,8 másodperces próba végéig a másik is célba ért. Mindkét jármű megtartotta a rakományát, az út végén állt, és a teszt egyetlen mintában sem talált átfedést. Az editor mintapályáján a kitérő nélküli 12,2 másodperc 6,4 másodpercre csökkent. Ez egyetlen pálya eredménye. Nem következik belőle, hogy minden pályán ekkora nyereség érhető el.
- A kilenc típus 44 próbája két készlettel, három időponttal összesen 264 képet ad. A két modellkészlettel négy próba időtartama tért el. A követés és a foglalt kijárat 0,1 másodperccel hosszabb, a fékezés 0,3 és a telephelyi tolatás 1,3 másodperccel rövidebb a külső modellel. A külön modellvizsgálat 45 GLB fájlt érint. Mind a 45 modell megjelenik játékbeli jelenetben, 42 mozgáspróbában, 3 az udvaron. A külső fájlokkal mind a nyolc vontató–félpótkocsi párosításnál ellenőriztük a szerelvény felépítését, a rakomány helyzetét, a kerekek forgását és a kanyarpróba visszatekerhetőségét. Két kisteherautó merev, két markoló lánctalpas. Ezeknél nincs külön kerékforgás.

### Fuvarozási terhelés

A `--haul-benchmark` 1800 lépés alatt két üzemnek leszállított fa mennyiségét méri. Mindkét üzem kapott fát a futás második felében is mind a hat új esetben. A régi változat a bővített pályán 40 kamionnál ezt a feltételt nem teljesítette. A rakodó előtt várakozó szerelvényt a szomszédos kapuban várakozó kamionok már indulás előtt megelőzték a foglalásban. A javítás az előtéren álló járművet engedi először rakodni.

| Pálya | Kamion | b2797b6 | Első átalakítás | Javítás után |
|---|---:|---:|---:|---:|
| Alap | 3 | 100,00 m³ | 100,00 m³ | 100,00 m³ |
| Alap | 12 | 149,72 m³ | 148,61 m³ | 175,00 m³ |
| Alap | 40 | 149,72 m³ | 148,61 m³ | 175,00 m³ |
| Bővített | 3 | 100,00 m³ | 100,00 m³ | 100,00 m³ |
| Bővített | 12 | 215,00 m³ | 194,72 m³ | 215,28 m³ |
| Bővített | 40 | 125,00 m³ | 194,72 m³ | 215,55 m³ |

**Mi történt 12 kamionnál?** A 2-es kamion még az üzemnél állt, amikor visszaútra lefoglalta a 21-es csempe rakodóját is. A 10-es kamion már ott várakozott. A nullától számozott naplóban az első rakományrész eredetileg az 1227., az első átalakítás után csak az 1563. lépésben került fel. A 10-es így a mérés végéig el sem indult.

Most a visszaútra csak készülő, távoli kamion a meglévő rakodási sorrend szerint engedi előre a helyben régebb óta váró járművet, ha van készlet és a fuvar indítható. A már úton lévő járművek elsőbbsége és a foglalt terület védelme megmarad. A 10-es kamion az 1329. lépésben kezdett rakodni és az 1744. lépésben lerakodni. A két üzem 90,28 és 125,00 m³-t vett át. A várakozás átlaga 163,2-ről 163,8 másodpercre változott. A kiszolgálás sorrendje javult. A mérés egyetlen pályapárra vonatkozik.

A `RemoteReturnsLeaveRoomForOlderLoadsOnTheExpandedTrack` teszt 12 és 40 kamionnál is ellenőrzi a legalább 215 m³-es összesített szállítást és mindkét üzem ellátását a második 900 lépésben.

### Hosszabb fuvarpróba

Ugyanezen a bővített pályán külön mérésben 10 800 lépésig folytattuk a futást. A 12 kamionos esetben a javítás 49,99 m³-t hozott vissza. A b2797b6 változathoz viszonyítva egy teljes, 25 m³-es rakomány az elmaradás. A két üzem mindkét javított futásban minden 1800 lépéses időszakban kapott fát. A 40 kamionos korábbi változatokban legalább az egyik üzem ellátása leállt.

| Kamion | b2797b6 | Első átalakítás | Javítás után |
|---:|---:|---:|---:|
| 12 | 949,99 m³ | 875,00 m³ | 924,99 m³ |
| 40 | 475,00 m³ | 325,00 m³ | 1 024,99 m³ |

A hosszú méréshez a diagnosztikai program külön munkapéldányában a `TrafficRuleBenchmark.RunHauls` lépésszámát 10 800-ra emeltük, és 1800 lépésenként rögzítettük a beérkezéseket. A normál diagnosztika továbbra is 1800 lépést futtat. A helyi galéria mellett a `fuvar-hosszu.tsv` tartalmazza a két üzem külön eredményeit.

### A forgalmi döntés ideje

Az első átalakítás után, a rakodási sorrend javítása előtt a PlanTraffic futási idejét külön mértük azonos, rögzített járműhelyzetben. Tíz párhuzamos makadámúton a kamionok négy csempénként álltak. A mérés 200 bemelegítő lépés után háromszor 500 döntést futtatott 1/30 másodperces időlépéssel, macOS arm64 gépen, Release módban, a DOTNET_TieredCompilation=0 beállítással. A táblázatban a három sorozat 95. percentilisének mediánja és az egy döntésre jutó bájtok mediánja látható. A teljes világ frissítése és a kirajzolás ezen kívül történik.

| Kamion | b2797b6 | Új | Memóriafoglalás lépésenként, régi → új |
|---:|---:|---:|---:|
| 10 | 0,0055 ms | 0,0061 ms | 1696 → 1728 bájt |
| 50 | 0,4441 ms | 0,1199 ms | 4896 → 4928 bájt |
| 100 | 1,1765 ms | 0,2800 ms | 8896 → 8928 bájt |

A 10 járműves esetben a 0,6 µs többlet 10,9%, így meghaladta a tervben megjelölt 10%-os vizsgálati határt. Az 50 és 100 járműves esetben a mért idő 73, illetve 76 százalékkal csökkent. A különbségből nem becsülhető meg egy teljes pálya képkockasebessége.

### A vizsgálatok megismétlése

A külső könyvtár modellvizsgálatához a FORESTYCOON_CONTENT_DIR változóval lehet megadni a könyvtárat. A vizsgálat ideiglenes szabályprojektet használ.

```sh
dotnet test ForesTycoon.Tests -c Release
dotnet test ForesTycoon.Tests -c Release --filter 'FullyQualifiedName~ContentManifestTests|FullyQualifiedName~MotionModelTests|FullyQualifiedName~VehiclePresentationTests'
dotnet run --project ForesTycoon.Diagnostics -c Release -- --road-network-smoke-test
dotnet run --project ForesTycoon.Diagnostics -c Release -- --haul-benchmark
dotnet run --project ForesTycoon.Diagnostics -c Release -- --truck-smoke-test
dotnet run --project ForesTycoon.Diagnostics -c Release -- --checkpoint-smoke-test
dotnet run --project ForesTycoon.Diagnostics -c Release -- --editor --motion-trial 0 PassingPlace artifacts/traffic-check '25%,50%,75%' 9
dotnet run --project ForesTycoon.Diagnostics -c Release -- --editor --motion-bindings artifacts/traffic-check/bindings
```

## Fenyves vegyes forgalmi próba

A 64 × 64-es pályán két erdészeti iroda közti aszfaltút szolgál a települések közti forgalom bemutatására. Négy másik iroda a fűrészüzemekkel közös utakon küld autókat. A személyautók az erdészek útkeresését és járműfizikáját használják. A járatot az erdész célállomása jelöli ki. A felmérések és a kitermelés befejezhető feladatok, az irodaközi járatok ismétlődnek.

A részletes modellekhez a játék külső modellkönyvtárát kell megadni a `FORESTYCOON_CONTENT_DIR` változóban. A generátor a megadott mappába ír, az azonos nevű korábbi próbát felülírja.

```sh
dotnet run --project ForesTycoon.Diagnostics -c Release -- --mixed-traffic-estate artifacts/fenyves
dotnet run --project ForesTycoon -c Release -- --world artifacts/fenyves/fenyves.json --focus-tile 800
```

A **C** billentyű a következő úton lévő autóra kapcsol. Az erdészet ablakában a **Követés** gombbal külön jármű is kijelölhető. Az **Esc** visszaadja a kézi kamerát.

Az 1650. lépésben készül a mentés. A próba visszatölti, majd a 10 800. lépésig folytatódik. A `traffic.tsv` 150 lépésenként rögzíti a pillanatnyi létszámokat és az addigi teljesítményt. Az előzés számlálója a mozgó autó melletti manőver megkezdésekor nő. A `contacts.log` minden lépés végén a közúton lévő kamionok, pótkocsik, személyautók és furgonok burkolótesteinek átfedéseit naplózza. Egy hosszan fennálló átfedés több sor. Az erdei munkagépek munkavégzését külön ellenőrzi a program.

A mentésből az OpenGL megjelenítővel készíthető felvétel. Az első szakasz valós időben mutatja a kanyart és az előzést, a munkafolyamatok kétszeres sebességgel láthatók.

```sh
dotnet ForesTycoon.Diagnostics/bin/Release/net8.0/ForesTycoon.Diagnostics.dll --film-traffic artifacts/fenyves \
  | ffmpeg -f rawvideo -pix_fmt rgb24 -s 1280x720 -framerate 30 -i pipe:0 -vf vflip -an \
    -c:v libx264 -crf 16 -pix_fmt yuv420p -movflags +faststart artifacts/fenyves/Fenyves.mp4
```
