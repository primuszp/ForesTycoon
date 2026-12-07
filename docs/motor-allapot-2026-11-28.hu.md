# A ForesTycoon motorja az erdőgazdaság működése felől

A motor feladata, hogy a játékos útépítési, gyérítési és fuvarszervezési döntéseit évekig folytatható birtokállapotként kezelje. Egy kivágott törzsnek, a kihordó rakományának és a malomnak ugyanahhoz a gazdasághoz kell tartoznia akkor is, amikor a játékos felgyorsítja az időt, újranyit egy mentést vagy a szerkesztőben vizsgál meg egy rakodást. A november 28-i felmérés ezt a működést követte a 14 projektből álló megoldásban.

## Képességek és határok

| Terület | Mi működik a forrásban és a játékban? | Hol van még érdemi munka? |
| --- | --- | --- |
| Szimulációs mag | A játék és a szerkesztő ugyanazzal a fix időlépéssel, parancssorral és megszakítható munkavégzéssel lépteti a világot. Az alkalmazott parancsok és a mentési pont óraállása visszajátszható. | A különböző térképméretek és a gyorsított szimuláció tényleges sebességét külön kell mérni. |
| Terep és erdő | A talaj, a víz, a havi növekedés, a versengés és a gyérítés egyedileg azonosítható fákkal működik. A tuskó mellett fekvő rönk készlete ugyanahhoz a törzshöz tartozik. | A foglalt csempe lékjébe a felújulási szabály csak az első élő törzzsel egyező fajú magforrást enged. Elegyes állományhoz a felújulást, a fafajonkénti leltárt és az értékelést együtt kell bővíteni. |
| Fuvar és gazdaság | A processzor felveszi a faanyagot, a kihordó a két rakodó között jár, a teherautó a malomba szállít. A készlet, az átadás, a bevétel, az üzemanyag és az útállapot külön mérhető. | Több birtok hosszú távú jövedelmezősége és a különböző fuvarszervezési döntések egyensúlya játékospróbát igényel. A koncepcióképen szereplő kötélpályához külön szállítási mód szükséges. |
| Dioráma és hang | A két ablak közös jelenetmegjelenítőt használ. A kamera, az interpolált géppozíció, a rakodási kontaktusok, a faanyagkészlet és az évszak vezérli a látványt és a térbeli hangot. | A képcsere késését valódi ablakban, azonos útvonalon és részletességgel kell mérni. Külön kiadási próba szükséges a további célgépeken. |
| Szerkesztés és tartalom | A dokumentum hordozza a pályát, a fafajokat, a küldetéseket és a szabályokat. A mentett gazdaság a szerkesztő tesztvilágában is folytatható. | A kidolgozott tölgyes üzemi próba mellett új helyszínekre és gépsorokra is szükség lesz a játszható tartalom bővítéséhez. |

A működés forrásai a [szimulációs időkezelés](../ForesTycoon.Engine/Time/SimulationFrameRunner.cs), az [erdőfelújulás](../ForesTycoon.Ecology/Forest/ForestRegeneration.cs), a [gazdálkodási felmérés](../ForesTycoon.Ecology/Management/ForestManagementSurvey.cs), a [gépek és faanyag](../ForesTycoon.Simulation/World/Cargo), valamint a [közös megjelenítő](../ForesTycoon/Presentation/WorldScenePresenter.cs).

A játékban készült rakodói képen jól különválik a két keréknyom, az erdészeti út, a kihordó és a malom. A kis tölgyes próbatér nyílt részén erős a szabályos csemperács, az út egyenes, a talajmetszet széles, egyenletes sávokat alkot. A koncepciókép íves úthálózatához, változó vastagságú talajrétegeihez és jól kirajzolódó erdőrészleteihez a pályaszerkesztés és a terep anyagmegjelenítése külön következő művészeti feladat. [A tényleges fuvar képkockája](../artifacts/engine-assessment/game-cycle/08-truck.png)

## A motor felelősségi határai

```mermaid
flowchart LR
    G[Játékos parancsa] --> S[Szimulációs világ]
    E[Szerkesztő tesztvilága] --> S
    K[Fix óra és munkaütemező] --> S
    S <--> F[Erdő, víz és egyedi fák]
    S <--> L[Gépek, útvonalak, készlet és pénz]
    S --> P[Közzétett világállapot]
    P --> V[Közös jelenetmegjelenítő]
    V --> R[Dioráma és animáció]
    V --> A[Térbeli hang]
    S --> M[Mentési pont és parancsnapló]
    M --> C[Elkülönített visszatöltés]
    C -->|Átadás lépéshatáron| S
```

A játékos és a szerkesztő saját világpéldányt futtat. A szimuláció dönti el, mikor kerül egy rönk a markolóból a rakományra, mikor nő a sarang és mikor jár érte bevétel. A megjelenítő az utolsó közzétett állapotból veszi a rakományt és a kontaktuseseményt, a kamerához tartozó helyzetből számolja a látványt és a hang helyét. Egy új szállítási módot ezért először készletforrással, célponttal, munkafázisokkal és menthető állapottal kell bekötni. Az animáció és a hang utána köthető ugyanezekhez az eseményekhez.

## Megvalósított motorfejlesztés

A visszatöltés a pályacsere meglévő életciklusát használja. A régi világ befejezi az aktív szimulációs lépést. Egy háttérfeladat egyszer olvassa be a fájlt, ellenőrzi a verziót, majd külön világban helyreállítja a mentési pontot és visszajátssza a napló hátralévő részét. Grafikus futáskor az ablak saját szálán, több képkockára osztva készülnek el az új erőforrások. A motor ezután egy művelettel átadja a térképet, a gépeket, a készleteket és a megjelenítést, majd felszabadítja a régi világot. Megszakítás és sérült fájl esetén az addigi birtok folytatható. [Betöltési életciklus](../ForesTycoon.Simulation/World/Persistence/SimulationWorld.LoadWork.cs)

A játékban a **Ctrl+L** a gyorsmentéshez tér vissza. Az előkészítés alatt az **Esc** megszakítja a betöltést. Egy adott mentéssel mindkét alkalmazás elindítható a `--world mentés.json` kapcsolóval. A szerkesztő **Jelenet… → Játékmentés a tesztvilágban → Mentett birtok megnyitása** útvonalán a nyitott dokumentum mellé tölthető be a vizsgált gazdaság. Gyorsbetöltés után a játék megtartja a mentett szabályokat. Egy későbbi szerkesztői közzétételt a szokásos verzióellenőrzés és parancssor alkalmaz. A szerkesztő első képernyője korábban újragenerálhatta a mentés pályáját az induló jelenetből. Most a mentésben rögzített állapotot mutatja.

## Üzemi ellenőrzés

A szállított Tölgyes-fuvar pályát 480 darab, egyenként 1/30 másodperces lépéssel futtattuk. A mentéskor a processzoron 0,39644 m³, az erdei sarangon 6,00000 m³ faanyag volt. A játék és a szerkesztő ugyanazt a fájlt nyitotta meg, majd saját ablakában ismét betöltötte. A játék összevetette az óraállást és a megjelenített térkép azonosságát. A szerkesztő összevetette a visszaállított állapot ujjlenyomatait, majd a szüneteltetés és a folytatás után ellenőrizte a futó gép hangját és az élő dioráma képét.

A teljes Release-fordítás 0 hibával és 0 figyelmeztetéssel zárult. A végleges regressziós készlet mind a 2077 tesztje sikerült. [Fordítás](../artifacts/engine-assessment/build.log) · [Tesztnapló](../artifacts/engine-assessment/tests-final.log)

A motor regressziós próbája egy részben felvett törzsnél mentette el a processzort egy végrehajtásra váró paranccsal. Betöltés után végrehajtotta a parancsot, majd további 60 lépéssel később összehasonlította a két teljes mentési pontot. Külön próba ellenőrzi a megszakítás, a hibás fájl és a közvetlenül utána indított sikeres újratöltés sorrendjét. A natív OpenGL-próba egy régebbi mentési pontból pontosan 31 lépést játszott újra. [Motorpróbák](../ForesTycoon.Tests/SavedWorldTransitionTests.cs) · [Natív visszajátszás](../ForesTycoon.Desktop/Diagnostics/WorldCheckpointSmokeTest.cs)

A natív játék és a natív szerkesztő a teljes tölgyes fuvar kilenc megfigyelt fázisát ugyanazon a szimulációs lépésen, azonos készletekkel mutatta. A rakott teherautó mintája a 2518. lépésnél 1,25664 m³ rakományt jelzett. Az utolsó átadás a 3235. lépésben történt. A malom addigi átvétele 8,24121 m³ volt, ebből 7,61289 m³ már feldolgozásra került és 0,62832 m³ a malmi készletben maradt. A vizuális próba minden közzétett lépést megvizsgál, így a két ablak eltérő rajzolási sebessége mellett is megfigyelheti a rövid átadásokat. [Játék](../artifacts/engine-assessment/game-cycle.log) · [Szerkesztő](../artifacts/engine-assessment/editor-cycle.log)

Egy külön 16 × 16 csempés, 83-as kezdőértékű birtok hat hónapig futott. Mind a hat hónaphatáron pontosan egyezett az egyben léptetett, a különböző munkakeretekkel szeletelt és a mentésből visszatöltött világ. A 13 500. lépésnél 455 élő fa és 86,04418 m³ leszállított faanyag szerepelt az állapotban. [A hathavi mérés](../artifacts/engine-assessment/six-months/months.jsonl)

## Kettős-gerinc pásztázása

Apple M5, 2560 × 1440 képpont, a játék saját GPU-ütemezése, rögzített közepes erdőrészletesség és 1× játéksebesség. Három külön ablakindítás mindegyikében 930 képkocka készült. Az első 30 képkockát futásonként kihagytuk. A korábbi útvonalhoz képkockánként egyezett a kamera helye, dőlése, forgása, nagyítása, a látható terepdarabok és az egyes részletességi szinteken kész erdődarabok száma.

| Mérőszám | P95 | Maximum | 16,67 ms fölött |
| --- | ---: | ---: | ---: |
| Két befejezett képcsere közötti idő | 13,26 ms | 15,97 ms | 0 / 2700 |
| A motoron belül mért képkockaidő | 13,19 ms | 15,42 ms | 0 / 2700 |

A végleges build három futásának képcsereközi maximuma 15,04, 15,97 és 15,44 ms volt. Az első ellenőrző sorozat további 2700 képkockáján a képcsereközi P95 12,40 ms, a maximum 16,34 ms volt. [Végleges mérés](../artifacts/engine-assessment/final-pan-summary.json) A három referenciaállásban a diorámás és az utófeldolgozás nélküli kép is bájtra egyezett a korábbi hat PNG-vel. Az egyenletes pásztázásra kapott eredmény erre a konfigurációra és útvonalra érvényes. A játék egy mentés visszatöltésekor Apple OpenGL textúrapuffer-figyelmeztetést naplózott. Ugyanez a korábbi renderpróbák naplójában is szerepel. A képegyezés vizsgálata a Kettős-gerinc útvonalára vonatkozik.

## Megismételhető próbák

Az első két parancs ugyanazt a tölgyes játékmentést várja. A szerkesztő hangpróbájához működő gép és hangkimenet szükséges. Az utolsó két parancs saját kezdőállapotból követi a gyérítést, a daruzást, a két sarangot, a teherautót és a malmot.

```sh
dotnet ForesTycoon/bin/Release/net8.0/ForesTycoon.dll --world artifacts/engine-assessment/fuvar-480.save.json --smoke-test
dotnet ForesTycoon.Editor/bin/Release/net8.0/ForesTycoon.Editor.dll --world-smoke-test artifacts/engine-assessment/fuvar-480.save.json
dotnet ForesTycoon/bin/Release/net8.0/ForesTycoon.dll --verify-oak-cycle artifacts/engine-assessment/game-cycle
dotnet ForesTycoon.Editor/bin/Release/net8.0/ForesTycoon.Editor.dll --verify-oak-cycle artifacts/engine-assessment/editor-cycle
```

## Vonalrajzolás és a grafikus eszköz állapota

A tereprács, az ültetvény sorai és határa, a gyérítési terület szegélye, valamint az útépítés és az épületelhelyezés előnézete ugyanazt az OpenGL-vonalrajzolót használja a játékban és a szerkesztőben. A motor a CadStroke szakaszkibontását és képpont-lefedettségi függvényét ágyazza be. A vonalvégek a világban maradnak, a kamera közeli vágósíkjánál a shader metszi a szakaszt, majd a képernyőn ad neki szélességet. Az útburkolat és a közelítőnyom szélességét továbbra is a világgeometria határozza meg. [CadStroke-forrás](../ThirdParty/CadStroke/README.md) · [GPU-illesztés](../ForesTycoon.Rendering/OpenGl/OpenGlScreenLineProgram.cs)

| Szerep | Szélesség |
| --- | --- |
| Tereprács | 1,6 fizikai képpont, vizsgáló nézetben 1 képpont |
| Ültetvény és kitermelési terület határa | 1 logikai pont |
| Aktív eszköz körvonala | 1,5 logikai pont, 2× kijelzőn 3 képpont |

A natív képpontpróba vízszintes mintasoron összegezte a függőleges és 45 fokos vonalak fedettségét. A 0,5–3 pontos próbaszélességek hibája mindkét kijelzőskálán 0,005 képpont alatt maradt. A tereprács mért értéke 0,5×, 1× és 4× kameranagyítás mellett is 1,60 képpont. Az út és az erdészeti beavatkozás törlési előnézetén a próba külön visszaolvasta a piros körvonalat. Mindkét előnézet egyetlen rajzolási hívással küldi be a kijelölt csempék körvonalait. [Vonalvastagságok](../ForesTycoon/Rendering/Scene/DioramaScale.cs) · [Natív próba](../ForesTycoon/Diagnostics/ForestRenderSmokeTest.cs) · [Mérés](../artifacts/technical-review/strokes.log)

A gyorsbetöltéskor jelentkező figyelmeztetést friss OpenGL-kontextusban az első egyszerű geometria rajzolása is kiváltotta. A statikus geometria aktív erdőmintavételezőjéről hiányzott a textúrapuffer. Most minden kontextus saját tartalékpuffert ad a statikus rajzolásokhoz. Az egyedi fák feltöltése, ürítése és törlése ugyanannál a kötéskezelőnél frissíti a GPU állapotát. A kép nélküli glTF-anyagokhoz a modellrajzoló egypixeles fehér textúrát ad. A lomb tavaszi színtábláját az aktuális erdő fajkönyve adja minden rajzoláskor. [Textúrakötés](../ForesTycoon.Rendering/OpenGl/OpenGlForestStateBinding.cs) · [Két natív kontextus próbája](../artifacts/technical-review/contexts-after.log)

A 480. ticknél mentett tölgyes mindkét natív ablakban megnyílt. A szerkesztő 8× sebességen is folytatta a munkaciklust, a szünet utáni hangpróbában egy működő géphez egy OpenAL-hangforrás tartozott. Az ültetvény próbája a világ saját havi növekedési és mortalitási szabályaival ellenőrzi a tartós jelölést és a terepmódosítást. [Játék](../artifacts/technical-review/load-after.log) · [Szerkesztő](../artifacts/technical-review/editor.log) · [Ültetvény](../artifacts/technical-review/plantations.log)

### Pásztázás a CadStroke beépítése után

Az első három futásban a képcsereközi P95 13,26 ms volt. A leglassabb képkockánál a 16,92 ms-ból 3,22 ms telt el a rajzolás beküldéséig, 13,66 ms a képcsere hívásában és 0,05 ms a következő képkocka indítása előtt. A motor ezen a képkockán nulla szemétgyűjtési szünetet mért. [Első mérés](../artifacts/technical-review/first-pass/comparison.json)

A teljes felbontású kontaktárnyék kétoldali szűrője most összehasonlítja a 25 minta takarási értékét. Azonos érték esetén közvetlenül azt adja vissza. Eltérő értékeknél mind a 25 mintát a mélység és a térbeli távolság alapján súlyozza. A végleges mérés ugyanazt a háromszor 930 képkockás útvonalat, bemelegítést, kameraállást, játéksebességet és erdőrészletességet használta, mint a korábbi referencia. [Szűrő](../ForesTycoon.Rendering/OpenGl/OpenGlPostProcess.cs) · [Mérési összesítő](../artifacts/technical-review/comparison.json)

| Végleges mérés, Apple M5, 2560 × 1440 | P95 | Maximum | 16,67 ms fölött |
| --- | ---: | ---: | ---: |
| Két képcsere közötti idő | 12,79 ms | 16,08 ms | 0 / 2700 |
| Motoron belüli képkockaidő | 12,76 ms | 16,06 ms | 0 / 2700 |

A három önálló futás képcsereközi maximuma 14,03, 14,31 és 16,08 ms volt. A leglassabb minta 4,32 ms beküldést és 11,74 ms képcserét tartalmazott. Az előző motorhoz viszonyítva a vonalak élsimítása láthatóan megváltozott. A három diorámaképen az átlagos abszolút eltérés színcsatornánként 0,051–0,061 volt a 0–255 skálán. A kamera és a látható erdődarabok részletességi szintje a teljes útvonalon egyezett. [Középső referenciaállás](../artifacts/technical-review/images/diorama-23.png)

## Nagyerdő működő fuvarral

A nagyterhelésű referencia 96 × 96 csempés birtok, 19 091 élő fával. A közepén egy gyérített tölgyes, erdei sarang, közelítőnyom, út menti rakodó és fűrészmalom működik. Az export a játék szimulációjával az első rakott teherautóig léptet, majd elmenti a 2690. tick állapotát. A referencia így ugyanonnan újrafuttatható.

```sh
mkdir -p artifacts/large-haul-pan
dotnet build ForesTycoon.sln -c Release
dotnet ForesTycoon/bin/Release/net8.0/ForesTycoon.dll --export-large-haul artifacts/large-haul-pan/estate.project.json
dotnet ForesTycoon/bin/Release/net8.0/ForesTycoon.dll --scene-project artifacts/large-haul-pan/estate.project.json --forest-detail medium --profile-speed 2 --profile-haul-pan --profile-pipelined --profile-frame-count 930 --profile-frames artifacts/large-haul-pan/replay.json
```

A kamera a kitermelési terület körül 360 képkockánként záródó nyolcast jár be. A kamera és a szimuláció időforrása rögzített. A képcsereközi időt a natív ablak képcseréinek tényleges befejezése között méri a motor. A fázisok költsége külön menetben, a `--profile-cpu-passes` kapcsolóval látható. A memóriaadatok az adott fázisban a rajzolószál által összesen lefoglalt bájtokat jelentik.

Az első bejáráskor a megjelenítő a következő erdődarab törzsét, lombját és talajtakaróját építi fel. A korábbi motor hat összefüggő munkatömböt növelt, másolt és szabadított fel. Egy műszerezett menet 67. képkockáján a 31,12 ms-os beküldés közben 21,36 ms szemétgyűjtési szünetet jelzett a .NET. Az új megjelenítő a csúcsokat újrahasználható, 8192 elemű lapokban tárolja. A fa eredete, növekedési üteme és azonosítója csúcstartományonként kap helyet, és csak az aktuális GPU-feltöltéshez bomlik ki. Az ágmodellező minden keresztmetszetet egyszer állít elő, majd az előzővel összekötve képezi az eredeti háromszögeket.

A megjelenítő betöltéskor először a ténylegesen látható területet készíti el. A szomszédos erdődarabok közül a kamera széléhez legközelebb esőket veszi előre, legfeljebb fél nézetnyi távolságban. A már elkészült modellek fánkénti méretéből és a szabad gyorsítótárból becsüli meg, melyik fér el. Ha játék közben a kamera fél másodpercre megáll, a motor ugyanígy előkészítheti a következő pásztázás környezetét. A látható terület és a kitermelés okozta változás elsőbbséget élvez. [Előtöltés](../ForesTycoon/Terrain/Forest/Terrain.ForestPrefetch.cs)

Az előtöltés utáni első ellenőrzésben a 856. képkocka két képcseréje között 16,90 ms telt el. Ebből 3,82 ms a nagy projektfájl tartalmi ellenőrzésére ment el a rajzolás kezdete előtt. Az élő szerkesztőkapcsolat most háttérszálon olvassa és ellenőrzi a már ismert fájlt. A játék szálán maradt a módosult projekt validálása és a szimulációs parancs átadása. Azonos időbélyeggel és fájlhosszal érkező módosításra külön teszt készült. [Projektkapcsolat](../ForesTycoon/World/RuleProjectLink.cs) · [Regressziós próba](../ForesTycoon.Tests/RuleProjectTests.cs)

Hat natív referenciakép bájtra egyezett a korábbi motor kimenetével. A próba a nagy térkép három rögzített nézetét mintavételezte a dioráma be- és kikapcsolása mellett. A GPU-visszaolvasás külön ellenőrizte a több lapra eső csúcspontokat, a növekedés megjelenítését és a még hiányos feltöltés láthatóságát. [Diorámakép](../artifacts/large-haul-pan/images-published/diorama-23.png) · [GPU-próba](../artifacts/large-haul-pan/geometry.log)

### Visszamérés

Apple M5, 2560 × 1440, rögzített közepes erdőrészletesség és 2× játéksebesség mellett a kiinduló és a végleges motor felváltva négy-négy önálló menetben futott. Menetenként az első 30 képkocka után mind a 900 mintát beszámítottuk. A táblázat a változatonként összevont 3600 mintából adja a P95-öt. A maximum mind a négy menet legnagyobb értéke. Az időzítés közben ki volt kapcsolva a fázisonkénti profilozás és a GPU kényszerített bevárása. [Összesítő és futásonkénti adatok](../artifacts/large-haul-pan/comparison.json)

| Mutató | Kiinduló motor | Végleges motor |
| --- | ---: | ---: |
| Két képcsere között, P95 | 16,28 ms | 14,28 ms |
| Két képcsere között, maximum | 39,83 ms | 16,71 ms |
| Két képcsere között 16,67 ms fölött | 131 / 3600 | 1 / 3600 |
| Motoron belüli képkockaidő, P95 / maximum | 15,75 / 39,78 ms | 14,25 / 16,65 ms |
| A kért részletességen kész látható erdődarabok aránya | 90,68% | 100% |
| Teljes folyamatidő, medián, betöltéssel és kilépéssel | 21,31 s | 22,53 s |

A külön műszerezett bejárásban az erdőkarbantartás rajzolószálon mért memóriafoglalása 2114,48 MiB-ról 9,37 MiB-ra esett. Csak a puffer- és ágmodell-javításokkal, a szomszédos terület előkészítése előtt ugyanez 76,52 MiB volt. Az előtöltés költsége a teljes folyamatidőben szerepel. A végleges menetben az élő projekt ellenőrzésének legnagyobb rajzolószál-költsége 0,54 ms volt a korábbi 5,82 ms után. [Fázisonkénti kiinduló mérés](../artifacts/large-haul-pan/before-alloc.json) · [Pufferjavítás előtöltés nélkül](../artifacts/large-haul-pan/pages-only-comparison.json) · [Végleges fázismérés](../artifacts/large-haul-pan/release-alloc.json)

A kiinduló motor abszolút maximuma az első menet 633. képkockáján volt. A 39,83 ms-ból 37,48 ms telt el a beküldésben, a szemétgyűjtési szünet 0,42 ms volt. Ennek az egyedi kiugrásnak a rajzolási fázisát a műszerezés nélküli napló nyitva hagyja. [Kiinduló képkockanapló](../artifacts/large-haul-pan/release-before-1.json)

A végleges motor egyetlen kerettúllépése a második menet 67. képkockája volt. A képcsereközi 16,706 ms-ból 0,060 ms jutott a képkocka kezdete előtti időre, 8,182 ms a beküldésre és 8,463 ms a képcserehívásra. A .NET ezen a képkockán 2,487 ms szemétgyűjtési szünetet jelzett. [Képkockanapló](../artifacts/large-haul-pan/release-after-2.json)

A kamera helyzete, szöge, nagyítása és látható erdődarabjai mind a 930 képkockán egyeztek a nyolc menetben. A szeletelt szimuláció egy adott képkockán legfeljebb három tickkel tért el a referenciamenettől. Mindegyik elérte a 2922. ticket és ugyanazt a gép- és fuvarállapotot. A mért szakaszon a teherautó 191,40 métert tett meg, a malom két lerakással összesen 0,9033 m³ tölgyet vett át. [Tesztbirtok](../artifacts/large-haul-pan/estate.project.json)

## Következő elfogadási feltételek

1. **Képcsere.** A 96 × 96-os aktív birtokon a következő szigorú cél mind a 3600 képcsereköz teljesítése 16,67 ms-on belül. A jelenlegi mérésben egy túllépés maradt.
2. **Elegyes erdő üzemi mérlege.** Egy csempe két fafaján a gyérítés, a földi készlet, a sarang és a malmi elszámolás fajonként is adja vissza a kivágott mennyiséget és értéket a mentés utáni folytatásban.
3. **Kiadási próba.** Ugyanaz a mentett munkaciklus fusson végig a választott Windows- és Linux-célgépen is. A nagy térképen mért képkockaidőt, a memória csúcsát és a több év utáni gazdasági eredményt külön kell rögzíteni.
