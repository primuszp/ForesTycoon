# A ForesTycoon erdődiorámájának motor- és látványterve

2026. november 27. · A vizsgált munkafa alapja `06ba53b`. A vizsgálat a megoldás mind a 14 projektjének függéseit, a játék és az editor kapcsolódási pontjait, valamint a látvány és a hang futási útját követi. A játszható változat eredményei után az eredeti motoraudit, a célképek és az átvételi feltételek következnek.

## Kettős-gerinc · a képcsere előtti erdőfrissítés

A korábbi 628. képkockában a képcsere előtti 14,6368 ms egyetlen összesített mérés. Egy szimulációs lépés zárult le, a hangfrissítés 0,00054 ms volt, a rekord nulla GC-szünetet mutatott. Ekkor a megjelenített erdőháló és az épülő csereháló együtt foglalta a GPU-memóriát. Az eredeti képkocka pontos belső időfelosztása már nem állítható vissza.

A `--profile-cpu-passes` mérés a normál játékablakban, GPU-időbélyegek és képcsere előtti kényszerített GPU-bevárás nélkül méri a szakaszok falióraidejét. A változatlan motor két ismétlésében a cserepuffer feltöltése alatt az erdőfrissítés mediánja 8,67 és 8,62 ms, maximuma 9,54 és 9,49 ms volt. Az egyik olyan képkockában, amelyen szimulációs lépés is lezárult, a 10,26 ms-os beküldésből 4,05 ms volt az erdőfrissítés és 3,84 ms a szimuláció. A külön natív mintavétel a `glBufferSubData` hívásból az Apple Metal–OpenGL illesztőprogram `flushResource` és `flushContext` hívásán át a szemaforvárakozásig követte a blokkolást. [Szakaszmérés](../artifacts/pre-swap/before-passes.json) · [Natív hívásminta](../artifacts/pre-swap/submit-stack.txt)

A renderelő a készülő hálóhoz új tárat foglal. A csúcsokat, a növekedési adatokat és az indexeket egymást nem fedő tartományokba írja és minden lapot lezár. A terepszakasz a teljes feltöltés végén vált át az új hálóra. Ha az OpenGL elveszett tartalmat jelez a leképezés lezárásakor, az eredeti adatokból új tárba tölti vissza az összes adatfolyamot. A két megismételt szakaszmérésben a feltöltés alatti erdőfrissítés mediánja 4,12 és 4,13 ms, maximuma 4,25 és 4,19 ms lett. [Geometriafeltöltés](../ForesTycoon.Rendering/OpenGl/OpenGlVertexBuffer.cs) · [Visszamért szakaszidők](../artifacts/pre-swap/after-passes.json)

A két Release bináris felváltva futott az Apple M5-ön. A felbontás 2560 × 1440, a famodell fix közepes, a szimuláció sebessége 1× volt. A 930 kameramintából 30 volt a bemelegítés. Mind a hat futásban képenként egyezett a referencia kamerája, a látható szakaszok száma és a közeli, közepes, távoli részletességen kirajzolt szakaszok darabszáma. Az alábbi idők szakaszinstrumentálás nélkül, a játék normál GPU-ütemezésével készültek.

| Három futás, változatonként 2700 értékelt kép | Kiinduló motor | Új motor |
| --- | ---: | ---: |
| Képcsere előtti idő P95 | 11,01 ms | 4,70 ms |
| Teljes képkockaidő P95 | 14,65 ms | 13,31 ms |
| Leghosszabb képkocka | 24,43 ms | 19,34 ms |
| Képcsereköz P95 / maximum | 14,71 / 27,61 ms | 13,42 / 19,37 ms |
| 16,67 ms feletti képkockák | 17 | 2 |

A kiinduló futások teljes képkockaidő-P95 értéke 14,33 / 15,23 / 13,27 ms, maximuma 24,43 / 23,07 / 14,94 ms volt. Az új motoron a P95 13,75 / 13,15 / 13,12 ms, a maximum 19,34 / 16,78 / 14,63 ms lett. A régi és az új háló együttes GPU-helyfoglalása 49 / 48 / 47 képen látszott, a javítással 11 / 8 / 9 képen. Ebben az időszakban a képcsere előtti maximum 24,21 ms-ról 8,37 ms-ra csökkent. Az új mérés leglassabb képkockája már ezen az időszakon kívül volt. A beküldés 3,88 ms, a képcsere 15,45 ms volt. [Mérési összesítő és a futások adatai](../artifacts/pre-swap/comparison.json)

Álló szimulációval az 1., 23. és 46. kameraállás PNG-je bekapcsolt és kikapcsolt dioráma mellett is bájtra azonos a két binárison. A natív erdőpróba külön ellenőrizte a közvetlen és az indexelt feltöltést, a lapok közti félkész állapot láthatatlanságát, a visszaolvasott csúcsok bájtjait és három különböző időpontban a növekedési animáció képpontjait. [Előtte](../artifacts/pre-swap/before/images/diorama-23.png) · [Utána](../artifacts/pre-swap/after/images/diorama-23.png) · [Erdőpróba](../artifacts/pre-swap/forest.log)

## Kettős-gerinc · a képcsere visszamérése, 2026. november 28.

A korábban mért 40,84 ms-os képkockában 29,45 ms telt a képcserehívásban, pedig a mérő addigra már bevárta a jelenet GPU-munkáját. A korábbi motor külön, nyolc másodperces natív mintavételében a képcsere 242 mintájából 137 a macOS ablakrendszerének szinkron üzenetére várt. A hívási sorrend a GLFW-től a `CGLFlushDrawable`, a Metal háttér `gldPresentFramebufferData` és a SkyLight `SLSFlushSurfaceWithOptionsAndIndex` hívásán át a `mach_msg` várakozásig követhető. Ez a várakozási hely azonosítható. A korábbi egyszeri, 29,45 ms-os esemény pontos rendszeroldali oka nyitott. A mintavételező külön futott az időmérésektől. [Natív veremminta](../artifacts/present-pacing/swap-stack.txt)

A játékablak most egy mintát tárol képpontonként. A világ geometriája továbbra is saját, szín- és mélységpufferes 4× MSAA célra készül. A feloldott kész dioráma teljes képernyős kompozitja közvetlenül az ablakba kerül. Kikapcsolt diorámánál a motor ugyanebből a 4× célból oldja fel a jelenet színét az ablakba. A játék és a szerkesztő közötti projektfigyelés változatlan tartalom esetén adatfolyamból ellenőrzi a fájl lenyomatát és újra felhasználja a már dekódolt szöveget. Az instrumentált normál futásokban a projektellenőrzés legnagyobb ideje 2,57 ms-ról 0,65 ms-ra csökkent.

Apple M5, 2560 × 1440, fix közepes famodell, 1× szimuláció. Minden futásban a referencia mind a 930 kameraállása, a látható szakaszok száma és a közeli, közepes, távoli szintek darabszáma megegyezett. Futásonként az első 30 képkocka bemelegítés volt. A táblázat soronként három futás 2700 képkockájából számolt értékeket közöl. A képcsereköz két egymást követő cserehívás visszatérése közötti idő.

| Mérés | Képkocka P95 | Leglassabb kép | Képcsereköz P95 | Leghosszabb képcsereköz | 16,67 ms feletti kép |
| --- | ---: | ---: | ---: | ---: | ---: |
| Kiinduló motor, GPU bevárva | 13,78 ms | 16,44 ms | 13,88 ms | 17,99 ms | 0 |
| Új motor, GPU bevárva | 12,51 ms | 16,49 ms | 12,56 ms | 16,52 ms | 0 |
| Új motor, játék közbeni GPU-ütemezés | 12,40 ms | 18,30 ms | 12,43 ms | 18,32 ms | 1 |

Az új motor GPU-t beváró futásainak P95 értéke rendre 12,15 / 12,53 / 13,16 ms, maximuma 15,76 / 15,67 / 16,49 ms. Ebben a mérési módban a képcserehívás összesített P95 ideje 2,11 ms-ról 1,65 ms-ra csökkent, maximuma mindkét motoron 4,10–4,11 ms volt. Játék közbeni ütemezéssel a P95 rendre 12,53 / 12,38 / 12,33 ms, a maximum 18,30 / 15,25 / 15,72 ms. Az egyetlen határátlépésben 14,64 ms telt el a képcsere előtt, 3,67 ms magában a cserében. A normál módban a cserehívás a még futó GPU-munkára is várhat. [Összehasonlítás és képkockaszámok](../artifacts/present-pacing/comparison.json)

A külön képi próba rögzített idővel és azonos szimulációs állapottal rajzolta a pásztázás 1., 23. és 46. állását. A régi és az új ablakformátum diorámaképe mindhárom helyen képpontonként egyezett. Kikapcsolt diorámánál a kétféle feloldás átlagos abszolút RGB-eltérése csatornánként 0,15–0,16 volt a 0–255 skálán. [Régi kép](../artifacts/present-pacing/visual-4/diorama-23.png) · [Új kép](../artifacts/present-pacing/visual-0/diorama-23.png) · [Képkülönbségek](../artifacts/present-pacing/pixels.json)

A hosszú méréshez a lentebb szereplő pásztázó parancsban a `--profile-frame-count 930` beállítás szükséges. A `--profile-frame-only` a régi mérésekkel összevethető, GPU-t beváró mód. A `--profile-pipelined` kapcsolóval a játék szokásos beküldési és képcsere-sorrendje fut. A profil külön rögzíti a hívásban és a két képkocka között töltött időt, valamint a projektellenőrzést. A képi próba a `--capture-pan-surface JELENET KÖNYVTÁR 4` és `--capture-pan-surface JELENET KÖNYVTÁR 0` kapcsolókkal ismételhető meg.

## A tölgyes teljes fuvarciklusa · 2026. november 28.

A három gyérítésre kijelölt tölgy kitermelt fatérfogata **8,2412 m³**. A processzor után az erdei sarang, a kihordó fogója és rakfelülete, az út menti rakodó, majd a teherautó veszi át a fát. A malomba több fordulóban érkezik meg a teljes mennyiség. Az átvett fa egy része már feldolgozásra kerül, mire az utolsó fuvar beér. A malomudvaron a még feldolgozatlan készlet látható.

A kivágott egyed törzse, koronája, avarja és árnyéka a lezárt szimulációs lépésben tűnik el. Ugyanazon a helyen megjelenik a tuskó, és mellette fekszik a még felvehető faanyag. A szomszédos fák addig is a meglévő részletes hálójukat használják, amíg az erdőszakasz új geometriája elkészül. Minden kivágott fához megmarad az egyed azonosítója, a kidőlés helye és iránya, valamint a földön maradt térfogat. A processzor a munkacellájában a saját helyzetéhez legközelebbi fekvő törzs tővégét választja ki. Nyolc méteres vízszintes munkasugáron kívül odagurul. Felvételkor csak a kiválasztott törzs rövidül. A következő útszakasz a gép tényleges munkahelyzetéből indul. Részleges felvételkor a mentés a célfa azonosítóját és a fánkénti mennyiségeket is megőrzi. Olyan korábbi mentésnél, amely csak cellaösszeget tárolt, a betöltő egyszer rekonstruálja a régi megjelenítés szerinti elosztást. A fennmaradt tuskókhoz már nem köthető készlet a cella közepén vehető fel. A rakodón és a járművön az utolsó, részben megtöltött rönkhelyen a rönk hossza arányos a maradék mennyiséggel.

A játék és az **Élő dioráma** ugyanazt a lezárt készletet, gépmozgást és hangállapotot olvassa. A gyérítési próba megőrzi az állva hagyott fák azonosítóit, és minden lépés után összeveti a kivágott térfogatot a még úton lévő és a már átvett fával. Külön teszt vizsgálja a kivágás közben félbehagyott számítási lépést és a fogóban lévő rönkkel mentett világ első visszatöltött állapotát. [Közös készlet](../ForesTycoon.Simulation/World/Cargo/TimberInventory.cs) · [Fuvarciklustesztek](../ForesTycoon.Tests/OakHaulScenarioTests.cs)

A két natív próba a ténylegesen kirajzolt képből rögzíti a kilenc állomást. A térfogatok köbméterben, a lépésszámok a felvétel pillanatában értendők. [Játékablak mérlege](../artifacts/timber-cycle/game/merleg.log) · [Szerkesztő mérlege](../artifacts/timber-cycle/editor/merleg.log)

A szerkesztőben a 283. lépésnél az első tölgyből 3,00000 m³ volt a processzoron és 0,69898 m³ a földön. A 317. lépésnél a 3,00000 m³ már az erdei sarangban volt. Az út végén mindkét ablakban kiürült a földi készlet, a két sarang, a fogó és mindhárom gép. Az importált malommodell díszletként kapott farakása kikerült az épületből, így az üres malomudvar is felismerhető. [Erdei sarang](../artifacts/timber-cycle/editor/04-forest-stack.png) · [Megrakott teherautó](../artifacts/timber-cycle/game/08-truck.png) · [Az utolsó szállítmány után](../artifacts/timber-cycle/editor/09-mill.png)

```sh
dotnet ForesTycoon.Diagnostics/bin/Release/net8.0/ForesTycoon.Diagnostics.dll --verify-oak-cycle artifacts/timber-cycle/game
dotnet ForesTycoon.Diagnostics/bin/Release/net8.0/ForesTycoon.Diagnostics.dll --editor --verify-oak-cycle artifacts/timber-cycle/editor
```

### Egyedi rönk felvétele több tuskó mellett

Az automatikus próba szerkesztői fakivágással készít munkaterületet a tölgyes másolatán. A játék és a szerkesztő előnézete egymástól függetlenül tölti be ezt a helyzetet. A 137-es cellában három rönk fekszik. A processzor mindkét ablakban 9,448 méterről közelített a 210-es egyedhez. A tizedik lépésben a tővégtől 7,807 méterre állt. A rönk 2,661044 m³-ről 1,301208 m³-re rövidült, a gép rakománya 1,359836 m³-rel nőtt. A 208-as és a 209-es rönk rendre 1,844733 és 3,026522 m³ maradt. [Játék](../artifacts/stem-pickup/game/02-felvetel.png) · [Szerkesztő](../artifacts/stem-pickup/editor/02-felvetel.png)

```sh
dotnet ForesTycoon.Diagnostics/bin/Release/net8.0/ForesTycoon.Diagnostics.dll --verify-stem-pickup artifacts/stem-pickup/game
dotnet ForesTycoon.Diagnostics/bin/Release/net8.0/ForesTycoon.Diagnostics.dll --editor --verify-stem-pickup artifacts/stem-pickup/editor
```

Az egyedi rönkök bevezetése után a teljes fuvarpróbában mindkét ablakban 8,2412 m³ jutott a malomba. A végére a gépek és a köztes készletek kiürültek. [Játék mérlege](../artifacts/stem-pickup/game-cycle.log) · [Szerkesztő mérlege](../artifacts/stem-pickup/editor-cycle.log)

A Kettős-gerinc 930 kameraállása és látható erdőrészletessége mindhárom új futásban megegyezett a referenciával (Apple M5, 2560 × 1440). A 30 bemelegítő képet követő 900 képkocka P95 ideje 11,81 / 15,76 / 14,33 ms volt. Rendre 1, 13 és 3 kép lépte át a 16,67 ms-os keretet. A leglassabb képkocka 40,84 ms-ából 29,45 ms a képcserével telt. Egy további indítás a GLFW macOS-es kijelzőmód-lekérdezésekor megszakadt, képkockaminta nem készült belőle. [Első futás](../artifacts/stem-pickup/kettos-gerinc.json) · [Második futás](../artifacts/stem-pickup/kettos-gerinc-2.json) · [Harmadik futás](../artifacts/stem-pickup/kettos-gerinc-3.json)

### Pásztázás a készletkezelés átalakítása után

Apple M5, 2560 × 1440, közepes famodell, 1× szimulációs sebesség. A Kettős-gerinc mindhárom mérésében a referencia mind a 930 kameraállása, a látható szakaszok száma és részletessége megegyezett. Az első 30 képkocka bemelegítés volt.

| Futás | Képkockaidő P95 | Képcsereköz P95 | Leghosszabb értékelt képkocka |
| --- | ---: | ---: | ---: |
| [1. mérés](../artifacts/timber-cycle/kettos-gerinc-1.json) | 13,65 ms | 13,69 ms | 16,57 ms |
| [2. mérés](../artifacts/timber-cycle/kettos-gerinc-2.json) | 13,49 ms | 13,54 ms | 15,81 ms |
| [3. mérés](../artifacts/timber-cycle/kettos-gerinc-3.json) | 13,96 ms | 14,07 ms | 15,14 ms |

Mind a 2700 értékelt képkocka belefért a 60 FPS-hez tartozó 16,67 ms-ba. Ez a mérés a Kettős-gerinc pásztázására vonatkozik. A tölgyes gyorsított fuvarciklusa külön működési próba.

A Release-konfiguráció mind a 2070 tesztje sikerült. A natív erdőpróba az első kivágás utáni képkockát is ellenőrizte. A külön géppróbában 187,8 m³ érkezett a malomba. A két önálló OpenGL-próba egyszeri textúrapuffer-figyelmeztetést írt a macOS meghajtójától. A játékablak és a szerkesztő fuvarnaplójában ilyen bejegyzés nem szerepelt. [Tesztfutás](../artifacts/timber-cycle/tests.log) · [Erdőrajzolás](../artifacts/timber-cycle/trees.log) · [Géppróba](../artifacts/timber-cycle/forest-machines.log)

## Közös kép és hang a játékban és az élő szerkesztőnézetben · 2026. november 28.

A szerkesztő alsó sávjában az **Élő dioráma** a megnyitott tesztvilágot jeleníti meg. A térképen a görgővel lehet nagyítani, a középső egérgombbal pásztázni. Az indítás, a szünet és a sebességváltás ugyanazt a tesztórát vezérli, mint a térképszerkesztőben. A visszatérés után ugyanott folytatható a szerkesztés.

A két ablak közös megjelenítője a kamera és a szimulációs óra alapján egyszer veszi át a világ adott képkockához tartozó adatait. A terep és a fák megőrzik szakaszonként frissülő geometriájukat. A vízhullám a megjelenítés eltelt idejét követi, ezért nagyításkor, időgyorsításkor és szünetben is a megszokott tempóban fut. A lombhajlás idejét a szimulációs óra adja. Az időjárási effektek, az évszakos fény és a környezeti hang ugyanazt a lezárt környezeti mintát kapják. Az erdei szél hangerejét a hallgató körüli kilenc cella ökológiai koronafedettsége módosítja. [Képkocka összeállítása](../ForesTycoon/Presentation/WorldPresentationFrame.cs) · [Megjelenítő](../ForesTycoon/Presentation/WorldScenePresenter.cs)

A szimuláció a gép munkafázisát, a rakományt, a megfogott rönköt, a sarang adatait és az érintkezés sorszámát egy lépésben teszi közzé. A hallható gépek listáját a szimuláció adja. Rajzoláskor a hangforrás az interpolált, terephez igazított gép helyére kerül, a látókörön kívül is megmarad a térbeli csillapítás. Mentés betöltésekor a gépminták az első képhez elkészülnek. A térkép cseréjekor a keverő lezárja az előző világ lejátszását. [Lezárt gépminták](../ForesTycoon.Simulation/World/SimulationWorld.cs) · [Hangkeverés](../ForesTycoon/Audio/WorldAudioPlayer.cs)

A szerkesztő natív próbája a tölgyest először szünetben rajzolja ki, majd 8× sebesség mellett megvárja a működő gépeket. Megállításkor ellenőrzi a térhangcsatornák leállását, újraindítás után pedig az aktív OpenAL-forrásokat és a kirajzolt képet.

```sh
dotnet ForesTycoon.Diagnostics/bin/Release/net8.0/ForesTycoon.Diagnostics.dll --editor \
  --project-smoke-test ForesTycoon/Content/Scenes/tolgyes-fuvar.project.json --live-preview
```

A világ és a dioráma rajzparancsait a motor a hangkeverés, a kezelőfelület és a következő szimulációs lépés előtt adja át a GPU-nak. Az előző beküldési sorrend három hosszú Kettős-gerinc-futásában 15,15, 15,13 és 16,83 ms volt a P95. Az alábbi visszamérésben az Apple M5-ön, 2560 × 1440 képponton, 1× szimulációs sebességgel mind a 930 kameraállás és az egyes képek látható erdőszakaszainak részletessége egyezett az előző referenciaútvonallal. Futásonként az első 30 kép a bemelegítés.

| Kettős-gerinc, 900 értékelt kép | Képkockaidő P95 | Képcsereköz P95 | Képkockaidő P99 | 16,67 ms fölötti képkockák |
| --- | ---: | ---: | ---: | ---: |
| [1. futás](../artifacts/world-presentation/scene-submit-1.json) | 16,27 ms | 16,43 ms | 17,46 ms | 21 |
| [2. futás](../artifacts/world-presentation/scene-submit-2.json) | 16,39 ms | 16,47 ms | 16,97 ms | 20 |
| [3. futás](../artifacts/world-presentation/scene-submit-3.json) | 15,09 ms | 15,25 ms | 16,22 ms | 3 |

A 2700 képből 44 túllépte a 60 FPS képenkénti keretét. A leghosszabb képkocka 27,27 ms volt. A Tölgyes-fuvar külön játékablakos hangpróbáján, 8× sebességen 120 képből 114-en volt aktív géphang, egyidejűleg legfeljebb két forrásból. [Játékablakos hangpróba](../artifacts/world-presentation/oak-sound.json) · [Az élő szerkesztőnézet képe](../artifacts/rule-editor/live-diorama.png)

## Egységes dioráma-látvány, 2026. november 29.

A cél egy nyugodt, egységes terepasztal-hatás. Minden új elem a meglévő rajzolási utakba épül, párhuzamos megvalósítás nélkül.

| Terület | Mit csinál | Hol |
| --- | --- | --- |
| Színkorrekció | Csak a neon színeket tömöríti, a többi szín megmarad; enyhe olívzöld eltolás, meleg fény, hűvös árnyék. | `OpenGlPostProcess.graded` |
| Tilt-shift | Éles vízszintes sáv a fókusz körül, felfelé és lefelé erősödő elmosás; a távoli mélység is lágyul, de a sávon belül nem. | `OpenGlPostProcess.coc` |
| Csemperács | A csempék körvonala a terepen és a vízen minden nagyításnál 1,08 képpont széles. A vízrács követi a hullámzó vízfelszínt, és a partvonalnál véget ér. A sárga csempekijelölés után a kövek és a vadvirágok is a többi tereptárggyal együtt rajzolódnak ki. | `RenderLayer.Grid`, `RenderLayer.Props` |
| Időjárás-árnyalás | Közös GLSL-modul a terep-, fa- és modellshadernek: felhőárnyék, viharsötétítés, hóvihar-fátyol. | `OpenGlWeatherShading` |
| Felhők | A háttér felhőzete, a dioráma fölötti felhőfoszlányok és a felhőárnyék közös, szélvezérelt eltolást használ. | `WeatherVisualState.CloudOffset` |
| Villám | 2–4 visszatérő kisülés néhány tíz ms-onként, a fakoronába csapó villámcsatornával. | `WeatherVisualState.StrokeFlash`, `OpenGlForestWeatherRenderer` |
| Csapadék | Marshall–Palmer cseppméret, Gunn–Kinzer esési sebesség; a hó a széllel sodródik, erős szélben hófúvás. | `OpenGlWeatherRenderer` |
| Aszály | A környezet aszálystressze foltosan szalmaszínűre barnítja a gyepet. | felületi shader, `environment_map.b` |
| Sziklák, vadvirágok | A vízparton kerek görgetegek és lapos kövek, a lejtőkön szögletes tömbök és ék alakú sziklák jelennek meg. Tavasszal ibolya és kankalin, nyáron pipacs, réti margitvirág és boglárka nyílik. A nyár végi és őszi foltokat üde talajon kikerics, szárazabb gyepen csillagőszirózsa adja. A szabályműhelyben a **Réti lágyszárúak és cserjék** alatt állítható a foltsűrűség, valamint fajonként a méret és a virágnyílás havi görbéje és a sziromszám. A görbék vízszintes tengelyén 1 a január, 12 a december. A növekedés 0-nál nyugalmat, 1-nél teljes méretet jelent. A virágnyílás 0-nál zöld hajtást, 1-nél kinyílt virágot ad a már megjelent töveken. A kikerics tavasszal levelet hoz, ősszel levél nélkül virágzik. A cickafark fészkes virágzatát és a komócsin fűcsomóit saját Arbaro-hajtásváz adja. A galagonya a fagenerátor fajprofilját használja. Télen a vadvirágok nyugalomba kerülnek, a cserjén a fás ágak és a szabály szerinti maradék termések látszanak. A megjelenítést a „Kövek, vadvirágok, füvek és cserjék” kapcsoló vezérli. | `Terrain.Rocks.cs`, `Terrain.Flowers.cs` |
| Talajszelvény | A talajszintek vastagsága oldalirányban 70–130% között hullámzik. | `Terrain.TerrainRender` |
| Utak | Tile-alapúak maradnak (Transport Tycoon-stílus). Kopáskor aszfalton repedés, murván és földúton keréknyom-vályú, majd peremes kátyú. | `Terrain.RoadRender`, `Terrain.SkidTrails` |
| Erdeifenyő | Lucszerű, ágörvös korona a hosszú, tiszta törzsön; távolról is megmarad a törzs. | `DendroCrownMesh`, `TreeWoodMesh` |
| Ipar | Építkezés az előrehaladással (állvány, falak, tetőszerkezet); papírgyár, erőmű saját sziluettel. | `ForestMachineRenderer.DrawWorks`, `DrawIndustrialBuilding` |

Ellenőrzés: `--graphics-smoke-test` (eső, vihar, villám, hóvihar, aszály), `--road-network-smoke-test` (kopási fokozatok), `--tree-gallery <név> [faj]` (egy faj életfázisai), `--industry-gallery` (építési fokozatok és üzemek), `--capture-seasons` (két év évszakai). Teljesítmény (RTX 5060, `--world-benchmark`): a felhőfoszlányok átlagosan 0,73 ms GPU-időt adnak.

## A játszható Tölgyes-fuvar

A játék bal felső menüjében a **Tölgyes-fuvar – új birtok** nyitja meg a 16 × 16 cellás pályát. A térkép közepén tölgyes áll, két szélén nyír és luc. A makadámút a telephelyet és a fűrészmalmot köti össze. Az erdőbe vezető két keréknyomon a kihordó dolgozik. A két sarang üresen indul. A processzor három kijelölt tölgyből termeli ki a fát, a kihordó az út mellé hordja, a rönkszállító pedig a malomba viszi. Az első fuvar küldetéscélja 1 m³. Az egyik játékablakos próbában a 2575. lépésig a malom 1,53 m³ fát vett át, 84,41 eFt árbevétellel. A gépüzem költségét a gazdaság külön könyveli. [Játszható jelenet](../ForesTycoon/Content/Scenes/tolgyes-fuvar.project.json) · [A szállítási lánc tesztje](../ForesTycoon.Tests/OakHaulScenarioTests.cs)

| Kamera | Korábbi motor | Új motor |
| --- | --- | --- |
| Birtok | ![A tölgyes birtoka a kiinduló motorral](references/forest-diorama/korabbi-tolgyes-estate.jpg) | ![A teljes tölgyes a talajmetszettel, úttal és telephellyel](references/forest-diorama/tolgyes-estate.jpg) |
| Erdőszegély | ![Az eredeti erdőszegély](references/forest-diorama/korabbi-tolgyes-stand.jpg) | ![A tölgyes széle a közelítőnyom mellett](references/forest-diorama/tolgyes-stand.jpg) |
| Egyedi fák | ![A korábbi tölgykoronák közelről](references/forest-diorama/korabbi-tolgyes-oak.jpg) | ![Az egyedi tölgyek és az avar a felújított rajzzal](references/forest-diorama/tolgyes-oak.jpg) |

Mindkét képsor ugyanazt a mentett állományt és szüneteltetett kezdőállapotot mutatja. A korábbi motor átmeneti példánya ugyanazt a kis térképre illesztett kezdőkamerát és a két közeli kamerahelyet kapta. A felvételeken látszik a játék saját kezelőfelülete. A lerakási film 151 képe két szimulációs lépésenként készült. A hangsávhoz a pálya hidraulika- és rönkhangját kevertem össze. Az öt koppanás helyét a kihordó tényleges átadásai adták. [Pásztázás az erdőszegélytől a rakodóig, 3 mp](references/forest-diorama/tolgyes-rakodo.mp4) · [Rönklerakás a gép és a fa hangjával, 10 mp](references/forest-diorama/tolgyes-rakodas.mp4) · [Rönk a kihordó daruján](references/forest-diorama/tolgyes-grapple.jpg) · [Rönkszállító a malomnál](references/forest-diorama/tolgyes-truck.jpg)

### Mi változott a motorban?

- A négy talajmetszet közös, megtartott geometriát használ. A térképszél magassága és talajszelvénye érvényteleníti a puffert. Egy helyi felszínszerkesztésnél a talaj anyagtextúrájának érintett téglalapja frissül. A nedvesség megváltozása önállóan frissíti a felszíni anyagot, így a változatlan famodellek a helyükön maradnak. Öt 512 × 512-es GPU-visszaolvasás során az eredeti rajzoló és a gyorsítótárazott változat között nulla eltérő bájt volt, a talajszelvény és a peremmagasság megváltoztatása után is. [Metszetpróba](../ForesTycoon/Diagnostics/SkirtRenderSmokeTest.cs)
- Az explicit famodell az azonos színű, normálisú és növekedési adatokkal rendelkező csúcsokat megosztja. A látható tartományok közös rajzparancsba kerülnek. A közeli tesztnézetben 4 663 608 helyett 2 957 643 csúcsot küldött be a motor, képpontonként azonos eredménnyel. A Kettős-gerinc álló kamerájánál a rezidens erdőpufferek mérete 446,0-ról 229,0 MiB-ra csökkent, közepes famodellel.
- A tölgyek egyedi koronája, avarja és színe a fa helyéhez kötődik. A törzsnél rögzített szélhajlás a megjelenítésben és az árnyéktérképen azonos. Az út menti rakodó tömörített kavicsfelülete megkapja a helyi fényt és időjárást. A két keréknyom szélét a használat koptatja, az egyenes szakasz közepén a két fél átfedése megszűnt. A munkaterület közös külső határt kapott, a rács szemlélődéskor halványabb. A járműpark **Mutasd** gombja után a mélységélesség a kiválasztott gép helyét követi.
- A kihordó daruja, a rönk és a fa koppanása ugyanarra a szimulált átadásra épül. A hang indítása és az elengedés azonos 30 Hz-es lépésben történik. A motor, fűrész, hidraulika, lombok és faérintkezés hangja a pályával szállított, szintetizált hangminta. A szerkesztőben a rakodási fázis mellett a hang is kipróbálható. A natív OpenAL-próba a szünetet, visszatérést, nyolc környezeti kötést és a forráskeretet ellenőrizte.
- A játékban a tölgyes két évet futott 256× gyorsításon. Mind a 438 figyelt képkockán megmaradt a közeli famodell és a dioráma. Az önálló editor ugyanennek a projektnek a mentett állapotából indult, és a saját tesztóráján 256× sebességen két erdőévet haladt az 53 999. lépésig. Külön natív próbán az árvíz mind a 135 elöntött tesztcellát kirajzolta, és a logisztikai próbán 187,8 m³ fa jutott el a malomba.

### Teljesítmény és átvétel

Az első beavatkozást önállóan, még a koronák átalakítása előtt mértem a Kettős-gerinc kezdőkamerájánál. Apple M5, 2560 × 1440, bekapcsolt dioráma, közepes famodell, 120 kép, az első 30 kép elhagyásával.

| Azonos kamera | Talajmetszet CPU-medián | Teljes képkocka P50 | Teljes képkocka P95 |
| --- | ---: | ---: | ---: |
| Eredeti rajzoló | 1,726 ms | 36,75 ms | 49,09 ms |
| Megtartott metszet | 0,061 ms | 34,76 ms | 46,61 ms |

A Kettős-gerinc pásztázásánál egy korábbi, kisebb terhelésű sorozatban a három új P95-érték **32,45, 30,27 és 29,16 ms** volt. Egy másik sorozatban a kiinduló motort és az indexelt erdőrajzolót felváltva indítottam. A gépen közben egy másik projekt tesztje hat magnál több CPU-időt használt. A két sorozat jól mutatja, mennyit számít a gép teljes terhelése. Egyik sorozat sem érte el a három futásra előírt 16,7 ms-os P95-célt.

| Kettős-gerinc, azonos kameraút | Korábbi motor P95, három futás | Indexelt erdőrajzolás P95, három futás |
| --- | --- | --- |
| Pásztázás, a végén 9 közepes szakasz | 74,65 · 76,74 · 103,38 ms | 63,22 · 58,97 · 115,53 ms |
| Álló kamera, 12 közepes szakasz | 114,53 · 113,47 · 104,47 ms | 105,25 · 94,88 · 92,05 ms |

A harmadik pásztázó párban az új változat lassabb volt. Az indexelt geometriára, a változatlan famodellre és a metszet költségére vonatkozó eredmények a futási idő ingadozása mellett is külön ellenőrizhetők. [Képkockaprofilok és natív próbák a munkafában](../artifacts/oak-haul/)

Az átadáskori összehasonlítás a két motorban egyaránt kikapcsolta a passzonkénti időbélyegzést. A GPU képkockánkénti bevárása és a képcsere időzítése aktív maradt. A jelenet, az útvonal, az ablakméret és a fix közepes modell azonos volt. A kameramozgás végén a régi motor 7,97 millió, az új 4,82 millió csúcshivatkozást küldött be, mindkettőben 9 közepes szakaszt lehetett látni. Az új motor a hangfrissítés idejét is beszámítja. A méréshez a fenti kapcsolók mellé a `--profile-frame-only` kapcsolót kell megadni.

| Pásztázó mérőpár | Korábbi P50 / P95 / P99 | Új P50 / P95 / P99 |
| --- | ---: | ---: |
| 1. | 31,89 / 35,40 / 53,56 ms | 25,79 / 29,50 / 50,41 ms |
| 2. | 31,93 / 38,27 / 55,72 ms | 26,15 / 29,66 / 48,85 ms |
| 3. | 32,51 / 37,99 / 55,18 ms | 26,13 / 29,45 / 53,41 ms |

A közös hangkeverő és az elkülönített talajanyag-frissítés beépítése után megismételtem ugyanezt a három mérőpárt a végleges builddel. A teljes tesztkészlet ugyanazon a gépen futott. Az értékek ezredmásodpercben szerepelnek.

| Végleges mérőpár | Korábbi P50 / P95 / P99 | Új P50 / P95 / P99 |
| --- | ---: | ---: |
| 1. | 36,88 / 40,98 / 64,04 ms | 30,20 / 41,93 / 58,20 ms |
| 2. | 38,66 / 50,56 / 57,03 ms | 29,78 / 33,96 / 58,85 ms |
| 3. | 37,77 / 53,26 / 61,64 ms | 30,49 / 35,49 / 56,61 ms |

A játszható tölgyes első hangos mérésénél az álló kezdőkamerán a teljes kép mediánja 54,29 ms volt. Ebből a hangfrissítés mediánja 41,37 ms-ra adódott. A környezet és a gépek külön OpenAL-kontextusa képkockánként újrakötötte a natív keverőt. A játékablak most közös kontextust tart nyitva, a forrásokat továbbra is a megfelelő hangrendszer kezeli. Az editor saját kontextusa visszakapja a vezérlést az előnézet után. A natív próba a külön és közös kimenetek megszüntetése után futó többi hangot is ellenőrzi.

| Tölgyes, azonos kezdőkamera | Teljes kép P50 | P95 | P99 | Hangfrissítés mediánja | Egyidejű géphangok maximuma |
| --- | ---: | ---: | ---: | ---: | ---: |
| Szünet | 11,93 ms | 14,57 ms | 15,34 ms | 0,049 ms | 0 |
| 1× | 14,21 ms | 18,40 ms | 20,87 ms | 0,038 ms | 2 |
| 256× | 37,50 ms | 46,70 ms | 48,80 ms | 0,049 ms | 2 |

A három további 1× futáson a teljes képkocka P95 értéke 19,31 / 16,46 / 21,40 ms, a hang mediánja 0,044 / 0,048 / 0,044 ms volt. A gyorsítás megismétléséhez a `--oak-haul --profile-frame-only --profile-speed 256` kapcsolók és egy `--profile-frames` kimenet szükséges. A sebesség az órán kért szorzó. A ténylegesen feldolgozott lépések számát is tartalmazza a profil.

A nagyvilágpróbák 1280 × 720 képponton, 4× MSAA-val, 42-es kezdőmaggal futottak. A memóriaoszlop a betöltés közben mintavételezett folyamatmemória csúcsa. A hideg első kép külön mérőpontja az üres rendergyorsítótárból előállított első világkép. A négy futás alatt a gépen más feladatok is futottak.

| Világ és időjárás | Álló kamera P95 | Mozgó kamera P95 | Hónapváltás | Hideg első kép | Betöltési csúcs |
| --- | ---: | ---: | ---: | ---: | ---: |
| 64², napos | 45,25 ms | 35,82 ms | 33,31 ms | 188,94 ms | 475,4 MiB |
| 64², vihar | 48,19 ms | 40,29 ms | 35,89 ms | 180,40 ms | 420,2 MiB |
| 128², napos | 44,12 ms | 27,92 ms | 34,63 ms | 226,70 ms | 630,4 MiB |
| 128², vihar | 54,97 ms | 25,79 ms | 46,96 ms | 227,44 ms | 624,3 MiB |

A renderprofil rögzíti a kamerát, a tényleges részletességet, a beküldött csúcsokat, a hangfrissítést és a képkocka végén a GPU bevárását. Az Apple-driver passzonként használható GPU-időbélyeget nem szolgáltatott, ezért ezek a mezők üresek. Az adaptív famodell-vezérlő az érvénytelen időbélyegeket kihagyja. A natív zoompróba a sima és textúrázott, explicit és távoli modelleken is végigment. A négy változatban a legnagyobb képkülönbség egy azonnali modellváltás különbségének 11,6%-a volt. A mélységi mintavevő figyelmeztetése a játékban megszűnt. Az izolált grafikai tesztben a driver külön textúrapuffer-figyelmeztetést még jelez. A maszkos, áttetsző és tömör modellek, valamint az árnyékkivágás natív ellenőrzése sikerült.

A hangkimenet 48 kHz-en 512 mintás puffert jelentett. A CoreAudio által közölt eszközkésés 60, a stream késése 690, a biztonsági tartalék 48 minta. Ezek eszközoldali adatok. A játékeseménytől a hallható koppanásig tartó késéshez külön fizikai mérés szükséges. A Windows laptopon ez a változat még nem szerepelt a mérésekben.

A Release megoldás 0 hibával és 0 figyelmeztetéssel fordult. A teljes .NET tesztkészletben 2065 próba sikerült. A talajanyag és a famodell frissítési szabályának javítása után további 39 célzott teszt és a teljes natív erdőteszt is sikerült. A natív próba ellenőrizte a folytonos erdőképet útépítés és földmunka közben, a holt és az élő fák részletességváltását, valamint a hideg gyorsítótáras betöltést. A kiadási csomagban mindhárom jelenet és a tölgyes öt hangmintája szerepel.

A játszható jelenet és a próbák újraindíthatók a projekt gyökeréből.

```sh
dotnet build ForesTycoon.sln -c Release
dotnet ForesTycoon/bin/Release/net8.0/ForesTycoon.dll --oak-haul
dotnet ForesTycoon.Diagnostics/bin/Release/net8.0/ForesTycoon.Diagnostics.dll --editor \
  --project-smoke-test ForesTycoon/Content/Scenes/tolgyes-fuvar.project.json --fast-forward
dotnet ForesTycoon/bin/Release/net8.0/ForesTycoon.dll --skirt-smoke-test
dotnet ForesTycoon/bin/Release/net8.0/ForesTycoon.dll --capture-oak-tour artifacts/oak-haul/tour
dotnet ForesTycoon/bin/Release/net8.0/ForesTycoon.dll \
  --scene-project ForesTycoon/Content/Scenes/kettos-gerinc.project.json \
  --forest-detail medium --profile-pan --profile-frame-only --profile-frame-count 120 \
  --profile-frames artifacts/oak-haul/pan.json
```

## Kettős-gerinc – a 60 FPS-es pásztázás visszamérése, 2026. november 27.

Az azonos kameraútvonalon a módosítás előtti **33,73 ms-os P95** a három rövid mérésben **13,32–14,85 ms-ra** csökkent. A gép Apple M5, a képkockapuffer 2560 × 1440 képpontos volt. A magas grafikai beállítás, a 4× MSAA, a fix közepes famodell és az 1× játéksebesség végig azonos maradt. A háttérben másik projekt tesztje is futott, változó terheléssel. A referenciaérték a kisebb terhelésű visszamérésből származik.

| Futás | Mért képkocka | Medián | P95 | P99 | Két képcsere közötti idő P95 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1. pásztázás | 90 | 11,82 ms | 13,32 ms | 15,06 ms | 13,81 ms |
| 2. pásztázás | 90 | 11,35 ms | 13,57 ms | 15,93 ms | 14,22 ms |
| 3. pásztázás | 90 | 12,01 ms | 14,85 ms | 16,81 ms | 15,17 ms |
| Tíz folyamatos kör | 900 | 11,98 ms | 15,09 ms | 16,19 ms | 15,29 ms |

A tízkörös menetben 899 képkocka készült el 16,67 ms-on belül, a leglassabb 17,42 ms volt. Két egymást követő képcsere között 896 esetben telt el legfeljebb 16,67 ms. A teljes képkockaidő tartalmazza a szimulációt, a hangfrissítést, a GPU bevárását és a képcserét. A képcserék közötti időben az ablak eseménykezelése is megjelenik. A fenti parancs a rövid menetet ismétli meg. A tízkörös méréshez a képkockaszám 930. Mindkét esetben az első 30 kép a bemelegítés.

A terep és a talajmetszet előbb kerül a mélységpufferbe, így a motor csak a szabadon maradó égbolton árnyalja a felhőket. Az erdőrajzoló a koronák és törzsek tényleges befoglaló méreteit használja, az aljnövényzetet a takaró felületek után rajzolja. A talajanyag ismétlődő zajmintáit a GPU egyszer készíti el. A köd és a dioráma utófeldolgozása megosztja a mélységképet. Az árnyalás megtartja a teljes felbontású környezeti árnyékolást és a mélységélességet. A szimuláció képes a GPU-val egy időben dolgozni, miközben a játékos közvetlen szerkesztése még a rajzolás előtt érvényesül.

A kamerakoordinátákat, a dőlést, az elfordulást, a nagyítást, a látható erdőszakaszok számát és részletességét képkockánként összevetettem a referenciamenettel. Mind a négy mérés ugyanazt az útvonalat és erdőrészletességet adta. A pálya három pontján külön, azonos idejű és kijelölésű képpárokat is készítettem. A képpontok 98,64–99,15%-a bitre egyezett. Mindhárom képpárnál legalább 99,92% volt azoknak a képpontoknak az aránya, ahol egyik színcsatornában sem haladta meg az eltérés a két értékegységet a 255-ből. Az önálló talajmetszetpróba öt képe bájtra egyezett. [Natív profilok, referencia- és végleges képek](../artifacts/ridge60/)

A végső Release változatban mind a 2065 .NET-teszt sikerült. A hat natív OpenGL-próba ellenőrizte a talajmetszetet, az időjárást és a grafikai beállításokat, az erdőrajzolást, a fák növekedését, az anyagok átlátszóságát, valamint a külön renderkörnyezetek erőforrás-kezelését.

## A képkocka és a szimuláció határai

A pálya, a rakomány, a járművek és az állomány állapotát a `SimulationWorld` kezeli. A grafika nélküli szimuláció, a játék és az editor szimulációs előnézete közös fix lépésű időzítőt használ. A játékablak a sorban álló játékosparancsoknak és világcseréknek a rajzolás előtt ad feldolgozási időt. A többi szimulációs munka az adott kép és a hozzá tartozó hangminták előállítása után haladhat tovább. A játékablak az időzítőtől kérdezi meg, hogy vár-e futtatható tick. Ebbe a szünet közben kézzel kért lépés és a félbehagyott tick folytatása is beletartozik.

| Renderfázis | Tulajdonos | Adat és élettartam |
| --- | --- | --- |
| Nézet és előkészítés | Játékablak, jelenetrajzoló | A kamera, az interpoláció és az idő közös képkockakontextusban jut el a jelenethez. Az árnyéknézet és a fő nézet a saját láthatósági listáját használja. |
| Árnyék és világkép | Jelenetrajzoló, rendezett passzok | Az árnyék elkészül a többszörösen mintavételezett világkép megnyitása előtt. A közös fázissorrendet a játék és az offscreen próbák egyaránt használják. |
| Feloldott mélység | Képkocka kimenete | A köd a nyitott világképtől kér kölcsön mélységtextúrát. A passzok megadják, módosíthatják-e a mélységet. Új mélységírás után új feloldás készül. A köd saját másolatot használ, ha a kimenet nem szolgáltat megfelelő textúrát. |
| Kompozitálás és felület | Dioráma, játékablak | A dioráma a hívó célpufferébe rajzol, önálló kompozitálás után jelenik meg a kezelőfelület. Megszakításkor a célpuffer és a nézetablak visszaáll. |
| Erdőháló közzététele | Jelenetrajzoló, erdőgyorsítótár | A motor a már beküldött kép mögött folytatja a háló előkészítését és feltöltését. Csak teljes, érvényes revíziójú cserehálót tesz közzé. A gyorsítótár a következő nézet kiválasztásáig megőrzi a frissen közzétett hálót, így szűk memóriakeretnél is el tud indulni a részletességváltás. |

A szimulációs hostpróba kézzel kért és részben feldolgozott tickeket vizsgál. A passzteszt ellenőrzi, hogy egy csak olvasó vagy kihagyott passz megőrzi-e a feloldott mélységet. A natív próba a feloldás élettartamát, a megszakított kép utáni helyreállást és a két párhuzamosan létező grafikai környezet függetlenségét ellenőrzi. [Fix lépésű időzítő](../ForesTycoon.Engine/Time/FixedStepClock.cs) · [Képkocka kimenete](../ForesTycoon/Rendering/Scene/SceneFrameOutput.cs) · [Passzsorrend és mélység](../ForesTycoon.Rendering/RenderPipeline.cs)

### A közös renderfolyamat visszamérése, 2026. november 28.

A korábbi és az új build három-három tízkörös futásban ugyanazt a Kettős-gerinc kameraútvonalat járta be. A felbontás 2560 × 1440, a grafikai beállítás magas, az élsimítás 4× MSAA, az erdő fix közepes és a szimuláció 1× volt. Mindegyik futásból 900 bemelegítés utáni képkockát értékeltem.

| Futás | Korábbi képkockaidő P95 | Új képkockaidő P95 | Új képkockaidő P99 | Új képcserék közötti idő P95 |
| --- | ---: | ---: | ---: | ---: |
| 1. | 14,34 ms | 14,74 ms | 15,36 ms | 14,92 ms |
| 2. | 15,11 ms | 14,42 ms | 15,55 ms | 14,73 ms |
| 3. | 15,14 ms | 14,08 ms | 15,23 ms | 14,27 ms |

A gyorsítótár javításával készült végső buildben 2700 képkockából 2698, a képcserék közötti időből 2694 fért bele a 16,67 ms-os keretbe. A leghosszabb képkocka 18,18 ms, a leghosszabb képcsereköz 19,81 ms volt. Utóbbiból 7,02 ms telt el a képcsere után, a következő mért képkocka kezdete előtt. A három képpár azonos időpontokkal, kamerával és csempekijelöléssel készült. A PNG-k bájtra egyeztek. [Mérési adatok és párosított képek](../artifacts/ridge-tail/)

A 64 × 64 cellás, viharos világ offscreen próbája ugyanazt a renderfolyamatot futtatta végig a betöltéstől a hónapváltásig. A natív erdőpróba a cache-nyomást, a közeli és távoli erdő közti átmenetet, az útépítést, a terepmódosítást és a 256× gyorsítást is ellenőrizte. A Tölgyes-fuvar szerkesztői előnézete 256× sebességen két erdészeti évet lépett előre, a 54 002. tickig. [Viharos világ](../artifacts/ridge-tail/large-storm.json) · [Natív erdőpróba](../artifacts/ridge-tail/check-forest-final.log) · [Tölgyes-fuvar az editorban](../artifacts/ridge-tail/check-editor-oak.log)

## A fejlesztés előtti motoraudit és művészeti cél

**A sűrű állományban az egyes fák és a velük végzett munka maradjon olvasható.** A jelenlegi motorban már együtt él az egyedi fa, a folyamatos távoli fedés és a terheléshez igazított részletesség. Ezekre építeném a következő változatot. Elsőként a változatlan geometria ismételt munkáját venném ki a képkockából. Az így nyert időből a fajra jellemző korona, az erdőszegély, valamint a gép és rakomány mozgása kapjon többet.

## Két kép ugyanarról az állományról

| Kettős-gerinc a játékban | Művészeti célkép |
| --- | --- |
| ![A futó játékban a sárgászöld koronák csaknem összefüggő mezőt alkotnak, a jobb szélen sötét fenyőfolttal.](references/forest-diorama/kettos-gerinc-runtime.jpg) | ![Festett terepasztal-tanulmány a tölgyek elágazásaival, árnyékos belső koronákkal és avaros útszegéllyel.](references/forest-diorama/kettos-gerinc-concept.jpg) |

A játékfelvételen a jobb szélen a fenyőfolt rögtön felismerhető. A középső lombos fák hasonló világossága és ismétlődő, gömbölyű körvonala viszont elfedi a köztük nyíló átjárókat. A célkép három változtatást szemléltet. Az oldalról érkező fény tömegekre bontja a koronát, a lékek szélén előtűnik a vázág és az újulat, az út barna szegélye végigvezeti a szemet az állományon. A generált tanulmány átrendezett néhány fát és útrészletet. Játékbeli megvalósításkor a valódi fahely, útgeometria és készlet az irányadó. A felület a felvételen látható formában külön réteg marad.

## A birtok olvashatósága távolról

![Önálló birtoknézeti tanulmány. Patakvölgy, út és rakodó a bal oldalon, kötélpálya a jobb hegyoldalon.](references/forest-diorama/birtok-concept.jpg)

A csatolt illusztrációból a térkép olvasási sorrendjét érdemes átvenni. Első pillantásra elkülönülnek az erdőrészletek, utánuk követhető a feltáró út, végül felismerhető a munkát végző gép. A fenti önálló kompozíció ezt patakvölgyben próbálja ki. A háttér és a metszet egy kis terepasztal méretét sugallja. A színek a fafajhoz, évszakhoz és egészségi állapothoz igazodjanak. A gazdálkodási kijelölést önálló, kapcsolható vonal jelzi, így egy részlet műveleti állapotát télen és színtévesztéssel is le lehet olvasni.

| Elem | Olvasat áttekintő nézetben | Viselkedés közelítéskor |
| --- | --- | --- |
| Erdőrészlet és természetes erdőszél | A lombfoltot az állomány sűrűsége és fajösszetétele adja. A kiválasztott terület körül csak a közös cellahatárokból képzett külső kontúr, valamint az esetleges belső tisztás határa látszódjon. | A szegély felbomlik egyedekre, újulatra és lékekre. A határvonal a terepen fut. Gyérítéskor a fák közötti hézag ténylegesen megnyílik. |
| Erdészeti út | Világos, összefüggő burkolatsáv. A kanyar, az elágazás és a rakodó csatlakozása maradjon követhető. | A földmű, padka, vízelvezetés és felületi kopás ugyanazt a nyomvonalat kövesse, amelyen a jármű halad. |
| Közelítőnyom | Két keskeny keréknyom, középen növényzettel. A használt nyom sötétebb és folytonosabb. | A jelenlegi gépnyomtáv, ívek és használati kopás adják a geometriát. Eső után csak a ténylegesen nedves részek kapjanak sötétebb tónust. [Meglévő közelítőnyom](../ForesTycoon/Terrain/Render/Terrain.SkidTrails.cs) |
| Kötélpálya | Két támasz, karcsú tartókötél, mozgó futómacska és jól elkülönülő függő teher. Az árnyék és a talajtól mért távolság jelzi, hogy a rakomány a levegőben halad. | Lehetséges későbbi játékelem. Első próbához egy fesztáv elég. A támaszok és a belógó kötél görbéje megtartható pufferben, a futómacska, függeszték és teher helyét a munkafázis frissíti. A felvétel és lerakás hangja a teherhez kötődik. |
| Rakodó és jármű | A rakodó sík felülete, a sarang párhuzamos rönkjei és a gép sötétebb körvonala jelzi, hol történik a munka. | A kerék, a daru és a rakomány együtt olvasható. A gép léptékét a nyomtáv, a rönktér hossza és az út szélessége adja. [Rakodó és kijelölés](../ForesTycoon/Terrain/Render/Terrain.OrderOverlay.cs) |

A birtoknézet első próbája három szomszédos erdőfolton, egy erdészeti úton és egy abból kiágazó közelítőnyomon készüljön. Kicsinyített, 640 képpont széles felvételen is követhető legyen, hogyan jut el a gép az állománytól a rakodóig. A szaggatott részlethatár, a keréknyom és az út egyszínű képen is különüljön el. A kötélpálya külön választható prototípus. Az első terep- és erdőfejlesztés a már működő kihordóval önállóan is kipróbálható.

## Mit csinál ma a motor?

| Terület | Mai felelősség | Tervezési következmény |
| --- | --- | --- |
| Engine, Rules, RuleCompiler | Fix órát, szeletelhető végrehajtást, háttérmunkát, szabálydokumentumot és fordítást adnak. Az interaktív futtató 30 Hz-es alaplépéshez 4–12 ms közötti munkakeretet választ a lemaradás szerint. | A hónapforduló, a hónapok átlépése gyorsításkor és a kamera mozgása külön terhelési eset. Az animáció az elkészült állapotokat interpolálja. [Időléptetés](../ForesTycoon.Engine/Time/SimulationFrameRunner.cs) |
| Ecology, Map, Simulation | Ökológia, egyedi fák, víz és termőhely, terepcellák, úthálózat, járművek, vad, gazdaság, parancsok és mentés. A gépek mozgásmintái és a hangforrások a tick végén együtt jelennek meg. | A láthatóság, a kameratávolság és a hangforrások száma kizárólag megjelenítési döntés. A gazdálkodás eredménye azonos bemenettel és tickkel visszajátszható maradjon. [Tick végi publikálás](../ForesTycoon.Simulation/World/SimulationWorld.cs) |
| TreeModels, Rendering, Models, Effects | A famorfológia a fajból, egyedből és fejlődési állapotból származik. A renderelőeszköz és pufferei kontextushoz kötöttek. A modellek és időjárási effektek ezekre a szolgáltatásokra épülnek. | A koronaformát egy helyen kell továbbfejleszteni, és minden részletességen ugyanabból a formából mintázni. A játékon és az editoron belül minden ablak saját GPU-erőforrást birtokol. [Famodell](../ForesTycoon.TreeModels), [grafikus környezet](../ForesTycoon.Rendering/RenderEnvironment.cs) |
| ForesTycoon | A GameWorld kapcsolja a szimulációhoz a terepjelenetet. A Viewport a kamerát, az előkészítést, a szimulációt és a rajzolást vezérli. A TerrainRenderer sorrendbe állítja az árnyékot, felszínt, vizet, erdőt, szereplőket és időjárást. A dioráma utófeldolgozása után kerül fel a HUD. | Itt találkozzon a hang és a látvány ugyanazzal a környezeti és mozgásmintával. A keverés és a színezés saját feladat marad. [Játékgazda](../ForesTycoon/World/GameWorld.cs), [rajzolási sorrend](../ForesTycoon/Rendering/Scene/TerrainRenderer.cs), [játékablak](../ForesTycoon/App/Viewport.cs) |
| Editor.Core, Editor, Tests | Az editor dokumentuma, visszavonása és előnézeti világa elkülönül. A játék és az editor megosztja többek között a vadanimációk mintavételezését és a megjelenítési kötéseket. A tesztek grafika nélküli szerződéseket és architektúrahatárokat is védenek. | A művész ugyanazt a fát, gépciklust és hangkötést állíthassa meg ugyanazon a fázison az előnézetben, amelyet a játék használ. [Megjelenítési kötések](presentation-bindings.md), [közös animációlejátszó](../ForesTycoon/Presentation/WildlifeAnimationPlayer.cs), [architektúratesztek](../ForesTycoon.Tests/ArchitectureTests.cs) |

## Mért kiindulóállapot

Apple M5, macOS arm64, OpenGL `4.1 Metal - 90.5`, Release, .NET 10.0.15. A játékablak fizikai képe 2560 × 1440 képpont. Jelenetenként és beállításonként egy 120 képkockás futás készült a kezdő kameránál. A medián és a 95. percentilis a 31–120. képkockára vonatkozik. A mérő az ablakcserét időzíti és minden képkockán bevárja a GPU-t. A számok ezzel a diagnosztikai protokollal ismételhetők. [Profiler](../ForesTycoon.Desktop/Diagnostics/ViewportFrameProfile.cs)

| Jelenet, kért famodell | Tényleges célszint mind a 120 képen | Medián | P95 | Beküldött csúcs / utolsó kép | Erdőpufferek / utolsó kép |
| --- | --- | ---: | ---: | ---: | ---: |
| Nyitójelenet, közepes | Közepes | 20,98 ms | 24,15 ms | 3,29 millió | 127,6 MiB |
| Kettős-gerinc, közepes | Közepes | 32,46 ms | 35,48 ms | 10,02 millió | 446,0 MiB |
| Kettős-gerinc, magas | Közepes | 33,83 ms | 45,21 ms | 10,02 millió | 446,0 MiB |

A rögzített magas kérésnél a motor a nézet becsült memóriaigényét is vizsgálja. A harmadik futás végén mind a 12 látható szakasz közepes volt, közeli szakasz nem készült el. A két Kettős-gerinc-sor eltéréséből magas részletességi felárat számolni hibás lenne. [Famodell kiválasztása](../ForesTycoon/Terrain/Forest/Terrain.ForestIndividuals.cs)

**A teljes képkockaidő mérhető, a GPU-költség helye ezen a driveren nyitott kérdés.** Minden passz GPU-időbélyegének különbsége nulla volt. A Kettős-gerinc mindkét futásán a driver mélységtextúra-mintavételi figyelmeztetést is adott. A passz CPU-idejébe beleszámíthat a korábban beküldött munka miatti drivervárakozás. Például a közepes profilon a `forest-machines` alatt 15,91 ms, a nyitójelenet `order-overlay` szakaszánál 5,25 ms volt a CPU-medián. Ezek alapján a gépmodell vagy a felület egyszerűsítése elhamarkodott lenne. A külön hangfrissítés idejét a Viewport képkockaprofilja sem fedi le. [Passzmérés](../ForesTycoon.Desktop/Diagnostics/RenderPassProfiler.cs), [hangfrissítés](../ForesTycoon/App/Viewport.Audio.cs)

A profil a `terrain-skirts` szakaszban a két közepes futáson 1,16 és 1,34 ms CPU-mediánt mért. A forrás alapján a négy oldal minden rajzoláskor újramintázza a magasságot és a talajrétegeket, tömböket foglal, majd ismét beküldi a színezett geometriát. Ez az adatfolyam változatlan terepen kiváltható. Az ebből visszanyerhető teljes képkockaidőt azonos képű A/B futással kell megállapítani. [Talajmetszet](../ForesTycoon/Terrain/Render/Terrain.TerrainRender.cs)

## Célarchitektúra

```mermaid
flowchart TD
    E["Editor · jelenet, szabályok és megjelenítési kötések"] --> S["SimulationWorld · lezárt tick"]
    S --> A["Gép, vad, mozgásfázis és hangesemény"]
    S --> C["Megváltozott terepszakasz és faegyed"]
    S --> W["Évszak, fény, szél, csapadék"]
    C --> B["CPU-előkészítés · szakasz és adatrevízió"]
    B --> G["RenderEnvironment · ellenőrzött GPU-feltöltés"]
    G --> R["TerrainRenderer · árnyék, felszín, erdő és szereplők"]
    A --> R
    W --> R
    A --> H["Hangkeverés · környezet, gépek és rövid hangok"]
    W --> H
    R --> P["Dioráma · fényelés és fókusz"]
    P --> U["HUD és kijelölés"]
```

A meglévő projekthatárok elégségesek ehhez a felosztáshoz. Az első integrációs pont a GameWorld. A lezárt tickből adjon át kis, típusos mintákat és változáslistát. A folyamatos mozgáshoz az előző és az aktuális mintát kell megőrizni. A faállapot és a terep szakaszonkénti revízióval követhető, így egyetlen fakivágás miatt nem kell minden képkockán lemásolni az erdőt. Az editor és a játék ugyanazt az előkészítőt használja, saját világazonosítóval.

| Változás | Előkészítés és tulajdonos | Amit a játékos a következő képen lát vagy hall |
| --- | --- | --- |
| Növekedés, lombszín, szél | A meglévő faállapot-puffer és shader kap új paramétert. Az egyedhez tartozó állandó mag őrzi az alakot és a fáziseltérést. | Folyamatos növekedés és fajonként eltérő mozgás. A törzstalp és az erdőhatár helyben marad. |
| Kivágás, út, helyi terepemelés | A térkép jelöli az érintett szakaszt és az érintkező lapokat. Az állandó fedési réteg rögtön követi a kivágást. A finom háló a már létező háttérfeladaton készül. | Az út szabaddá válik, a tuskó a helyén marad, az érintetlen állomány nem villan át másik alakra. |
| Talajfestés és perem szerkesztése | A felszíni anyagtérkép érintett téglalapja és a szomszédos sarokszínek frissülnek. A talajmetszet oldalanként megtartott puffer. A rétegmélység, szín, profilskála, peremmagasság és sarokszomszédság változása érvényteleníti. | A metszet a szerkesztett profilt mutatja kameraelfordítás és betöltés után is. |
| Gépciklus, rakományátadás | A tick végén közzétett gépazonosító, munkafázis és pozíció hajtja a darut, a rakományt és a térhangot. A rövid hangeseményhez külön sorszám tartozik. | A markoló zárásakor egyetlen hang szólal meg, a rönk ugyanabban a fázisban kerül át. |
| Pályacsere, editor-újratöltés | A háttérfeladat a világazonosítót és a revíziót is viszi. A renderelőszál feltöltés előtt ellenőrzi őket, a régi erőforrásokat a saját grafikus környezete szabadítja fel. A hangkeverő elengedi a megszűnt forrásokat. | Az első új kép és a hallható gépek már ugyanahhoz a pályához tartoznak. |

## A látvány és a hang megvalósítása

**Erdő.** A csertölgy széles vázágaira több, eltérő méretű karéj kerüljön. A nyírnél keskenyebb, fényáteresztőbb korona és világos törzs, a lucnál lefelé szélesedő, szintezett ágörv legyen az elsődleges fajbélyeg. Az egyedi mag, a kor és a növekedési tér határozza meg az aszimmetriát. Az összefüggő koronatömeg oldalról kapjon tónuskülönbséget. Az erdőszélen a meglévő hézagokban látszódjon az avar, az alacsony lomb és a vázág. A játékos a gyérítés után ugyanazokat a meghagyott egyedeket ismerhesse fel. Először egy tölgyes szegély készül el közelre, középre és távolra ugyanabból a morfológiából. A távoli, példányosított fák fedése, a hiszterézis és a meglévő átmeneti maszk biztosítja a folytonosságot. [Távoli példány](../ForesTycoon/Terrain/Forest/Terrain.ForestCoverage.cs), [részletességi átmenet](../ForesTycoon/Rendering/Forest/ForestVisualState.cs)

**Terep és víz.** A terepmagasság, a jármű talajkapcsolata és az erdő elhelyezése ugyanazt a térképet olvassa. A látvány három térléptéken épüljön fel. Távolról a gerinc, a völgy és a vízfolyás adjon tónusfoltot. Középtávon az avaros erdőszél, a nedves mélyedés és az útpadka tegye olvashatóvá a felszínt. Közelről világkoordinátához rögzített szemcse és keréknyom adjon anyagérzetet. A jelenlegi sarokszín-keverés és talajmintázat jó alap. Helyi festéshez előbb a szomszédos szakaszokra is kiterjedő érvénytelenítés készüljön el. A vízpart vonala, az áradás széle és a kijelölés egyezzen a cellaállapottal mindhárom távolságon. [Talajanyag és anyagtérkép](../ForesTycoon/Terrain/Render/Terrain.Ground.cs), [tartós tereppufferek](../ForesTycoon/Terrain/Render/Terrain.StaticGeometry.cs), [talajszelvények](../ForesTycoon/World/GameWorld.SoilProfiles.cs)

**Dioráma.** Az áttekintő nézetben legyen olvasható a talajtest két oldallapja és a sötét alsó perem. A világosabb és árnyékosabb lap különüljön el, a talajszintek színe és sorrendje a pálya tényleges profilját kövesse. A műveleti nézetben a kijelölt munkagép, a markoló és a lerakási pont maradjon éles akkor is, amikor a képközéptől eltávolodik. A mélységélességet ehhez a meglévő fókuszsíkhoz adott, simított célponttal lehet vezetni. A motornak már van kontaktárnyéka, színkorrekciója, vignettája és mélységalapú elmosása. Az első művészeti változat ezeket hangolja. A rács építéskor határozott, szemlélő nézetben halkabb legyen, az aktív csempe szegélye végig látható maradjon. [Utófeldolgozás](../ForesTycoon.Rendering/OpenGl/OpenGlPostProcess.cs), [grafikai beállítások](../ForesTycoon/Rendering/Gpu/GraphicsSettings.cs)

**Animáció.** A szél egyik összetevője lassan haladjon át a koronacsoportokon, az apró ágvégi eltérés egyedhez kötött legyen. A törzstalpnál nulla, a koronacsúcson fajfüggő legyen a kitérés. A fő kép és az árnyék ugyanazt az időt és szélirányt használja. A gép kerékforgása a megtett távolságot, a daru és a rakomány a publikált munkafázist kövesse. Távolról ismételhető pózminta használható, miközben a talajérintés, a markoló és a teher kapcsolata közös marad. A vadnál az állás és járás meglévő klipkeverése adja az alapot. Szünetkor a gépi munkafázis álljon meg. 256× gyorsításkor a hónapok haladását a lomb és az állományváltozás érzékeltesse, a szél vizuális frekvenciája maradjon követhető. [Darumozgás](../ForesTycoon/Rendering/Scene/ForwarderCraneRig.cs), [animációs események](../ForesTycoon/Presentation/ActorAnimationEvents.cs)

**Hang.** A mai keverő tud évszakos átmenetet, szelet, csapadékot és korlátozott számú térbeli géphangot. Erre épülhet a lombkoronán átfutó széllökés, a tisztás felé nyíló erdőhang és a rövid munkahang. Az észlelt erdőborítást a hallgató körüli kis körzetből kell mintázni. Egy közeli rakodásnál a motor folyamatos, a hidraulika a mozgás erősségét követi, a fa koppanása egyszeri esemény. A kamera távolodásával az egyedi motorhang fokozatosan simuljon a környezetbe. Gyorsításkor a közeli fontos esemény elsőbbséget kapjon, az egy képre jutó távoli ismétlések összevonhatók. A szerkesztőben ugyanazt a ciklust lehessen végighallgatni a markoló képe mellett. [Környezeti keverő](../ForesTycoon/Audio/AmbientSoundscape.cs), [térbeli hangforrások](../ForesTycoon/Audio/SpatialMachineAudio.cs)

## Megvalósítás és átvétel

A 60 kép/s itt javasolt tervezési cél. A célhardver első mérési pontja az Apple M5, a céljelenet a Kettős-gerinc rögzített közepes famodellel, 2560 × 1440 fizikai felbontáson, bekapcsolt diorámával. Állandósult mozgásnál 16,7 ms P95 a cél. A teljesülést legalább három egymást követő, azonos útvonalú futáson kell bemutatni. A Windows laptop és a meglévő, hardverhez kötött nagyvilág-mérés önálló összehasonlítás marad. [Windows laptopmérések](laptop-render-performance.md), [nagyvilág-protokoll](large-world-performance.md)

| Sorrend | Szállítható változtatás | Döntési próba |
| --- | --- | --- |
| 1. Megbízható időmérés | GPU-időbélyeg érvényességének ellenőrzése. Nem mérhető időhöz külön állapot kerüljön. A mélységtextúra-figyelmeztetés lokalizálása. Az audiofrissítés, a CPU-előkészítés és a driverben töltött idő külön mérése. | Közelre és távolra van ellenőrzött árnyék- és mélységkép. A profil rögzíti a kért és a tényleges famodellt, az adaptert, a képméretet és a kameraútvonalat. |
| 2. Azonos kép, olcsóbb előállítás | Megtartott talajmetszet, helyi anyagtérkép-frissítés. A gép- és overlay-passz belső mérése után csak a bizonyítottan ismételt előkészítést kell átalakítani. | Rögzített kamera, idő, szél és grafikai beállítás mellett az azonos kép pixelkülönbsége ugyanazon a gépen nulla a geometria-újrahasználati változatnál. Stabil terepnél nulla metszet-újraépítés. Peremfestés, magasságmódosítás és világcsere után a teljes újraépítés referenciaeredménye áll elő. |
| 3. Egy játszható erdőszegély | A Kettős-gerinc egy tölgyfoltjának koronája, avarja, szélmozgása és fókusza készüljön el együtt. Innen terjeszthető a megoldás a többi fajra. | Azonos egyedek, azonos kamera és idő mellett készüljön közeli, közepes és távoli párkép, majd pásztázó klip. Kijelölésnél, kivágásnál és gyors zoomnál megmarad a munkaterület, a korona körvonala és a fedés. Azonos célminőségnél a P95 maradjon a három alapfutásból mért szórási tartományon belül vagy javuljon. |
| 4. Teljes gépi munkaciklus | Egy rakodás a megközelítéstől a teher lerakásáig, szinkron daruval, rakománnyal, térhanggal és érintkezési hanggal. | Normál sebességnél a kép és a koppanás kiváltása legfeljebb egy 30 Hz-es tickkel térjen el. Mérendő a tényleges eszköz kimeneti késése is. Szünet, betöltés és pásztázás után nulla ismételt koppanás, a hurok és az aktív forrásszám követi a gépállapotot. |
| 5. Kiterjesztés és terhelés | Évszak, vihar, havas talaj, árvíz, gyérítés és 256× gyorsítás az editorban és a játékban, azonos projektből. | A kezdőkép, hideg gyorsítótáras első kép, finomításra váró szakaszok, állandósult P50/P95/P99, hónapforduló és memória külön szerepeljenek. A 64² és 128² térképes Sunny/Storm próbák egészítsék ki a valódi jeleneteket. |

A teljesítmény és az alkotói szándék két külön mérce. A geometria-gyorsítást változatlan képpel kell átvenni. Az új korona és a fényelés szándékos képi eltérés. Ennél az oldalpáros művészeti ellenőrzés mellett a fák helye, az erdőszegély fedése, az évszak, a gyérítés utáni rés és a kijelölés olvashatósága ad ismételhető feltételt. Minden idősor mellé kerüljön a tényleges LOD-eloszlás, hogy egy olcsóbb modellre váltás látható legyen.

## A fejlesztés előtti vizsgálat megismétlése

A kiinduló munkafán készült Release build 0 hibával és 0 figyelmeztetéssel fordult. A natív OpenAL-próba teszthanggal végigvitte a nyolc környezeti hang kötését, a térbeli forráskorlátot, a hurokfolytonosságot, a szünetet és a visszatérést. A valódi erdő- és gépfelvételek művészeti meghallgatása a következő szakasz része.

A fejlesztés előtti teljes tesztfutásban 2063 tesztből 2061 sikerült, 2 elbukott. A `RecordedOpeningSaveCanStillBeLoaded` és a `GameStartsFromTheShippedOpeningSceneAndItsMissions` egyaránt az archivált `Graphics` ujjlenyomatnál tért el. Az ellenőrzés a grafikai objektum minden példánymezőjét beolvassa, beleértve a közelmúltban hozzáadott `ForestQuality` és `ForestTiming` futásidejű mezőt. Az első fejlesztési szakaszban a jelenet szerzői beállításai kapjanak önálló, explicit referenciát, az adapterfüggő vezérlő pedig saját működési próbát. Az archivált kép és a terepadatok továbbra is külön ellenőrizhetők. [Ujjlenyomatképzés](../ForesTycoon.Desktop/Diagnostics/OpeningSceneReference.cs), [archivált értékek](references/opening-scene/fingerprints.json)

```sh
dotnet build ForesTycoon.sln -c Release
dotnet test ForesTycoon.Tests/ForesTycoon.Tests.csproj -c Release --no-build
dotnet ForesTycoon/bin/Release/net8.0/ForesTycoon.dll --audio-smoke-test
dotnet ForesTycoon/bin/Release/net8.0/ForesTycoon.dll \
  --scene-project ForesTycoon/Content/Scenes/kettos-gerinc.project.json \
  --forest-detail medium --profile-frame-count 120 \
  --profile-frames artifacts/engine-design-2026-11-27/ridge-medium.json
```

A másik két profilt az `opening.project.json` jelenettel és a Kettős-gerinc `--forest-detail high` beállításával lehet újramérni, külön kimeneti fájllal. A mellékelt játékfotó egy külön `--capture-frame` futás 60. képe, a HUD-dal együtt. A művészeti párja a beépített ImageGen eszközzel készült. A képalkotás szövege az újraértelmezéshez következik.

<details>
<summary>A célképhez használt képleírás</summary>

Készíts művészeti célképet a mellékelt ForesTycoon-játékkép alapján. Tartsd az izometrikus kamerakivágást, a középső tisztásokat, a bal alsó utat és a jobb oldali fenyőcsoportot. A felület és a feliratok helyén folytatódjon az erdő. Kézzel festett, matt terepasztal finom, egyszerűsített térbeli formákkal. A tölgy koronája szabálytalan széles karéjokból épüljön, a szegélyen látszódjanak az elágazások és az újulat. Meleg oldalvilágítás, tompa moha- és olívazöld, hűvös erdőbelső, avarbarna útszél. A munkaterület legyen éles, a távoli koronák enyhén lágyak. Őrizd meg az állomány sűrűségét és a játékléptéket. Széles, 16:9 képkivágás, szöveg nélkül.

</details>

<details>
<summary>A birtoknézethez használt képleírás</summary>

Önálló művészeti tanulmány egy erdőgazdálkodási játék távoli birtoknézetéhez. Széles, ortografikus terepasztal, teljes egészében látható alacsony talajmetszettel, meleg papírháttéren. Saját kompozíció: patakvölgy fut átlósan a bal előtérből a jobb hátsó nyeregbe, a patakon apró úthíd van. Egy íves, világos murvás erdészeti út a hídhoz és a bal oldali rakodóhoz vezet. Az út mellett rakott zöld forwarder, a sötétebb közeli tölgyesből egyetlen keskeny KETTŐS keréknyom vezet a rakodóig. A hátsó vegyes állomány egyetlen kijelölt részletének diszkrét törtfehér szaggatott határa követi a terepet. A jobb hegyoldalon két apró állvány között kifeszített vékony sötét tartókötél, rajta futómacska és rövid függőleges kötélen szerény rönkteher; látszódjon a levegő a teher alatt. Foltos koronasűrűség, széles tölgyek, légies nyírek és sötét fenyők, valószerű évszakos színek, tompa arany oldalvilágítás. A nyílt réten csak néhány tárgyszerű léptékjel. Matt festett, finoman szögletes makett, jól olvasható nagy színfoltok és természetes méretarány. Az úthálózat, nyom, kötél és részlethatár kis méretben is megkülönböztethető. Szöveg, keret, jelmagyarázat és felhasználói felület nélkül.

</details>
