# Erdőrészlet és gazdálkodási ciklus

A részlet fogalma, játékhurka és terepi jelei: [Erdőrészlet: fogalom, játékhurok és terepi megjelenés](erdoreszlet-jatekhurok-terv.hu.md)

A játékos a térképen körüljárja a részletet, majd kiválasztja a fafajt és a munkát. A határ az első telepítés előtt és a véghasználat után is azonos marad. Már álló természetes erdő köré is húzható. Az azonosító és a hozzá tartozó határszín a teljes gazdálkodási ciklust végigkíséri.

## Terület és felelősség

A pályaprojekt határpontokat tárol. A szimuláció ezekből számítja ki az érintett csempéket. A konkáv részlet, az önmetszés és a szomszéd részlettel való átfedés kezelése közös a szerkesztőben és a játékban. Egy csempének egy gazdálkodási egysége lehet. A területhatár földhasználati döntés. A telepítés eredményét csempénként a termőhely, a meglévő növényzet és a projekt szabályai döntik el.

## Egy tölgyes fordulója

1. **Telepítés.** A játékos bezárja a határt és tölgyet választ. Az alkalmas, szabad területen térbeli helyhez kötött, azonosítható csemeték létesülnek. A projekt ültetési naptára és alkalmassági szabálya érvényes.
2. **Fiatalos és ápolás.** A megmaradó csemetékből sűrű fiatalos fejlődhet. Az árnyalás, a víz, a növőtér és a fajprofil befolyásolja az egyedek növekedését. Az ápolási parancs a részlet jogosult telepítésein hat, az adott évi korábbi ápolást is figyelembe véve.
3. **Differenciálódás és gyérítés.** A verseny és a mortalitás alakítja a természetes ritkulást. Gyérítéskor a játékos körlapösszegre ad erélyt. A szimuláció a megfelelő törzseket egyedi azonosítóval jelöli ki. A megmaradó fák a felszabaduló növőteret a következő növekedési lépésekben használják.
4. **Idős állomány.** A korosztályok az élő fák tényleges korából és fajából adódnak. Az elegyes vagy többkorú részlet egyszerre tartalmazhat csemetét, érett fát és idős egyedet.
5. **Véghasználat és felújítás.** A megbízás a részletre vonatkozik. A gép elérhető bejáraton lép a munkaterületre, megközelíti a törzset, majd a hozzá tartozó faanyagot a saranghoz viszi. A forwarder és a teherautó továbbra is rakodóhelyek között dolgozik. A terület újra beültethető, amint a helyi feltételek megengedik.

## Átvételi próbák

Konkáv részleten ellenőrizni kell a külső csempék érintetlenségét, az egyszer kiadott ápolást, a gyérítés hatókörét, a színes határ fennmaradását és a mentés visszatöltését. Az útépítés és a tereprendezés megváltoztathatja a helyi termőhelyet és a gépek hozzáférését. A részlet ettől még nyilvántartásban marad.

## Kezelés a játékban és a szerkesztőben

A játékban az **M → Állomány**, a szerkesztőben a **Térkép → Erdő → Erdőrészletek kezelése** alatt válaszd az **Új részlethatár** parancsot. Kattints sorban a határpontokra, majd válaszd a **Határ bezárása** gombot. Egy belső csempére kattintva megjelenik a hektár, a hektáronkénti egyedszám és a hat korosztály létszáma. A diorámában a színes vonal a kezelt csempék külső szélén halad, követi a talaj háromszögeit, tereprendezés után is. A telepítési sorok jelölése a fiatalos korba lépve eltűnik, a részlethatár megmarad.

Válassz fafajt, majd add ki a munkát. A gyérítési erély a kijelöléskori körlapösszeg százaléka. A véghasználati megbízás szintén rögzíti a kijelöléskor vágható törzsek azonosítóját, így a később betelepülő újulat megmarad. Elég egy járható bejárat, egy sarang és a hozzá vezető szállítási kapcsolat. A rakodóhoz rendelt processzor a részlet járható talaján a vágás helyére hajt. A kihordó közelítőnyomon, a közúti teherautó az úthálózaton dolgozik.

## Az önritkulás megadása

Az alap-szabályprojekt **forest.mortality** szabályában a **Sűrű telepítés önritkulása a faj fejlődésével** görbe szabályozza a telepített korosztály fennmaradó hányadát. A vízszintes tengely a fa kora osztva a faj érettségi korával. A 0,25 / 0,75 / 1,5 / 3 pontokhoz 100 / 65 / 35 / 20 százalék tartozik. A sorrendet csempénként az átmérő és a magasság adja. A természetes újulat külön él tovább. A kipusztult egyed holtfaként jelenik meg. Az értékek szerkeszthető játékszabályok.

A 12 csempés, azonos magú tölgyesben 432 csemete indult. Az első ápolási időszakban mind a 12 csempe ápolást kapott. A 15. évre 396, a 35. évre 264, a 70. évre 144, a 209. évre 84 fa maradt az eredeti telepítésből. A kontrollban kizárólag az önritkulás fenti összetevője volt kikapcsolva. Ott mind a 432 tölgy elérte a 209. évet. A próbahely átlagos alkalmassága 0,34 volt. Az alapgörbével az idős fák átlagos magassága 7,27 m, átlagos átmérője 8,45 cm lett. A számok ennek a szimulált termőhelynek a viselkedését írják le.

A páros próba Release fordítás után futtatható. A **--snapshots** kapcsoló a csemetés, a fiatalos és az idős állományról betölthető világmentést készít a táblázat mellé.

```sh
dotnet ForesTycoon.Diagnostics/bin/Release/net8.0/ForesTycoon.Diagnostics.dll --verify-compartment-rotation artifacts/compartments/oak-rotation.csv --snapshots
dotnet ForesTycoon.Diagnostics/bin/Release/net8.0/ForesTycoon.Diagnostics.dll --verify-compartment-rotation artifacts/compartments/oak-control.csv --control
```

## Jobb termőhelyű tölgyes és gyérítési kontroll

A páros próba azonos maggal (42), a korábbi négyes helyett kettes terepszinten fut. A tölgy mért termőhelyi alkalmassága így 0,3402-ről 0,9817-re emelkedik. Mindkét kezelésben működik a természetes önritkulás. A 45., 80. és 115. évben a kezelt részlet a körlapösszeg 35 százalékára kap gyérítési megbízást. A próba a normál kijelölés egyedi faazonosítóit használja, és a kitermelést gyorsítva, a gépmenetek kihagyásával végzi. A projekt növekedési, versengési és mortalitási szabályai mindkét futásban azonosak.

Az eredeti telepítésből a 209. évben 43 tölgy maradt a gyérített és 50 a kontrollrészletben. Átlagos koronaátmérőjük 11,11 és 10,74 méter. Az összes élő egyedre, az újulattal együtt számított átlag 9,11 és 8,15 méter. A CSV külön oszlopban tartalmazza mindkét átlagot. A két futás mentéseit külön könyvtárban kell tartani.

```sh
dotnet ForesTycoon.Diagnostics/bin/Release/net8.0/ForesTycoon.Diagnostics.dll --verify-compartment-rotation artifacts/productive-oak/thinned/growth.csv --fertile-thinned
dotnet ForesTycoon.Diagnostics/bin/Release/net8.0/ForesTycoon.Diagnostics.dll --verify-compartment-rotation artifacts/productive-oak/control/growth.csv --fertile-control
```

## Vadkár a fiatal állományban

A részlet adatlapján a **Vadkár** sor mutatja, hány ma is élő fa szenvedett vezérhajtásrágást, és összesen hány méter hajtás veszett el rajtuk. Az egyes fák megőrzik a korábbi veszteségüket akkor is, amikor már kinőttek a rágási magasságból. A kivágott és elpusztult fák kikerülnek az élő állomány összesítéséből.

A szabályszerkesztő **Vadkár · vezérhajtás rágása** szabálya havonta a fa saját csempéjét vizsgálja. Az alapbeállítás szerint a helyi gímszarvaslétszám és a megmaradt legelési nyom közül az erősebb terhelés érvényesül. A vezérhajtás 2 méteres famagasság alatt érhető el. A maximális veszteség 0,6 m/erdőév, és legalább 15 cm élő törzs megmarad. Ezek a küszöbök és a terhelés súlya a projektben módosíthatók. A visszarágott fa a következő időszakban a ténylegesen megmaradt magasságból növekszik tovább.

Az ötéves bemutatóbirtok 16 × 16 csempés térképen, tölgyes erdőszegély mellett nevel 12 csempényi telepítést. A mentés elkészítése és megnyitása Release fordítás után:

```sh
dotnet ForesTycoon.Diagnostics/bin/Release/net8.0/ForesTycoon.Diagnostics.dll --verify-wildlife-browsing artifacts/wildlife-browsing/tolgyes-vadkar.world.json
dotnet ForesTycoon/bin/Release/net8.0/ForesTycoon.dll --world artifacts/wildlife-browsing/tolgyes-vadkar.world.json
dotnet ForesTycoon.Editor/bin/Release/net8.0/ForesTycoon.Editor.dll --world artifacts/wildlife-browsing/tolgyes-vadkar.world.json
```

### Vadkerítés

A játék és a szerkesztő részletadatlapján a **Vadkerítés építése** gomb a teljes határ hosszát és az építési árat mutatja. A hossz a terepfelszínen futó kerítésszakaszokból adódik. Az összeg egyszer terheli az építési kiadásokat. A kerítés már telepítés előtt is megépíthető.

A szabályszerkesztőben a **Vadkerítés építési egységára** gráf eFt/m-ben adja meg az árat. A **Vadkerítés visszatartó hatása** 0 és 1 közötti arány. Minden állat és kerítés párosához állandó küszöb tartozik, így részleges védelemnél az állatok egy része átjuthat. Ép kerítés és teljes visszatartó hatás mellett a huzal mindkét irányban lezárja a részlethatárt. A bent lévő vad is a sérült határszakaszokon tud távozni. A már elszenvedett hajtásveszteséget a fák továbbra is őrzik.

Az ötéves összehasonlítás mindkét futásában azonos a terep, az induló 432 tölgy, a szomszédos erdőszegély és a szimuláció 18 000 lépése. A kezelt részletre az első lépés előtt kerül fel a kerítés.

```sh
dotnet ForesTycoon.Diagnostics/bin/Release/net8.0/ForesTycoon.Diagnostics.dll --verify-wildlife-browsing artifacts/fence/open.world.json
dotnet ForesTycoon.Diagnostics/bin/Release/net8.0/ForesTycoon.Diagnostics.dll --verify-wildlife-browsing artifacts/fence/fenced.world.json --fenced
```

### Kerítéskarbantartás

A részlet adatlapján látható a kerítés állapota és a teljes javítás aktuális ára. A javítás kézzel kérhető vagy a **Negyedéves kerítéskarbantartás** beállítással minden erdészeti negyedév végére ütemezhető. Az automatikus javításhoz is szükséges a gazdasági szabály szerinti fedezet. A mentés megőrzi a kopást és az ütemezést. A korábbi mentések kerítései ép állapotban indulnak.

A **Vadkerítés éves állapotvesztése** alapértéke 0,20. A károsodás előrehaladtával egyes határcsempéken leszakad a huzal. A vad ezeken a réseken át léphet be. A javítás az összes rést lezárja. A **Vadkerítés javítási egységára** alapértéke 1 eFt/m. A fizetendő összeg a terepen mért teljes hossz, a károsodási hányad és az egységár szorzata.

Azonos 432 fás tölgyesen, 215,09 m kerítéssel, öt szimulált év alatt javítás nélkül 190 élő fán összesen 6,40 m hajtásveszteség keletkezett. A negyedéves ütemezés 20 javítást végzett 215,09 eFt összköltséggel, a mért rágáskár nulla volt.

```sh
dotnet ForesTycoon.Diagnostics/bin/Release/net8.0/ForesTycoon.Diagnostics.dll --verify-wildlife-browsing artifacts/fence-maintenance/fenced.world.json --fenced
dotnet ForesTycoon.Diagnostics/bin/Release/net8.0/ForesTycoon.Diagnostics.dll --verify-wildlife-browsing artifacts/fence-maintenance/maintained.world.json --maintained
```

Az áthaladás képi ellenőrzéséhez a Diagnostics program a `--verify-fence-passage MENTÉS open|closed KÉP.png` kapcsolót fogadja. Az ötéves tölgyes sérült mentésén az `open`, a karbantartotton a `closed` az elvárt eredmény. A próba a 137-es csempe felől, két oszlop között indít egy próbaszarvast a 136-os csempére a szokásos mozgási algoritmussal. A világ szünetel, a próbaállat kívül marad a mentett állományon. A játékablak az átkelési pontra állított kamerával készíti el a felvételt.

A kétirányú kerítés szabad mozgásos próbája a Diagnostics programban futtatható. A `--observe-fence-exit MENTÉS prepare KÖNYVTÁR` az ötéves karbantartott tölgyesből indul, kikapcsolja az ütemezett javítást, és az első természetes belépéskor elmenti az állapotot `inside.world.json` néven. Az `open` és a `repair` futás ennek a mentésnek a betöltésével indul. A másodikban az erdőrészlet azonnali javítási parancsot kap. Az állat mindkét esetben maga választ célt. A próba két szimulált évig követi ugyanazt az egyedet. Az `exit.json` napló a tényleges helyzetből mért csempeváltásokat és határátlépéskor a határszakasz nyitottságát rögzíti.
