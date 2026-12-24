# Játszható demó: főmenü, bevezetés, mentés, tét és kiadási csomag

2026-12-24 · második kör a kiadás felé; az első kör (az [egységes motor](2026-12-24-egyseges-motor-design.md)) a `main` ágon van.

## Szándék

A szimuláció kész és mély, de aki először indítja el a játékot, egy üres nyitópályára érkezik üzem és gépek nélkül, nem tudja, mit tegyen, nincs mit veszítenie, és egyetlen mentési helye van. Letöltve ráadásul zene és eseményhang nélkül szól. A cél egy letölthető, kicsomagolva futó Windows-demó, amelyben egy új játékos a főmenüből a legjobb kezdőpályára jut, lépésről lépésre végigvisz egy erdőévet, a haladása megmarad, és az év végén eredményt lát.

## Célok

### 1. Főmenü

- Indításkor (ha nincs `--scene-project`, `--world` vagy diagnosztikai kapcsoló) a nyitópálya a háttér, a szimuláció áll, és középen a főmenü látszik: **Folytatás** (csak ha van mentés; a legfrissebbet tölti), **Új játék**, **Betöltés**, **Beállítások**, **Névjegy**, **Kilépés**. A sarokban a verziószám.
- **Új játék:** pályalista, pályánként név, két-három soros leírás, és hogy mivel indul (üzem, gépek, részletek, cél). Az első és kiemelt az *Erdőév – a hegyaljai birtok* („ajánlott kezdéshez"). Utána a két tölgyes pálya, a Kettős-gerinc, végül a szabad játék (a mostani nyitópálya és a véletlen térképek a mostani méret- és erdőtípus-választással).
- Játék közben az **Esc** (ha nincs lezárandó eszköz vagy ablak) ugyanezt a menüt nyitja szünetmenüként, **Vissza a játékba** és **Mentés** sorral kiegészítve. A bal felső sarokmenü pálya- és mentéssorai ide költöznek; ott egy **Menü** sor marad.
- **Beállítások:** a meglévő hang- és grafikai beállítások egy helyen (hangerők, némítás, famodell-mód, részletesség). Új beállítás nem készül, a meglévő vezérlők kerülnek ide; a régi helyükön is megmaradnak.
- **Névjegy:** verzió, készítő, a harmadik felek felsorolása és licencei (lásd 5. cél).

### 2. Bevezetés az Erdőév pályán

- Egy **Első lépések** kártya a képernyő szélén, hat lépéssel, mindig az aktuális lépés kiemelve, rövid mondattal és **Mutasd** gombbal, amely a helyszínre viszi a kamerát, illetve megnyitja a megfelelő eszközt:
  1. Kösd be az elzárt részletet közelítőnyommal.
  2. Telepíts a Malomréti tisztáson.
  3. Nézd át és hagyd jóvá a gyérítést a Hegyalji tölgyesben.
  4. Indíts faanyagfuvart (kisvasúttal vagy teherautóval).
  5. Várd meg az első köbméter átvételét az üzemben (itt a kártya megmutatja az időgyorsítást).
  6. Mentsd el a játékot.
- A lépések teljesülését a játék a világ állapotából olvassa ki (útbekötés, beültetett terület, jóváhagyott gyérítés, kiadott fuvar, átvett mennyiség, mentés megtörtént); a szimuláció szabályai nem változnak.
- A kártya bezárható, a szünetmenüből újra megnyitható, és a hat lépés után egy záró mondattal az **Erdőnapló → Éves célok** felé irányít. Más pályán nem jelenik meg.
- A kártya állapota a mentéssel együtt megmarad.

### 3. Mentés

- **Három névvel ellátható mentési hely** és a meglévő gyorsmentés. A **Betöltés** lista soronként mutatja: pálya neve, erdőév és hónap, egyenleg, a mentés valós ideje.
- **Automatikus mentés** minden erdőhónap elején külön fájlba; a Beállításokban kikapcsolható. A **Folytatás** a legfrissebb fájlt tölti, bármelyik fajtából.
- **Figyelmeztetés nem mentett állásnál:** kilépés, új játék és betöltés előtt, ha a legutóbbi mentés óta telt a szimuláció: **Mentés és folytatás / Folytatás mentés nélkül / Mégse**.
- A mentés formátuma nem változik; új adat csak elhagyható mezőként kerülhet bele. A lista adatai a mentésfájlból vagy mellé írt kis leírófájlból jönnek.

### 4. Tét: éves értékelő, csőd, teljesítés

- **Éves értékelő** minden márciusi évzáráskor (az Erdőnapló éves számlálóinak fordulóján): leszállított faanyag, bevétel, kiadás, egyenleg, az éves célok teljesülése, az élőfakészlet változása, és egy egymondatos minősítés. A szimuláció megáll, amíg a játékos tovább nem lép. A Beállításokban kikapcsolható.
- **Csőd:** ha évzáráskor az egyenleg a hitelkereten vagy azon túl áll, a birtok **felszólítást** kap (az értékelőn és a felső sávban is látszik). Ha a következő évzáráskor is ott áll, **csődképernyő** jön: **Mentés betöltése / Új játék / Folytatás szabad játékként** (ez utóbbi a csődöt kikapcsolja arra a birtokra). A felszólítás megszűnik, ha egy évzáráskor az egyenleg a kereten belül van.
- **Teljesítés:** **Birtok teljesítve** képernyő az összesítéssel; a játék utána folytatható.
- **Hol él a csőd:** a főmenü pályái (Erdőév, a két tölgyes pálya) csőddel indulnak. A **szabad játék** sorai (a nyitópálya, a véletlen térképek) és a küldetés nélküli Kettős-gerinc „szabad játék" jelzővel indulnak, ott nincs csőd; a hitelkeret és a pályák gazdasági beállításai nem változnak. Kapcsolóval indított és régi mentésből betöltött birtokon a jelző alapértéke „szabad játék", így meglévő állás nem zárulhat le.
- **Teljesítés pontosan:** az évzáráskor, ha a pályának van legalább egy küldetése és abban az évben mind teljesült állapotban van (az éves mérőszámú küldetéseknél a záruló év eredménye számít). Birtokonként egyszer jelenik meg, az éves értékelő után.
- A felszólítás, a „szabad játék" jelző és a „teljesítve már megjelent" jelző a mentés része (elhagyható mezők).

### 5. Kiadási csomag

- `tools/publish-demo.ps1`: önálló (a .NET telepítése nélkül futó) `win-x64` kiadás a `artifacts/demo/ForesTycoon-<verzió>-win-x64/` mappába és ugyanilyen nevű zip-be.
- **Verzió** egy helyen (`Directory.Build.props`, kezdőérték `0.1.0`), ezt mutatja a menü és ezt kapja a csomag neve. A futtatható állomány **ikont** kap.
- **Tartalom, kétféle csomag:**
  - alapból csak a gitben lévő tartalom kerül a csomagba (ez az, amit a tárolóból bárki megkap);
  - `-WithLibrary` kapcsolóval a csomag megkapja a külső tartalomkönyvtárból és az `Assets/Licensed` mappából **azokat és csak azokat** a hang-, zene- és modellfájlokat, amelyeket a játék be tud tölteni: amire a szabályprojekt és a szállított pályák hivatkoznak, és amit a játék kódja név szerint kér (mozdony, vagon, gépudvar, rönk- és sarangformák, kamion, harvester, kihordó). A listát maga a játék adja ki egy kapcsolóval, hogy a csomag és a játék ne térhessen el; a kódban név szerint kért fájlok egy közös felsorolásba kerülnek. A script kiírja a bemásolt fájlok listáját és a hiányzó hivatkozásokat.
  - A fordítás ma minden helyben meglévő `Assets/Licensed` fájlt a kimenetbe másol; a kiadásnál ez kikapcsol, csak a lista szerinti fájlok kerülnek be.
  - Hogy melyik csomag adható ki nyilvánosan, az a tulajdonos licenc- és jogdöntése; a script nem tölt fel és nem tesz közzé semmit.
- **Névjegy és licencek:** egy `THIRD-PARTY-NOTICES.md` a csomag gyökerében és a Névjegyben: DendroKit/Arbaro (GPL), OpenTK, ImGui.NET, a CC BY modellek szerzői (jávorszarvas, hal, fűrészmalom), és a `-WithLibrary` csomagnál a megvásárolt hang- és modellcsomagok megnevezése. Ahol a forrás vagy a licenc a tárolóból nem állapítható meg (`log-truck.glb`, `ThirdParty/CadStroke`), a fájl ezt „tisztázandó" megjegyzéssel jelzi, nem talál ki adatot.
- **Hang a tiszta gépen:** a játék OpenAL-on szól, de a csomagban ma nincs OpenAL-könyvtár, ezért enélkül egy friss Windowson néma lenne. A csomag az OpenAL Soft (LGPL) natív könyvtárát az állomány mellé teszi, NuGet natív csomagból (például `Silk.NET.OpenAL.Soft.Native`), változatlanul; bekerül a licencfelsorolásba. Ez új függőség.
- **Játékosnak szóló `OLVASSEL.txt`:** indítás, kezelés, hova kerülnek a mentések, hibajelentés.
- **A hiányzó hang nem zaj:** egy hiányzó hangfájlról a játék indulásonként egyszer, összesítve ír a konzolra, nem fájlonként minden lejátszásnál.
- **Próba a repón kívül:** a script a kész csomagot ideiglenes mappába csomagolja ki, törölt `FORESTYCOON_CONTENT_DIR` mellett elindítja `--smoke-test` kapcsolóval, és csak 0 kilépési kód esetén jelent sikert. A próba azt is ellenőrzi, hogy a hang a csomag saját OpenAL-könyvtárával nyílt meg (a fejlesztői gépen telepített rendszerkönyvtár ezt elfedné). A nyitópálya megtalálása nem függhet attól, hogy a csomag egy tároló alatt van-e.

## Nem cél

- Hitel, kamat, malmi szerződések, küldetésjutalom.
- Angol vagy más nyelv; a felület magyar marad.
- A fagenerátor kiváltása, a licenc megváltoztatása, a jogok tisztázása (ezek a tulajdonos döntései; a csomag csak láthatóvá teszi az állapotot).
- Linux- és macOS-csomag, telepítő, automatikus frissítés, CI-kiadás.
- Billentyűkiosztás szerkesztése, teljes képernyő és felbontásválasztó.
- Interaktív, lépésenként zároló oktatómód; a kártya vezet, nem tilt.
- A fejlesztői eszközök (F12) elrejtése.
- Új hang- vagy zenei tartalom készítése; a harvester és a kihordó új modellje.
- A nyitópálya ütemezésének átírása (a vágási idény gyors zárulása): az új játékos nem ott kezd.

## Ami kudarc lenne

- Egy régi mentés vagy szabályprojekt nem nyílik meg, vagy a mentések nem determinisztikusan folytathatók.
- A kapcsolókkal indított játék (`--scene-project`, `--world`, `--smoke-test`, diagnosztika, szerkesztő) menüt kap, megáll vagy másképp viselkedik, mint eddig.
- A játékos elveszíti az állását figyelmeztetés nélkül.
- A csomagba a hivatkozottakon kívüli megvásárolt fájl kerül, vagy az alapcsomagba bármi, ami nincs a gitben.
- A csőd olyan birtokot zár le, amelyen a játékos nem kapott előtte egy teljes év figyelmeztetést.

## Megkötések

- Minden lépés után: `dotnet build ForesTycoon.sln -c Release -warnaserror` hibátlan, a játék `--smoke-test` próbája 0-val lép ki.
- A teljes tesztkészlet nem fut (20 perc); célzott tesztek `--filter`-rel.
- Az új szimulációs állapot (felszólítás, szabad játék, a kártya állapota) elhagyható mentésmező; a futásidejű szabályverzió nem változik.
- A motor határa marad: menü, kártya és képernyők a játék oldalán (`ForesTycoon/UI`, `ForesTycoon/App`), a csőd és az évzárás szabálya a szimulációban, az `ArchitectureTests` zöld.
- Az új felület a meglévő `HudTheme` stílusát, ikonjait és ablakmintáit használja.

## Megközelítések

**A. Menü a betöltött nyitópálya fölött (ezt választottam).** A játék úgy indul, ahogy ma, de áll, és fölötte a menüpanel látszik; a szünetmenü ugyanez a panel. Nincs új ablak vagy életciklus, a háttér maga a játék képe.

**B. Külön menüállapot világ nélkül.** Gyorsabban megjelenik, de a mostani ablak mindig egy világot rajzol; világ nélküli állapot új betöltési életciklust és külön hátteret kér.

**C. A mostani sarokmenü bővítése leírásokkal.** A legolcsóbb, de az új játékos továbbra is az üres pályán találja magát, menü nélkül.

A tétnél az alternatíva az azonnali csőd lett volna a hitelkeret elérésekor; ezt elvetettem, mert a keret már ma is megállítja a költést, és egy rossz döntés azonnali játékvéget jelentene. Az évzáráshoz kötött, egy év türelmet adó szabály a meglévő évfordulóra épül.

A demó tartalmát és sorrendjét a tulajdonos hagyta jóvá vázlatban; a fenti részletek és a megközelítés (A) az én választásom.

## Amit az építő dönt el

- A pályaleírások helye (a jelenetprojekt meglévő mezője, ha van, különben egy kis tábla a játékban) és pontos szövege.
- A mentéslista adatainak forrása (a mentésfájl fejléce vagy leírófájl), a fájlnevek.
- Az értékelő minősítő mondatainak küszöbei.
- Az ikon forrása a meglévő képekből.
- A feladatok sorrendje; javasolt: csomag és verzió → mentési helyek és automatikus mentés → főmenü → évzáró, csőd, teljesítés → Első lépések kártya → névjegy, licencek, olvasnivaló → próba a repón kívül.

## Ellenőrzés

- Célzott egységtesztek: a csőd szabálya (felszólítás, megszűnés, csőd, szabad játék), az évzáró adatai, a mentési helyek és a lista, a kártya lépéseinek teljesülése, a csomag tartalomlistája (csak hivatkozott fájlok).
- Régi mentés betöltése az új mezők nélkül.
- A játék `--smoke-test` próbája és egy új menüpróba (a menü megjelenik, az Új játék → Erdőév betölt).
- `tools/publish-demo.ps1` lefut, a csomag a repón kívül, tartalomkönyvtár nélkül elindul.
