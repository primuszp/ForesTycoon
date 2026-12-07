# A ForesTycoon motor műszaki felülvizsgálata

2026. november 28. A motor mércéje a játékos által épített, menthető erdőgazdaság. Egy új gép vagy erdőkezelési szabály akkor illeszkedik jól a keretrendszerbe, ha ugyanazt az eredményt adja az editor előnézetében, játék közben és visszatöltés után. A megjelenítésnek közben több képkockája is lehet egyetlen gazdasági vagy ökológiai lépés alatt.

Az első felülvizsgálat végén a megoldás 14 projektje között 47 közvetlen projekthivatkozás van. A függőségi gráf körmentes. A játékprojektben 188, a szimulációban 100, a grafikus editorban 89 C#-forrásfájl található a generált buildkimenetek kihagyásával. A réteghatárokat ezért a hivatkozások mellett működés közben is vizsgáltuk, különösen világcserénél és félkész szimulációs lépésnél.

## Összevetés működő motorokkal

| Terület | Ipari példa | ForesTycoon és a döntés oka |
| --- | --- | --- |
| Modulfüggőségek | Az Unreal buildrendszere a modulokhoz deklarált függőségek alapján épít. [Unreal Engine Modules](https://dev.epicgames.com/documentation/en-us/unreal-engine/unreal-engine-modules) | A C#-projekt a fordítási határ. A szimuláció mentésbetöltéshez csak az aktív algoritmus azonosítóját olvassa. Ezt a szerződést a Rules modulba emeltük. A gráffordító külön eszköz marad és a szimuláció önállóan csomagolható. |
| A világ léptetése | Az Unreal nevesített frissítési csoportjai megadják, mely állapot olvasható egy rendszer futásakor. [Actor Ticking](https://dev.epicgames.com/documentation/unreal-engine/actor-ticking-in-unreal-engine) | A sorrend játékszabály. A gép áthaladása például még az útkopást olvasó szabály előtt történik. A központi sorrend olvasható marad, és ugyanott lép át az időmérés is a következő fázisba. |
| Képkocka és szimuláció | A Godot külön kezeli a fix lépéseket és a képkockákhoz szükséges interpolációt. [Physics interpolation](https://docs.godotengine.org/en/latest/tutorials/physics/interpolation/physics_interpolation_introduction.html) | A felvételezett járműmozgást, munkagép-animációt, készletet és géphangot a világ a lezárt ticknél teszi elérhetővé. Egy hosszú lépés alatt az ablak tovább rajzolhatja az előző mintát. |
| Motor és alkalmazás | A Godot külön rétegekbe szervezi a jeleneteket, az alacsonyabb szintű szolgáltatásokat és a platformillesztést. [Godot architecture](https://docs.godotengine.org/en/stable/engine_details/architecture/godot_architecture_diagram.html) | A saját Engine, Simulation, Rendering és Editor.Core határok hasznosak. A kezdeti felmérés feltárta az editor függését a játék futtatható projektjétől. A leválasztott asztali futtatóréteget és ellenőrzését a második ütem ismerteti alább. |

## A forrásban javított hibák

- **Fordítófüggőség.** A mentett világ aktív algoritmusrevíziójának ellenőrzése a teljes C#-gráffordítót behozta a Simulation függőségei közé. A fájlformátum és a régi fordítóoldali API megmaradt. Architekturális teszt ellenőrzi a szimuláció projekt- és assembly-határát. [Futtatóazonosító](../ForesTycoon.Rules/AlgorithmRuntimeManifest.cs) · [Réteghatártesztek](../ForesTycoon.Tests/ArchitectureTests.cs)
- **Hibás fázishoz írt futásidő.** A következő fázis első munkaszelete az előző mérését terhelhette. Most a fázis belépési pontján vált az óra, és a két szelet között eltelt idő kimarad. Nyolc fázis külön mérhető, köztük a negyedéves fenntartás és a megjelenítési állapot lezárása. A vezérelt órás teszt a felfüggesztést is ellenőrzi. [Tick](../ForesTycoon.Simulation/World/SimulationWorld.Tick.cs) · [Időmérés](../ForesTycoon.Tests/TickProfilerTests.cs)
- **Útvonalak tulajdonosa világcserekor.** A rakománykönyvelés, a járműpark és a logisztika egy adott térképhez és erdőhöz tartozik. Most együtt épülnek fel és együtt kerülnek át a betöltött világba. A régi flotta megtartott útvonallekérdezése is a régi térképet olvassa. A szinkron és a szeletelt útvonalszámítást eltérő úthálózatú világokkal ellenőrizzük. [Fuvarrendszer](../ForesTycoon.Simulation/World/Cargo/ForestTransport.cs) · [Világcserepróbák](../ForesTycoon.Tests/SavedWorldTransitionTests.cs)
- **Felesleges allokáció az előnézetben.** A szeletelt gyorsítótár újrahasználja a kérés listacsomópontját. A regressziós próba bemelegítés után 4096 váltakozó találatot vizsgál. A meghiúsuló feladat felszabadul, és ugyanazzal a kulccsal ismét kérhető. A világ a mozgás és munkagép-animáció ideiglenes listáit is újrahasználja, a publikálási határ megőrzésével. [Előnézet tesztjei](../ForesTycoon.Tests/SlicedPreviewCacheTests.cs) · [Publikálás](../ForesTycoon.Simulation/World/SimulationWorld.Publication.cs)

## Az első felülvizsgálatban kijelölt munka és elfogadási feltételek

| Sorrend | Nyitott határ | Mikor tekinthető késznek? |
| --- | --- | --- |
| 1 | A grafikus editor a játék exe-projektjére hivatkozik. A GameWorld örökléssel kapcsolja a grafikát a szimuláció életciklusához. | Mindkét ablak ugyanazon megjelenítési szolgáltatást példányosítja. A grafikus erőforrásokat a tulajdonos szálon hozzuk létre és szabadítjuk fel. A két alkalmazás közötti projekthivatkozás megszűnik. A natív próbák lefedik az előnézet megszakítását, újratöltését és bezárását is. |
| 2 | A Viewport részleges osztályaiban találkozik a munkaszervezés, a világváltás, a bemenet és a felület. | A következő változtatást az érintett művelet szerint vezessük ki. Például a világváltást a játékablak nélkül lehessen végigvinni, meghiúsítani és ismételni. A natív ablak és a HUD ugyanazt az eredményt kapja. |
| 3 | A terep erdőegyedeinek rajzolása és a szabályobjektumok nagy kódterületet érintenek. | Egy új fafaj, illetve egy készletet olvasó editorszabály bevezetésekor külön lehessen ellenőrizni az egyedgenerálást, az állapotlekérdezést és a renderelt eredményt. A látható egyedek, az anyagmérleg és az azonos kamerás kép legyen reprodukálható. |
| 4 | A szimulációs fázisidő csak része a képkockának. A natív teljesítmény és a kiadhatóság platformfüggő. | Ismételt nagyüzemi pásztázás rögzített kamerával és részletességgel. Rögzítendő a mintaszám, P95, maximum és a 16,67 ms fölötti minták száma. A Windows és macOS natív próbának külön eredménye legyen. |

A korábbi fejlesztési terv tartalmazza a mentés, a közzététel, a determinisztikus visszajátszás és a hardveres ellenőrzés részletes követelményeit. [Platformterv](platform-architecture-plan-2026-11-14.md) · [Üzemi pályák és mérőparancsok](motor-allapot-2026-11-28.hu.md)

## Ellenőrzés megismétlése

A repó gyökeréből, visszaállított NuGet-csomagokkal a következő parancsok építik a Release-változatot és futtatják a próbákat. A két grafikus futtatáshoz natív ablak és működő OpenGL-környezet szükséges.

```sh
dotnet build ForesTycoon.sln -c Release --no-restore
dotnet test ForesTycoon.Tests -c Release --no-build
dotnet publish ForesTycoon.Simulation -c Release --no-build -o artifacts/engine-refactor/headless
dotnet ForesTycoon/bin/Release/net8.0/ForesTycoon.dll --verify-oak-cycle artifacts/engine-refactor/final-game
dotnet ForesTycoon.Editor/bin/Release/net8.0/ForesTycoon.Editor.dll --verify-oak-cycle artifacts/engine-refactor/final-editor
```

A grafikus próba kilenc ponton rögzíti a szimulációs lépést és az anyag útját. A két naplóban a faanyag helye és mennyisége közvetlenül összevethető. A képernyőképek külön mutatják a tuskót, a feldolgozást, a sarangot, a járműveket és a fűrészmalmi átadást. Az önálló szimulációs csomag tényleges futási függőségeit a kimeneti `ForesTycoon.Simulation.deps.json` sorolja fel.

### Helyi Release-eredmények

Mind a 2103 teszt sikeres volt. A két natív tölgyespróba kilenc-kilenc állapota lépésszámra és a naplózott készletekre egyezett. A 3235. lépésig 8,24121 m³ ért be a malomba, ebből 7,61289 m³ került feldolgozásra és 0,62832 m³ maradt készleten. [Tesztfutás](references/engine-validation-2026-11-28/engine-refactor/final-tests.txt) · [Játék](references/engine-validation-2026-11-28/engine-refactor/final-game.txt) · [Szerkesztő](references/engine-validation-2026-11-28/engine-refactor/final-editor.txt)

A nagyüzemi birtokon Apple M5 grafikával, 2560 × 1440 felbontásban, kétszeres szimulációs sebességgel és rögzített közepes erdőrészletességgel mértünk. Menetenként 30 bemelegítő és 900 értékelt képkocka készült. Mindkét menet mind a 930 kameramintája, látható terepdarabszáma és kész erdődarabszáma részletességi szintenként egyezett a korábbi referenciával. Mindkét fuvarszimuláció a 2922. lépést érte el azonos végső járműrakománnyal és malmi átvétellel.

| Menet | Motor képkockaideje, P95 / maximum | Két képcsere közötti idő, P95 / maximum | Képcsereköz 16,67 ms felett |
| --- | --- | --- | --- |
| [Első](references/engine-validation-2026-11-28/engine-refactor/haul-pan-1.json) | 12,18 / 14,12 ms | 12,24 / 14,17 ms | 0 / 900 |
| [Második](references/engine-validation-2026-11-28/engine-refactor/haul-pan-2.json) | 12,11 / 14,37 ms | 12,16 / 14,42 ms | 0 / 900 |

A képcsereköz az alkalmazásban mért érték. A kijelző fizikai képváltásainak időzítését ez a próba külön műszerrel nem mérte. A két futás a keret teljesítését igazolja ezen az útvonalon és hardveren. Az egyes refaktorálások önálló sebességhatását elkülönítő A/B mérés itt nem készült.

## Második ütem – önálló grafikus futtatóréteg

A `ForesTycoon.Desktop` osztálykönyvtár birtokolja a közös asztali jelenet, a hang és a grafikus erőforrások kódját. A játék és az editor két külön belépési pont. A meglévő terep- és megjelenítési forrásokat a Desktop projekt a korábbi elérési útjukról fordítja, ezért a forrásra mutató hivatkozások és a tartalomfájlok útvonalai használhatók. A gráffordító gyorsítótárának kulcsa a Desktop változásait is követi. Az editor alapértelmezett szabálypróbája a saját futtatható állományát indítja a közös szimulációs parancssori módban. Egyedi lefordított gráfhoz továbbra is a hozzá tartozó futtató indul.

A `DesktopWorldScene` komponens hozza létre, készíti elő és szabadítja fel a terepet és a renderert. Világcserénél a már előkészített erőforrások kerülnek a futó világba. A szimuláció az opcionális `IWorldScene` szerződést ismeri. A `GameWorld` a meglévő hívók világadaptere maradt. A betöltés sikerét, megszakítását vagy hibáját a kérés saját eredménye hordozza, amelyet a játék és az editor ugyanúgy értelmez. Egy későbbi újrapróbálás után is olvasható az első hiba. [Jelenet életciklusa](../ForesTycoon.Desktop/DesktopWorldScene.cs) · [Világcsere eredménye](../ForesTycoon.Simulation/World/Persistence/WorldReplacement.cs)

A kötegelt faháló-generálás átkerült a grafika nélkül futtatható TreeModels modulba. A soros és párhuzamos út eredményét törzsre, ágakra és koronára külön hasonlítja össze a teszt. A szabálymotor a C#-tulajdonságok olvasóit és íróit tulajdonságonként gyorsítótárazza. Ugyanezeket a műveleteket használja egy szerkesztői szabály és a mentett objektum mezőinek visszaállítása. [Fahálók](../ForesTycoon.TreeModels/Meshing/TreeMeshBatch.cs) · [Szabálymezők](../ForesTycoon.Simulation/World/RuleFieldAccessors.cs)

A macOS natív próbán három ablak egymásba ágyazott használata után helyreállt az OpenGL- és ImGui-környezet. Az előnézet bezárása után a játék shaderje tovább működött. A hibás ablakbetöltés felszabadította az erőforrásait. Külön próba szakította meg a mentés betöltését a grafikus előkészítéskor, majd ugyanabból a fájlból sikeresen megismételte a betöltést. A játék és az editor a 480. lépésnél nyitotta újra a birtokot. Az editor szüneteltetés és folytatás után egy aktív járműhangot is igazolt. [Ablakok](references/engine-validation-2026-11-28/desktop-runtime/lifecycle.txt) · [Checkpoint](references/engine-validation-2026-11-28/desktop-runtime/checkpoint.txt) · [Játék](references/engine-validation-2026-11-28/desktop-runtime/game-load.txt) · [Editor](references/engine-validation-2026-11-28/desktop-runtime/editor-load.txt)

Az aktuális gráf 15 projektből és 48 közvetlen projekthivatkozásból áll, körmentes. A Release build 0 hibával és 0 figyelmeztetéssel készült el. Mind a 2105 teszt sikeres. A tiszta editorcsomag saját gyermekfolyamataival 142 mezőt hasonlított össze a 480–510. lépés között. A két natív tölgyespróba kilenc állapotában a lépésszám és a faanyag könyvelése egyezett. A korábbi azonos kamerás képekhez képest a 18 kép PSNR-értéke 47,47–98,41 dB volt. [Release build](references/engine-validation-2026-11-28/desktop-runtime/final-build.txt) · [Tesztek](references/engine-validation-2026-11-28/desktop-runtime/final-tests.txt) · [Szabálypróba](references/engine-validation-2026-11-28/desktop-runtime/comparison/comparison.json) · [Képi összehasonlítás](references/engine-validation-2026-11-28/desktop-runtime/image-comparison.json)

A játék és az editor Windows x64 csomagja elkészült. A dedikált Windowsos mérés a repó ForesTycoon-VEGA futtatójához tartozik. Ez a gép a helyi ellenőrzés idején offline volt. A Windows hardveres elfogadáshoz az aktuális forrásváltozat natív tesztjének és teljesítménypróbájának naplója szükséges. [Hardveres ellenőrzés](../.github/workflows/engine-hardware-validation.yml)

Az átalakítás utáni két Apple M5 mérés ugyanazt a 2560 × 1440-es nagyüzemi útvonalat járta be kétszeres szimulációs sebességgel. A kamera és a látható erdődarabok a korábbi menettel mind a 930 képkockán egyeztek. Mindkét futásban 900 képkockát értékeltünk, és mindkét fuvar a 2922. lépésig jutott azonos rakománnyal és malmi átvétellel.

| Menet | Motor P95 / maximum | Képcsereköz P95 / maximum | Képcsereköz 16,67 ms felett |
| --- | --- | --- | --- |
| [Első](references/engine-validation-2026-11-28/desktop-runtime/haul-pan-1.json) | 13,31 / 15,69 ms | 13,34 / 15,73 ms | 0 / 900 |
| [Második](references/engine-validation-2026-11-28/desktop-runtime/haul-pan-2.json) | 13,98 / 15,77 ms | 14,01 / 15,81 ms | 0 / 900 |

A korábbi két futásban a képcsereköz P95 értéke 12,24 és 12,16 ms volt. Az új futásokban kisebb az időtartalék. A külön indítások összevetése nem választja el a kódváltozás hatását a rendszer és a GPU ütemezésének ingadozásától.

A natív hardveres ellenőrzés most a tölgyes teljes fuvarciklusát is lefuttatja külön játék- és editorablakban. A közös PowerShell-próba a kilenc állapot sorrendjét, a lépésszámot, az anyagmérleg naplózott értékeit és a képernyőképek létrejöttét ellenőrzi. A macOS-próba sikeres volt. Külön visszajátszásban egy eltérő lépésszám és egy hiányzó malmi átadás egyaránt hibát eredményezett. A GitHub API a következő ellenőrzéskor nulla regisztrált repófuttatót adott vissza. [Hardveres próba](../tools/verify-oak-cycle.ps1) · [Natív összevetés](references/engine-validation-2026-11-28/desktop-runtime/verified-oak-cycle.txt)

## Harmadik ütem – világváltás és ablakbemenet

A játék és az editor ugyanazzal a `StartupWorldLoad` művelettel indít projektet vagy mentett birtokot. A művelet birtokolja a szakaszos létrehozás iterátorát. Az ablak akkor veszi át a világot, amikor a létrehozás befejeződött. A játék képernyőjéhez szükséges terepgeometria előkészítése a grafikus szálon, időkerettel fut. Az editor a saját előnézeti kamerájához készíti elő a megjelenítést. [Pályaindítás](../ForesTycoon.Desktop/StartupWorldLoad.cs)

A futó birtok cseréjét mindkét ablakban a `WorldLoadSession` követi. Az eredmény a kéréshez és az azt indító világpéldányhoz tartozik. A tickhatárra váró betöltés külön megszakítható akkor is, ha másik kérés van mögötte. A játék a világcsere után eldobja az előző birtokon megkezdett egérgesztust, az editor megszakítja az ecsetvonást és törli a megkezdett út kezdőpontját. [Világváltás](../ForesTycoon.Desktop/WorldLoadSession.cs) · [Regressziós próbák](../ForesTycoon.Tests/SavedWorldTransitionTests.cs)

A natív ablak a saját ImGui-környezetébe továbbítja a billentyűt, a szöveget és az egeret. A játékban külön komponens értelmezi a kamera mozgását és a lenyomástól az elengedésig tartó gesztust. A gyorsbillentyűket külön leképezés fordítja a HUD műveleteire. Az eszközhöz csak az aktuális világban kezdett gesztus elengedése jut el. A regressziós próba ezt egy depó elhelyezésével ellenőrzi. [Bemenet](../ForesTycoon.Desktop/GameSceneInput.cs) · [Gyorsbillentyűk](../ForesTycoon.Desktop/GameShortcuts.cs) · [Gesztuspróbák](../ForesTycoon.Tests/WorldInteractionControllerTests.cs)

A kétablakos natív próba felváltva küldött billentyűlenyomást és -elengedést a játéknak és az editornak, majd mindkét ablakban visszaolvasta a billentyű állapotát. Mindkét alkalmazás ugyanazt a mentést nyitotta újra a 480. szimulációs lépésnél. A Windowsos natív és hardveres mérés külön kiadási lépés. [Ablakpróba](references/engine-validation-2026-11-28/viewport-services/final-lifecycle.txt) · [Játék](references/engine-validation-2026-11-28/viewport-services/final-game.txt) · [Editor](references/engine-validation-2026-11-28/viewport-services/final-editor.txt)

A Release tesztkészlet 2107 próbája átment. A tölgyes fuvarciklusának kilenc ellenőrzési pontján egyezett a játék és az editor szimulációs állapota. Az Apple M5-ön két pásztázás mind a 930 kameramintája és az erdő részletességi szintje egyezett a referenciaútvonallal. A 30 bemelegítő képkocka után a képkockaidő P95-e és maximuma az első futásban 13,39 és 16,04 ms, a másodikban 14,08 és 16,41 ms volt. A képcserék közötti leghosszabb idő 16,07 és 16,45 ms volt. [Első mérés](references/engine-validation-2026-11-28/viewport-services/haul-pan-1.json) · [Második mérés](references/engine-validation-2026-11-28/viewport-services/haul-pan-2.json)

## Negyedik ütem – az erdőegyedek előállítása

A publikált faegyedből a `ForestIndividualGenerator` számítja a talajon elfoglalt helyet, a törzs és a korona méreteit, valamint a szomszédos koronák hatását. Az élő egyedek részletes modellje, az álló holtfa és a távoli erdőpéldány ugyanebből a komponensből kapja a bemenetét. A részletességi szintek közötti váltáskor a koronaalak számítása továbbra is az adott terepdarab rögzített állapotát használja. A tereprajzoló ütemezi a látható terepdarabok munkáját, tárolja a grafikus puffereket és végrehajtja a rajzmeneteket. A lejtős talajon végzett teszt grafikus ablak nélkül hasonlítja össze minden ültetett tölgy tövét a terepfelület pontjával a részletes és a távoli ábrázolásban. [Egyedgenerátor](../ForesTycoon/Presentation/ForestIndividualGenerator.cs) · [Erdőegyedek tesztjei](../ForesTycoon.Tests/ForestIndividualTests.cs)

Az álló tölgyes képi próbája mindkét Release alkalmazásban a `--inspect-oak-stand <kimeneti-könyvtár>` kapcsolóval indítható. A próba megállítja a szimulációt, a gyérítésre kijelölt terület első cellájára állítja a kamerát, és megvárja, amíg minden látható erdődarab eléri a rögzített közepes részletességet. A tényleges kameraközéppont, dőlés, elfordulás és képpontlépték ellenőrzése után a két ablak azonos méretű középső képkivágást ment.

### Az erdőegyedek leválasztása utáni elfogadási mérés

A Release build 0 hibával és 0 figyelmeztetéssel készült el. A teljes tesztkészletben mind a 2108 próba átment, kihagyás nélkül. A natív editor a tölgyes fuvarját a 3235. szimulációs lépésig követte. Mind a kilenc ellenőrzési pont lépésszáma és anyagmérlege egyezett a játék rögzített fuvarjával. A malom összesen 8,24121 m³ fát vett át, ebből 7,61289 m³-t feldolgozott és 0,62832 m³ maradt készleten. A gépeken, a sarangokban és úton lévő faanyag mennyisége ekkor nulla volt. [Tesztnapló](references/engine-validation-2026-11-28/forest-acceptance/tests.txt) · [Editor](references/engine-validation-2026-11-28/forest-acceptance/editor.txt) · [Játékreferencia](references/engine-validation-2026-11-28/forest-generation/after/game.txt) · [Malmi átadás](references/engine-validation-2026-11-28/forest-acceptance/editor/09-mill.png)

Az Apple M5-ön, 2560 × 1440 képponton, kétszeres szimulációs sebességgel és rögzített közepes erdőrészletességgel mindkét futás 930 kameramintája, látható terepdarabjai, erdőrészletességi szintjei és végső fuvarállapota egyezett a megfelelő korábbi futással. Az első 30 képkocka bemelegítés volt.

| Menet | Motor P95 / maximum | Képcsereköz P95 / maximum | 60 Hz-es keretet túllépő képcserék |
|---|---|---|---|
| [1.](references/engine-validation-2026-11-28/forest-acceptance/haul-pan-1.json) | 13,90 / 16,29 ms | 14,04 / 16,31 ms | 0 / 900 |
| [2.](references/engine-validation-2026-11-28/forest-acceptance/haul-pan-2.json) | 13,99 / 16,15 ms | 14,04 / 16,18 ms | 0 / 900 |
