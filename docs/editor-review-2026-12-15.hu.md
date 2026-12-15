# A ForesTycoon szerkesztőjének állapota

**2026. december 15. · Windows · 45ded29 · egy pályakészítő, helyi fájlok, külön játék- és editorfolyamat**

A szerkesztő használható szabályok és játszható pályák készítésére. Mind az öt szállított pálya építési hiba nélkül betöltődött, mind a kilenc küldetés értéke olvasható volt. Kiadás előtt három problémát kell rendezni. A rakott teherautó megsértheti a szerkesztett útengedélyt, a hibás küldetés pedig induláskor teljesülhet vagy kiértékelhetetlenné válhat.

## Mit tud ma?

| Terület | Ellenőrzött működés | Határ |
|---|---|---|
| Játékszabályok | Gráfok, görbék, hatások, próbák, piszkozat, alkalmazás a játékban. Az útkopási szabály megváltoztatása módosította a mért kopást. A mentés és a parancsok visszajátszása megőrizte a változtatást. | A beépített ellenőrzés 390 bekötési pontot, 158 hangolható számot, 67 szerkeszthető motorszabályt és 98 jelenetadatot talált lefedve. A 19 motoroldali terület között van az útkeresés és a fizikai tengelygeometria. Ez a felületek meglétét méri. |
| Küldetések | Pályánként legfeljebb 32 cél, mérőszám, alsó vagy felső küszöb és választható határidő. Az Erdőév lapon a bekötés 2/3 részletet mutatott, a szállítás 0/4 m³-t. | A cél az aktuális állapotból számolódik. Egy bekötés úthiba után újra nyitott lehet. A világ egészének leszállított mennyisége nem különíti el az üzemeket. |
| Térkép | Talaj, terep, víz, erdő, utak, nyomok, üzemek, gépudvar, kisvasút. A próba ellenőrizte a megnyitást, a visszavonást, az újraalkalmazást és a grafikus előnézetet. | A rögzített jelenetekben a méret és a mag rögzített. Generált pályán az átméretezés törli a csempeazonosítókhoz kötött szerkesztéseket. A változás visszavonható. |
| Mentés | Az `EditorDocument` tartja a módosított adatokat. A `ProjectWorkflow` a mentéshez másolatot vesz, a `ProjectPersistence` ellenőrzi a fájlverziót. A jelenet ellenőrzése külön világot épít. | A piszkozat, a játékban alkalmazott projekt és a tesztvilág állapota különbözhet. Egy sikeres piszkozatmentés önmagában nem igazolja a játszhatóságot. |

| Gyári jelenet | Méret | Kiindulás | Küldetések |
|---|---|---|---|
| Erdőév | 16 × 16 | rögzített | 5 |
| Kettős-gerinc | 64 × 64 | generált | 0 |
| Nyitópálya | 64 × 64 | rögzített | 2 |
| Tölgyes-fuvar | 16 × 16 | rögzített | 1 |
| Tölgyes – telepítéstől a malomig | 16 × 16 | rögzített | 1 |

## Kiadás előtt javítandó

### 1. A rakott jármű átlépheti a szerkesztett terhelési határt

A [teherautó útvonalánál](../ForesTycoon.Simulation/World/Cargo/ForestryLogistics.Behaviors.cs#L7-L21) a motor a pillanatnyi rakományt adja át a gráfnak. A parkoló jármű üres. A [már létező út ellenőrzése](../ForesTycoon.Simulation/World/Cargo/ForestryLogistics.Navigation.cs#L142-L163) járható kapcsolat és megfelelő végpontok esetén visszatér. A [rakodás utáni indulás](../ForesTycoon.Simulation/World/Vehicles/VehicleSystem.cs#L163-L185) nem ellenőrzi újra a tényleges teherrel az engedélyt.

A [meglévő szerkesztői tesztvilágban](../ForesTycoon.Tests/ManagementInvestmentTests.cs#L5-L23) a 67-es gépudvarból egy teherautó kapott új megbízást a 147-es sarang és a 195-ös malom között. A kezdőkészlet 22 m³ volt. A három próba csak a teherautó `route.allow` gráfjában tért el.

| Útengedély | Mozgás közbeni legnagyobb rakomány | 600 lépés alatt átadva |
|---|---|---|
| Mindig engedélyezett | 22 m³ | 22,00 m³ |
| Legfeljebb 10 m³ | **22 m³** | 22,00 m³ |
| Mindig tiltott | 0 m³ | 0,00 m³ |

**Javítás.** Külön kell megvizsgálni az üres megközelítést, a tervezett rakott utat és az üres visszautat. A készlet levonása előtt az út korlátozza a tételt. Induláskor a tényleges rakományra is kell engedély. A középső esetben három forduló várható, 10, 10 és 2 m³-rel. A gyári próbapálya alapgráfja nem tartalmaz ilyen rakománykorlátot.

### 2. Hibás célérték is azonnali sikert adhat

A [küldetésparancs](../ForesTycoon.Editor.Core/EditorSceneCommands.Authoring.cs#L124-L136) ellenőrzi az új küszöböt. A mérőszám cseréje és a [projekt beolvasása](../ForesTycoon.Rules/RuleFormula.cs#L884-L905) megkerüli az éves célok korlátait. Az Erdőév másolatán az 1,5 bekötött erdőrészlet és a −1 m³ éves cél is érvényesnek minősült. Mindkettő már az induláskor teljesült.

**Javítás.** A [meglévő célérték-ellenőrzés](../ForesTycoon.Simulation/World/SimulationWorld.Missions.cs#L24-L26) legyen elérhető a közös szabálymodellből. Ugyanazt hívja a mező szerkesztése, a mérőszámváltás és a kész projekt ellenőrzése. A piszkozat maradjon megnyitható és javítható. Az általános egyenlegcél továbbra is lehet negatív.

### 3. A projektellenőrzés elfogad ismeretlen mérőszámot

A [kulcs szerkesztése](../ForesTycoon.Editor/MissionEditorView.cs#L61-L71) és a fájlformátum csak az előtagot ellenőrzi. Az elírt `world.annualDeliveredTimbr` és a hiányzó `stock.absent` átment a `--validate-project` próbán. A ténylegesen betöltött világ mindkét esetben hibát, határozatlan számértéket és aktív küldetést adott. A játékos ezeket a célokat nem tudja teljesíteni.

**Javítás.** A [projekt előkészítésénél](../ForesTycoon.Simulation/World/SimulationWorld.RuleProject.cs#L75-L91) a világ ismert mezőit és a projekt saját készletazonosítóit kell használni. Ez a vizsgálat a közzététel, az export és a parancssori ellenőrzés közös pontjára kerüljön. A hiba nevezze meg a küldetést és a kulcsot. A listában a szabad szöveges mező mellett a projekt készletei is legyenek választhatók.

## Következő javítások

### 4. Egy panelen keverednek a mentett és a próbavilágot módosító műveletek

A [térképen felvett üzem](../ForesTycoon.Editor/MapEditorView.Structures.cs#L213-L225) a jelenetbe kerül. Ugyanezen a panelen a [sarang kijelölése, a beruházás és a fuvar](../ForesTycoon.Editor/MapEditorView.Structures.cs#L315-L324) közvetlenül a tesztvilágnak ad parancsot. A [jelenet mentése](../ForesTycoon.Editor/RuleEditorView.Scene.cs#L109-L113) a dokumentumot írja. A próbában kijelölt sarang ezért egy egyszerű jelenetmentésből nem épül újra.

**Javítás.** A panelen külön cím alá kerüljenek a „Kezdőpályába mentve” és a „Csak a tesztvilágban” műveletek. A tartós kezdőállapothoz a meglévő pillanatkép-rögzítést érdemes felhasználni. Külön próba ellenőrizze, mi marad meg mentés, újranyitás és újragenerálás után.

### 5. A háromkamionos próba küldetése csak az összmennyiséget méri

A [próbapálya exportja](../ForesTycoon.Desktop/Diagnostics/RoadTrafficTrack.cs#L58-L68) két üzem kiszolgálását ígéri. A tényleges feltétel 80,01 m³ összesített átvétel. Ennyit elvileg egyetlen célhely is elérhet. A [szimulációs teszt](../ForesTycoon.Tests/RoadTrafficTrackTests.cs#L22-L55) külön ellenőrzi mindkét üzem átvételét és az új kitermelést.

**Javítás.** A mostani mintapályán a cél szövege a 80 m³-en túli szállítást nevezze meg. Ha külön üzemi cél kell, a már létező üzemi átvételt kell kiolvasni stabil célhely alapján. Második faanyag-elszámolásra nincs szükség.

### 6. Az élő előnézet próbája hang nélküli pályán időtúllépést jelez

Az [előnézeti próba](../ForesTycoon.Editor/EditorWorldPreviewProbe.cs#L24-L47) aktív hangforrást vár a sikerhez. Az Erdőév a hiányzó natív OpenAL miatt, az exportált forgalmi pálya üres géphang-hozzárendelései miatt akadt el. Az első a meglévő OpenAL Soft könyvtárral, a második az Erdőév géphangjait használó külön példánnyal sikerült. A néma kimenetű mérés két, illetve három aktív hangot jelzett.

**Javítás.** A kép, az időlépés és a szünet ellenőrzése önálló eredményt adjon. A hangpróba ellenőrizze előre a lejátszót és a hozzárendelt fájlokat. Ahol a hang kötelező, a hiány továbbra is hiba legyen, közvetlen magyarázattal. A gépen a globális keresési útvonal nem változott.

### 7. A fuvar előnézete és a kiadás több helyen vizsgálja ugyanazokat a feltételeket

Az [előnézet](../ForesTycoon.Simulation/World/Cargo/ForestryLogistics.Orders.cs#L92-L106), a [közvetlen kiadás](../ForesTycoon.Simulation/World/Cargo/ForestryLogistics.Fleet.cs#L146-L164) és a [teljes termelési lánc](../ForesTycoon.Simulation/World/Cargo/TimberHaul.cs#L53-L72) együtt érintett. Ha csak az egyik számolna részrakománnyal, a másik eltérő útvonalat engedélyezhetne.

**Javítás.** A közös dokk- és útellenőrzés a meglévő `TruckJourneyWork` köré kerüljön. Maradjon külön a már teljesített megbízás ismételt jóváhagyása és a processzor ellenőrzése. Az útvonal cseréjénél a két azonos geometriaépítő blokk összevonható. A várható kódcsökkenés nagyságrendileg 5–10 ismétlődő sor, új függőség nélkül. Ez becslés a meglévő ismétlésekre.

## Ellenőrzés és korlátok

A Release build figyelmeztetés és hiba nélkül fordult. A szabálykatalógus 99 eleme és két további területe naprakész. A szabályszerkesztő, az önálló ablak és az ablakok életciklusának grafikus próbája sikerült. A projektellenőrzés mellett az öt pályát a `SimulationLoader.CreateProject` útvonalon is betöltöttem és lekértem a `MissionStatus` eredményeit. A négy hibás bemenet az Erdőév negyedik céljának másolatból módosított változata volt.

Az első teljes futásban 2373-ból 2372 teszt sikerült. A `RainReducesProcessorOutputAtTheSameMarkedOak` külön is kétszer azonos módon bukott el. A processzor száraz időben 866, esőben 891 frissítés után vette fel az első faanyagot. A többletkopást is beszámítva a várt arány 0,72509183, a mért 0,72509180. A `c5b1416` javítás csak a teszt saját világában nullázza a kopás okozta lassulást, így az eső elkülönítve mérhető. Az eredeti öt tizedesjegyű ellenőrzés és a játék szabályai változatlanok.

A javítás után a hét időjárási teszt külön is sikerült. A teljes készletet öt csoportban futtattam újra. **Mind a 2373 teszt átment.** A tesztazonosítók, a nevek és az előfordulások száma pontosan egyezett az első futással.

A vizsgálat a szerkesztés, a mentés, a küldetésértékelés és a faanyagfuvar fő útvonalait fedte le. Minden pálya végigjátszása, az összes vezérlő kézi kipróbálása, a hallható hangminőség, a más operációs rendszereken futó grafika és a 40 járműves terhelésmérés kívül maradt a vizsgálaton.

## A háromkamionos mérés megismétlése

A projekt gyökeréből, Release build után a következő parancsokkal PowerShell 7-ben újra előállítható a mérőpálya és a másodpercenkénti adatsor. A [gyári pálya készítője](../ForesTycoon.Desktop/Diagnostics/RoadTrafficTrack.cs#L8-L55) már tartalmazza a két célüzemet és a kiadott megbízásokat.

```powershell
$editor = 'ForesTycoon.Editor/bin/Release/net8.0/ForesTycoon.Editor.dll'
$track = 'artifacts/traffic-track.project.json'
$trace = 'artifacts/traffic-track-trace.json'
dotnet $editor --check-editor-coverage
dotnet ForesTycoon.Diagnostics/bin/Release/net8.0/ForesTycoon.Diagnostics.dll --export-traffic-track $track
dotnet $editor --validate-project $track
dotnet $editor --simulate-project $track 6000 $trace
$samples = (Get-Content -Raw $trace | ConvertFrom-Json -AsHashtable).trace
$samples[-1].fields.'world.deliveredTimber'
```

A 900. lépésig a fűrésztelep 27,00 m³-t, a papírgyár 54,11 m³-t vett át. A 6000. lépésnél együtt 84,49 m³-t értek el. A megismételt mérésben mind a 201 minta egyezett. A géphangok nélküli alappálya a fenti méréssel is vizsgálható.

**Javasolt sorrend.** Először a kiadási ellenőrzésben kell kiszűrni a hibás célokat. A [közös A–B fuvar](superpowers/specs/2026-12-15-timber-routes-design.md) első feladata a rakott útengedély érvényesítése. Erre épülhet több autó közös kezelése.
