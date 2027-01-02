# ForesTycoon

[English](README.md) | **Magyar**

**Erdőgazdálkodási játék egy élő, izometrikus diorámában.** Nevelj változatos erdőt, kövesd az évszakokat, építs utakat, és szervezd meg a kitermelést és a faanyag szállítását.

A ForesTycoon aktív fejlesztés alatt álló, később **fizetős játéknak tervezett** projekt. A GitHub a fejlesztés, a hibajelentések és a technikai dokumentáció helye; a megjelenés időpontja és ára még nincs meghirdetve. A pénzügyi támogatási lehetőség előkészítés alatt áll.

![A ForesTycoon jelenlegi nyári diorámája](images/preview/current-summer.png)

| Őszi lombszínek | Téli erdő |
| --- | --- |
| ![Fafajonként eltérő, tömör őszi koronák](images/preview/current-autumn.png) | ![Csupasz lombhullatók, havas örökzöldek és szürke rács](images/preview/current-winter.png) |

A képek a valódi játékablakból, ugyanarról a közeli nézetről származnak. A dioráma megjelenítése aktív.

## Jelenlegi játék és szimuláció

- **Élő erdő:** 16 fa- és cserjefaj, egyedi faazonosítók, kor, törzsátmérő, magasság, koronaméret, fény- és vízellátás. Növekedés, lombkorona-versengés, természetes újulat, önritkulás, tönkök és holtfa.
- **Évszakos dioráma:** fafajspecifikus koronák és felületi minták, eltérő arany, okker, réz és vöröses őszi lombszínek. Az egészséges tavaszi és őszi korona tömör marad; lombhullás végén eltűnik a lomb, télen a részletes ágrendszer látszik. Az örökzöldek megtartják tűleveleiket, a vörösfenyő lombhullató.
- **Időjárás és hó:** ősszel gyakoribb, tartós eső; nyáron rövid záporok és erős viharok; télen szállingózó, széllel sodródó hópelyhek. Csempénként változó hókészlet, szél által átrendezett hó és olvadásból származó víz.
- **Terep és víz:** procedurális térkép, folyók és állóvizek, helyi talaj- és klímaviszonyok, terepszerkesztés. A csemperács alapból bekapcsolt, télen és havas tájon hűvös szürke.
- **Erdészet és szállítás:** kitermelési terület kijelölése, soros telepítések, sarangok és rakodók, fűrészmalom. A processzor dönt és darabol, a csörlős vonszoló brigádjával dönt és egész szálfákat vonszol a rakodóra, a kihordó (forwarder) hosszabb távon hord, a tehergépkocsi úton szállít; egyik sincs tiltva máshol, csak drágább. Kisvasút, forrásüzemek, feldolgozók és térképi vevők alkotják az iparláncot. A járművek a valódi úthálózaton haladnak; útmegszakadáskor megőrzik rakományukat.
- **Utak:** kétsávos aszfalt, egysávos makadám (3,5 m) és földút (3 m) az 5 m-es koronán, közelítő nyom; csatlakozások, kopás és javítás, nedves és havas útfelületek. Az erdei gépnek a földút olyan gyors, mint a makadám, a tehergépkocsinak lassabb.
- **Vadállatok:** élőhelyhez igazodó szarvasmozgás, járási és legelési animáció; a vízben úszó halak.
- **Megfigyelés és mentés:** birtoktérkép, gazdálkodási nézetek, környezeti adatok, játékmentés és determinisztikus szimulációs folytatás.

Az alap 1× időben a szarvasok és járművek természetes mozgási ütemet kapnak. Új világban egy erdőév 900 szimulációs másodperc: 1×-en ez körülbelül egy valós óra, 48×-on elméletileg 75 másodperc. A sebesség 1×, 4×, 16× vagy 48× lehet, az évhosszt minden pálya maga adja meg. A tényleges előrehaladást a gép terhelése is befolyásolhatja.

Közeli nézetben a háttérben készülő geometria mellett is megmaradnak a részletes famodellek. Az évszakos lombszín és lombtalanság a GPU-n követi a naptárat. A `0caaa28` revízió rögzített próbája két év és 1633 képkocka alatt minden látható chunkot Near részletességen tartott 256× mellett, de nem történt közben háló-újraépítés. A tényleges modellváltások próbája szerepel a [generátorkiváltási tervben](docs/own-tree-generator-plan.md).

### Erdészeti idényrend és ipari ellátás

Az **Épít → Ipari üzem** eszközzel fűrészmalmot, papírüzemet és hőerőművet helyezhetsz el. Az **Erdészet** ablakban látod a készletet, megrendelheted a munkaerőt és a segédanyagokat, illetve eladhatod a készterméket. A rönköt a saját gépeid és rönkszállítóid mozgatják. A szerződéses ellátás és az értékesítés a telephely és az üzem közötti járható út ellenőrzése után azonnal elszámolódik. A régi pályák uradalmi malma saját személyzettel dolgozik.

Az alapprojektben a fűrészmalom egy egység rönkből egy munkaegységgel egy egység fűrészárut termel. A papírüzem nyolc egység rönköt és négy munkaegységet használ fel. A kihozatal kettő, négy egység kaolinnal vagy vegyszerrel négy, mindkét adalékkal nyolc egység papír. A hőerőmű szenet használ és az elvégzett szolgáltatásért kap bevételt. A receptek és a téli vágási idény mintáját az OpenTTD **Lumberjack Industries** adta. [Eredeti termelési szabályok](https://github.com/2TallTyler/lumberjack_industries/tree/47ec4ff408bab0d9ff2cf18413c16a3a476cdec9/src)

Az **Erdészet → Idényhez kötött telepítés és fakitermelés** kapcsolóval aktiválható az idényrend. Az alapbeállítás március–májusban és szeptember–novemberben enged telepíteni, decembertől márciusig dönteni. Élelem nélkül minden második üzemi napon indulhat döntés. Három egység élelem az aznapi műszakot fedezi az első döntéstől. A már ledöntött fa egész évben felvehető. A **Gondoz → Ápolás** eszköz az öt évnél fiatalabb telepítések egészségét javítja és stresszét csökkenti, alapesetben májustól augusztusig, évente egyszer. A telepítési és ápolási hónapok a ForesTycoon saját játékszabályai.

A szerkesztő **Szabályok** lapján az **Üzemi receptek és kihozatal**, **Üzemi ellátás és értékesítés**, **Fiatal telepítés ápolása**, valamint a telepítés és fakivágás szabályainál módosíthatod ezeket. A szerkesztő előnézete és a játék ugyanazt a projektgráfot futtatja. A motor feladata a csempe, a faegyed, a jármű és a készlet nyilvántartása, az útkeresés és a megengedett művelet végrehajtása.

## Játszható demó

Kapcsoló nélkül indítva a játék **főmenüvel** nyit: Folytatás, Új játék, Betöltés, Beállítások, Névjegy, Kilépés. Az Új játék hét pályát kínál rövid leírással; az ajánlott kezdés a **Pályafutás**. A bemutató pálya az **Erdőév**, ahol a bal alsó **Első lépések** kártya hat lépésben végigvezet az első úton, telepítésen, gyérítésen, fuvaron és mentésen. Játék közben az **Esc** a szünetmenüt nyitja. Kapcsolóval (`--scene-project`, `--smoke-test` és társai) a játék menü nélkül, a korábbi módon indul.

- **Mentés:** három névvel ellátható hely, a gyorsmentés (Ctrl+S, Ctrl+L) és egy havonkénti automatikus mentés, a `%LOCALAPPDATA%\ForesTycoon` mappában. Minden mentés mellett egy `.session.json` leírófájl tartja a pálya nevét, az évzárások és az első lépések állását; e nélkül a mentés szabad játékként töltődik be.
- **Évzárás:** a tétre menő pályákon minden erdőév végén értékelő kártya mutatja a pénzügyi eredményt, a leszállított fát, az élőfakészlet változását és a teljesített célokat. Ha az egyenleg a hitelkeret aljára ér, a birtok felszólítást kap; ha a következő évzáráskor is ott áll, csődbe megy. Innen betölthető egy mentés, újrakezdhető a pálya, vagy tét nélkül folytatható. Minden birtokcél teljesítése után a játék szabadon folytatódik.
- **Csomag:** a `tools/publish-demo.ps1` önálló Windows-csomagot készít az `artifacts/demo` mappába (.NET telepítése nélkül fut), majd a tárolón kívül kicsomagolva ki is próbálja. Az alapcsomagba csak a gitben lévő tartalom kerül. A `-WithLibrary` kapcsoló külön `-library` csomagot készít, amelybe a megvásárolt modellek és hangok közül pontosan az kerül, amit a játék a `--list-content` kapcsolóra felsorol. A script semmit nem tölt fel. A felhasznált összetevőket a [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) sorolja fel; a „tisztázandó” sorokról a kiadás előtt dönteni kell.

## Fejlesztői indítás

Szükséges: **.NET 8 SDK**, OpenGL 3.3 core megjelenítés és Windows, Linux vagy macOS. Linuxon a használt ImGui.NET natív könyvtárhoz glibc 2.38 vagy újabb kell, például Ubuntu 24.04. A jelenlegi automatizált platformellenőrzések Windowsra és Linuxra készülnek.

```sh
dotnet restore ForesTycoon.sln
dotnet run --project ForesTycoon -c Release
```

A solution Visual Studióban is megnyitható. A zöld indítógomb **ForesTycoon** profilja a nyitópályát nyitja meg. A gomb melletti listában a **ForesTycoon – Kettős-gerinc** profil a hegyvidéki pályát indítja.

### Pályafutás – a Kettős-gerinc

Egy csörlős vonszoló brigáddal, egy régi teherautóval, egy rakodógépes rakodóval és 3 000 eFt-tal indulsz. Az átadott fa, az ültetett terület és az eladott áru nyitja meg a többit a **Fejlődés** ablakban (J): a hátsódarus kocsit, a processzort, a kihordót, a nagyobb teherautókat, a parkolót és a szilárd utat, az erdészházat, végül a saját üzemeket. Minden elemnek teljesítménye és díja van, az ablak mindkettőt mutatja.

- **Gépek (V):** vásárlás képekkel és árral, a saját gépek és a rakodók.
- **Építés (R):** négy fül képes kártyákkal. A zárt elem a fa megfelelő helyére visz.
- **Brigád indítása (Termel · Kitermelés):** a kijelölt vágásba vonszolót vagy processzort küld. Ha nincs brigádra váró vágás, a szabad teherautót küldi a rakodón váró fáért.
- **Ugrás az idényig:** a naptár gomb a következő munkaidényig szalad előre, aztán visszaáll 1×-re. Június és július a döntés szünete.

A fa küszöbei és díjai a `ForesTycoon.Simulation/World/Development.cs` fájlban vannak, a tervük a [jatekhurok-fejlodes-design.md](docs/superpowers/specs/2027-01-01-jatekhurok-fejlodes-design.md) leírásban. A tempót a gépi erdész (`ComputerForester`) méri: `ForesTycoon.Diagnostics --play-career <pálya> <óra>`. Ugyanazokat a parancsokat adja ki, mint a játékos: kijelöl, brigádot küld, gépet vesz, utat tart fenn, üzemet alapít. Földet is vesz, ha a sajátja elfogyott.

### Verseny – a Kettős-gerinc

Ugyanaz a pályafutás, de a térkép 8×8 csempés földrészletekből áll, és csak négy a tiéd; a többi az államé. A saját birtok határát vékony sárga vonal mutatja. A **Birtokok** nézetben (N) látszik, kié a föld, mennyi fa áll rajta, és mennyibe kerül.

- **Megvehető** az a földrészlet, amely oldalával a birtokodhoz ér. Az ára a rajta álló fa értéke nyers rönkként, legalább 500 eFt.
- **Saját földön** lehet fát kitermelni, ültetni, ápolni, építeni és bontani. A határon átlógó kijelölésből csak a saját rész készül el.
- **Állami földre** út, közelítőnyom, kitérő és rakodó kerülhet. A nyomvonalán kivágott fa az államé marad.

A **Hegyaljai Erdészet** a gép vezette rivális. Ugyanannyi pénzzel, géppel és fával indul, mint te, ugyanazokat a parancsokat adja ki, és ugyanazt a földet veheti meg. A közös utakon a gépei a tieid között járnak.

- A birtoka határa piros, a telephelye fölött a neve áll, a gépeit piros pont jelöli. Egy gépére kattintva látszik a neve; a rakodója és az üzeme fölé vitt egérrel az is, kié. Parancsot nem adhatsz nekik.
- A listák és a kimutatások csak a te gépeidet, rakodóidat és fuvarjaidat mutatják. Ha egy út vagy nyom idegen földre vezetne, a játék már húzás közben jelzi.
- A mentés a riválist is menti, és betöltés után ugyanúgy folytatja.

A cél: a 25. erdőév végén (1×-en kb. 6 óra) a te birtokod érjen többet. Utána tovább játszhatsz.

- **Birtokérték:** pénz + a saját földön álló fa nyers rönkára + a gépek és üzemek vételárának fele. A **Rangsor** ablak (L) mindkét cég értékét, pénzét, földjét, leszállított fáját, erdőállapotát és az értékek évenkénti vonalát mutatja. Az éves kártya is kiírja a két értéket.
- **Közös piac:** a fűrészmalom évente 30 m³ fáért fizet teljes árat a két erdészetnek együtt, a többiért a felét. A keret március 1-jén újul meg. A saját üzemedbe szállított fát ez nem érinti.
- **Csőd:** ha a rivális két egymást követő évzáráskor a hitelkeret alján áll, feloszlik: a gépei és üzemei eltűnnek, a földje újra megvehető. Rád a pályafutás szabálya érvényes.
- **Fokozat**, az új játék lapján választható. A **kezdő** havonta egyszer néz körül, üzemet nem alapít, és csak akkor vesz földet, ha elfogyott a fája. A **haladó** évente legfeljebb egy földrészletet vesz. A **kemény** hitelből is vesz földet, és a legértékesebb fát vágja először.

A terv a [konkurens-erdeszet-design.md](docs/superpowers/specs/2027-01-01-konkurens-erdeszet-design.md) leírásban van. A kiinduló föld a pályafájl `career.land`, a rivális a `career.rival` mezője.

### Erdőév – a hegyaljai birtok

A játék főmenüjében válaszd az **Új térkép → Erdőév – a hegyaljai birtok** pályát. Az editorban a **Jelenet… → Erdőév · hegyaljai birtok** gomb nyitja meg ugyanazt a projektet. Saját változathoz használd a **Mentés másként** gombot.

Az **Erdőnapló** márciustól februárig mutatja az erdőévet. A négy munkatípusnál látszik, melyik idény van nyitva és mikor kezdődik a következő. A feladatkártya a helyszínre visz. A munkát te hagyod jóvá. A felső sávban a **Bevétel / Kiadás** gombbal nyithatod meg a birtok pénzügyeit, a készleteket és az útfenntartást.

1. **Feltárás** · Kattints az elzárt részletek számára. A Felső-réthez húzz közelítőnyomot a gépudvarhoz kapcsolódó útról. Ezen a birtokon a telepítéshez, az ápoláshoz, a gyérítéshez és a véghasználathoz is három csempén belül kell lennie járható útnak vagy nyomnak. A természetes növekedés az elzárt területen is folytatódik. Kézi munkánál a kezelt terület után fizetsz. Az ütemezett lépéshez az egész részletet el kell érni.
2. **Március–augusztus** · A Malomréti tisztáson az ültetés ikonjára jobb gombbal kattintva válassz fafajt, majd telepíts. Az öt évnél fiatalabb telepítést évente egyszer ápolhatod. A Hegyalji tölgyesben nyisd meg a gyérítés előnézetét, nézd át a jelölt fákat, majd hagyd jóvá a munkát. Készítsd elő a rakodót és az utakat az őszi kitermelésre.
3. **Szeptember–február** · Az arra alkalmas részleten erősítsd meg a véghasználatot, majd adj ki fuvart. Az idény végén a döntés szünetel. A már kivágott fát egész évben el lehet szállítani. Az üres területet a következő vegetációs időszakban ültesd be újra.
4. **Fenntartás és oltás** · Az **Épít** menüben jelöld ki a fenntartandó út két végpontját. A 30% alá romlott út javítást igényel, a mélyen kijárt nyomot hagyd regenerálódni vagy építs kerülőt. Tűznél riaszd a gépudvar autóját. A kocsi járható útvonalat keres, vízzel olt és visszatér feltölteni. A megszakadt kapcsolatot helyre kell állítani.

A szabályprojektben a **Telepítés és ültetvény-nyilvántartás** paraméterei között állítható a hatótávolság és a minimális útállapot. A nulla hatótávolság megtartja a korábbi szabad játékot. A hónapokat a telepítés, az ápolás és a döntés szabálygráfjai adják. A tűzoltó vízkészlete és hatótávja a jármű szabályainál állítható. A **Fejlesztői eszközök → Zavarás tesztablaka** alatt próbatüzet is indíthatsz.

```sh
dotnet run --project ForesTycoon -c Release -- --scene-project ForesTycoon/Content/Scenes/erdoev.project.json
```

### Éves birtokcélok

Az **Erdőnapló → Éves célok** sorai az erdőév elejétől mutatják az eredményt. Kattints a sorra a kapcsolódó feladat megnyitásához. Az **Összes cél és küldetés** alatt a pálya többi küldetését és a részletes leírásokat is megtalálod. A munka jóváhagyását továbbra is te végzed.

| A hegyaljai birtok célja | Alapérték | Hogyan számít a motor? |
|---|---:|---|
| Telepítés | 0,09 ha | A sikeresen beültetett területből. Az elzárt és a már beültetett csempe kimarad. |
| Ápolás | 0,09 ha | Az adott évben ténylegesen ápolt területből. Ugyanarra a fiatalosra az ismételt utasítás nem hoz új eredményt. |
| Útbekötés | 3 részlet | A gépudvartól elérhető utak és nyomok hatókörének a részlet minden csempéjét le kell fednie. Útromláskor újra szükség lehet javításra. |
| Szállítás | 4 m³ | Az üzem által átvett fa számít. A rakodón, kocsin vagy vagonban várakozó rönk később kerül bele. |

Márciusban újraindul a két terület és a szállított mennyiség mérése. Az útbekötés mindig az aktuális hálózatot követi. A teljes játék során leszállított mennyiség is megmarad. Régi mentés megnyitásakor az éves számlálók a betöltéstől mérnek.

Az editor **Küldetések** lapján az **Éves birtokcélok** táblázatban módosíthatod a célértékeket, és rögtön összevetheted őket a tesztvilág állapotával. Új pályán az **Új küldetés → Mérőszám** listában válassz éves telepítést, éves ápolást, bekötött részleteket vagy éves szállítást. Ismétlődő cél esetén a határidőt hagyd nullán. A **Mentés másként** gombbal külön projektként megőrizheted a saját változatodat.

### Az első kisvasúti fuvar

A hegyaljai birtokon a rakodó és a fűrésztelep között már áll egy szerelvény. A gyérítés jóváhagyása után nyisd meg az **Erdei kisvasút** ablakot. A megfelelő járatnál válaszd a **Fuvarterv ezzel a járattal** gombot, majd kattints a kijelölt erdőrészletre. A rakodó, az üzem és a vonat már szerepel a tervben. A **Fuvar indítása** után a processzor a rakodóra hordja a fát, a szerelvény pedig az üzembe viszi. A szokásos **Szállít → Faanyagfuvar** útvonaltervezőben a két végpontot kiszolgáló aktív kisvasút jelenik meg javaslatként. A **Gépek kiválasztása** gombbal felülbírálhatod a javaslatot.

Az **Erdőnapló → Erdei kisvasút → Járatok** ablakban követheted a szerelvényt, a vagon töltését, a rakodó készletét és az üzemnek már átadott mennyiséget. A **Mutasd** gomb a vonathoz visz. A **Járat indítása** önmagában is elég a rakodón lévő fa elszállításához. Az üres szerelvény vár a következő rakományra. A 12 m³-es vagon és a teherautók ugyanabból a készletből vesznek át fát. A vonat mozgása üzemanyagköltséggel jár.

**Új vonal** alatt válassz szabad rakodót és faanyagot fogadó üzemet. A térképen ellenőrizd a nyomvonalat, majd az árat a szerelvénnyel együtt. A **Vonal megépítése** után külön indíthatod a járatot. Egy rakodóhoz egy önálló szerelvény tartozik, a birtokon legfeljebb 32 vonal üzemelhet. Nincsenek váltók és szintbeli keresztezések. Hagyj szabad, száraz, enyhe lejtésű sávot a pályának az erdőrészleteken és az úthálózaton kívül. Az erdőműveléshez a vasút mellett is szükség van a gépudvari útkapcsolatra.

Az editor **Térkép → Utak és kisvasút → Erdei kisvasút** eszközével kattints a rakodóra vagy egy út melletti üres csempére, majd a fogadóüzemre. A kezdőpályán a vonal ingyenes. A listában áthelyezheted, törölheted és kipróbálhatod a jelenethez adott vonalakat. A **Ctrl+Z** visszavonja a módosítást. A rögzített világba már beágyazott vonalak megmaradnak.

### Opcionális helyi modellek és erdei hangok

A saját csomagodból a következő paranccsal telepítheted a modelleket és a hangokat. A csomag gyökerében legyen a `models/glb/Separate_assets_glb` mappa és a hangokhoz a `sound_fx` mappa. Telepítés után fordítsd újra a játékot.

```sh
python tools/install-forest-pack.py "<helyi csomag mappája>"
```

A gépeket (processzor, kihordó, vonszoló traktor), a sarangokat, a telephelyet és a látványgépeket külön szkript másolja be: `python tools/install_licensed_machines.py "<csomag>/models/glb/Separate_assets_glb"`. Részletek: [modellútmutató](docs/logging-facility-assets.md); a nyitott hibák: [ismert hibák](docs/ismert-hibak.hu.md).

A telepítő a Git által figyelmen kívül hagyott `ForesTycoon/Assets/Licensed` mappába másol. A projektfájlhoz nem kell mellékelni a csomagot. Nélküle is látszik a sín, a mozdony, a vagon és a rakomány.

### Úthálózat tervezése és háromkamionos próba

Az **Épít → Útépítés** eszközben húzással építhetsz szakaszt. A kanyar arra fordul, amerre a húzást kezdted, és a Tab megfordítja. A tervezett út a választott burkolat színében látszik. A címke a hosszt, az árat és a kivágandó fát mutatja, és jelzi, ha nincs rá fedezet. Az egérgomb felengedésekor az elfogadott út azonnal használható. A következő szakasz az előző végéről indul. Az Esc vagy a jobb kattintás lezárja a láncot. A **Folyamatos építés** jelölővel ez kikapcsolható.

Egész hálózathoz válassz burkolatot, majd kattints a **Hálózatterv** gombra. A térképen a kék sávok az útvonalakat, a sárga csempék a kereszteződéseket jelölik. A **Mégse** elveti a tervet. A **Hálózat építése** gombbal indíthatod a munkát. A kijelzett ár becslés. Az útépítés szakaszonként terheli a birtokot, a kivágott fa sarangra kerül. Ha elfogy a pénz vagy nem marad hely a sarangnak, a már elkészült utak megmaradnak.

A tervező egy gerincutat és két keresztutat keres. Előnyben részesíti a rakodók és épületek mellé futó szakaszokat és a meglévő úthálózatot. A kimaradó telepeket kézi útépítéssel is bekötheted. A **Szállít → Faanyagfuvar** eszközzel jelöld ki a részletet, a rakodót és a fát fogadó üzemet. A **Járművek** ablakban további kamionokat küldhetsz ugyanahhoz a rakodóhoz.

A következő két parancs külön próbabirtokot készít és indít. Két rakodóról három rönkszállító indul a fűrésztelepre és a papírgyárba, a processzor új fát termel ki. A kereszteződésnél a kamionok kivárják a szabad kihaladást. A rakodókon és a fogadóhelyeken a következő útirány külön megfordulási manőver nélkül indul.

```sh
dotnet run --project ForesTycoon.Diagnostics -c Release -- --export-traffic-track artifacts/traffic-track.project.json
dotnet run --project ForesTycoon -c Release -- --scene-project artifacts/traffic-track.project.json
```

### Járművek irányítása

A **Járművek → Utasítás** gomb után két helyet jelölj ki. A processzornál először a kitermelésre kijelölt területre, majd a fogadó sarangra vagy üzemre kattints. A forwardernél és a teherautónál először a rakodót válaszd ki, ahonnan felveszi a fát, utána a lerakás helyét.

A **Ha elfogy a fa** beállításban minden géphez külön választhatsz. A **Hazatér** az utolsó rakomány leadása után visszaküldi a gépet a telephelyre. A **Várakozik** megtartja a feladatot, így a fuvarozó új készlet érkezésekor folytathatja a munkát.

A térképen kattints egy járműre, vagy használd az **Útvonal** gombot. Csak a kiválasztott jármű iránynyila látszik. Az **Esc**, az **Elrejtés** vagy egy üres területre kattintás törli a kijelölést.

### Az első tölgyfuvar

```sh
dotnet run --project ForesTycoon -c Release -- --oak-haul
```

A játék bal felső menüjében a **Tölgyes-fuvar – új birtok** menüpont, illetve a **ForesTycoon – Tölgyes-fuvar** indítási profil ugyanezt a 16 × 16 csempés birtokot nyitja meg. A 30%-os gyérítésre három tölgyet jelöltek ki. A processzor az erdei sarangot tölti, a kihordó a közelítőnyomon az út menti rakodóhoz viszi a rönköket, a teherautó a makadámúton a fűrészmalomhoz fuvaroz. Mindkét sarang üresen indul. Az első köbméter átvételét az Erdőnapló jelzi. A **Szállít** panelen követheted a két készletet, megkeresheted a gépeket a **Mutasd** gombbal, és új fuvarfeladatot adhatsz nekik. A tempóvezérlővel gyorsíthatsz a hosszabb menetszakaszokon.

A processzor a törzs felé fordul, szükség esetén hátratolat, majd a fogópofákat a fa köré zárja. A vágás után éppen csak elemeli a törzset a tuskótól, és a géptől kifelé lefekteti. A vágófej a gém síkjában billen. Oldalirányú mozgáskor a teljes gém fordul, a gép pedig a sarang szabad végéhez áll be. A feldolgozott rönköket a fogóban, a talaj közelében viszi az erdei saranghoz. A kihordó (forwarder) egyenként emeli a darabokat a rakoncák fölé. A fa csak a fogó nyitásakor kerül a célállomás készletébe.

A processzor döntés előtt szabad irányt keres. A gépek a közös sarangnál felváltva rakodnak. Ha egy rönk útjába másik gép vagy faanyag kerül, a fogó megáll, majd az akadály megszűnésekor ugyanazzal a darabbal folytatja a munkát. A játék mentés után is megőrzi a megkezdett mozdulatot.

Az alábbi próba nyolc közeli képet ment a megfogástól a kihordó ürítéséig. A malmi átvételig minden lépésben ellenőrzi, hogy megvan-e a kivágott fa teljes térfogata.

```sh
dotnet run --project ForesTycoon.Diagnostics -c Release -- --inspect-machine-cycle artifacts/machine-contact/inspection
```

A **Tölgyes – telepítéstől a malomig** ugyanennek a birtoknak a telepítési kezdőállása. A négy munkacsempe egy üres, pirossal határolt részlet, a két sarang, a géptelep és a malom a helyén van. Az **M → Állomány** térképen kattints a határon belülre, válaszd a tölgyet és a **Telepítés** gombot. Ugyanitt adhatsz ápolási utasítást, később pedig a **Gyérítés kijelölése** gombbal jelölhetsz fákat az egész részleten. Egy erdőév ezen a pályán 120 szimulációs másodperc.

A gyérítés előtt ellenőrizd a közelítőnyomot. Ha az évek alatt benőtte az erdő, a **Közelítőnyom** eszközzel húzd újra az út (8, 2) csempéjétől a (8, 7) csempéig. A **Járművek → Utasítás** gombbal küldd a processzort a kijelölt tölgyektől az erdei saranghoz (9, 7), a kihordót az erdei sarangtól a rakodóhoz (9, 3), a rönkszállítót pedig a rakodótól a malomhoz (12, 3). Az átvételkor a birtok megkapja a fa ellenértékét. A malom paneljén külön látható az átvett, a még készleten lévő és a feldolgozott mennyiség. A teljes telepítési és fuvarpróba megismételhető a játékos parancsaival, 30 szimulációs lépéssel másodpercenként:

```sh
dotnet run --project ForesTycoon.Diagnostics -c Release -- --play-oak-rotation artifacts/oak-player-rotation
```

A próba az `economics-eft.json` fájlba írja a telepítéstől a malmi elszámolásig könyvelt költségeket és a fedezeti faárat. A telepítés és az ápolás hektárdíja a szabályszerkesztő **Telepítés** és **Fiatal telepítés ápolása** szabályánál állítható. A játék a sikeresen kezelt csempék területét számlázza. A faár a fafaj adatlapján, a piaci árszorzó a faanyag leadásánál szerkeszthető.

A gyérített és a gyérítés nélkül hagyott részlet összehasonlításához add meg a véghasználat közös korát erdőévben. A parancs a 45. évi gyérítés előtti mentésből ágaztatja el a próbát. Az utolsó, opcionális argumentum egy szerkesztett jelenetprojekt útvonala. A két ág malmi átvételét és teljes pénzforgalmát a `comparison.json` összesíti, miután mindkét gépsor befejezte a munkát.

```sh
dotnet run --project ForesTycoon.Diagnostics -c Release -- --compare-oak-rotation artifacts/oak-final 80
```

Területméret-próbához a `--compare-oak-area` kapcsoló után a kimeneti mappát, majd a szélességet és opcionálisan a mélységet add meg csempében. Például az alábbi próba 25 csempés, 0,61035 hektáros részleten fut. A próbák azonos sík, vályogtalajú birtokon, azonos telepítési sűrűséggel, gépparkkal, rakodóval és malommal futnak. A 45. évi elágazás után mindkét kezelés a 80. évben kapja meg a véghasználati parancsot.

```sh
dotnet run --project ForesTycoon.Diagnostics -c Release -- --compare-oak-area artifacts/oak-area/paired-5 5
```

Az editorban a `--project ForesTycoon/Content/Scenes/tolgyes-fuvar.project.json` kapcsoló nyitja meg ugyanezt a birtokot. Az alsó állapotsávban a tesztvilág óráját 1× és 48× között állíthatod.

A Grafika ablakban a **Famodell** külön beállítás. Az Adaptív mód terhelés alapján választ, a Rögzített magas kérését a videomemória-keret korlátozhatja. A panel mutatja a célszintet, a betöltés állását és az aktív GPU-t. A játék megjegyzi a menüben választott famodellmódot.

A megvásárolt, helyileg telepített modellek opcionálisak. A játék a repóban szereplő modellekkel és helyettesítő geometriával is fut. A helyi modellek kezelését a projekt külön dokumentálja. [Helyi assetek](docs/logging-facility-assets.md)

## Kezelés

| Művelet | Vezérlés |
| --- | --- |
| Kamera forgatása megfigyelő módban | Bal egérhúzás; bal/jobb nyíl |
| Kamera mozgatása / nagyítás | Jobb egérhúzás / egérgörgő |
| Kameradöntés / alapnézet | Fel/le nyíl / Home |
| Szünet / időgyorsítás | Space / a HUD sebességválasztója, 1×, 4×, 16×, 48× |
| Megfigyelés / gondozás / építés | Q / W / R |
| Termelés / szállítás | E / T |
| Járművek / erdészet | V / F |
| Környezet / gazdálkodás / grafika | K / M / G |
| Mentés / betöltés | Ctrl vagy Cmd + S / L |
| Súgó / fejlesztői eszközök | F1 / F12 |
| Út- vagy sínszakasz kanyarjának fordítása | Tab húzás közben |
| Út- vagy sínlánc lezárása | Esc / jobb kattintás |
| Buldózer | B |
| A kurzor alatti csempe adatai (kattintás rögzíti) | I |

A gyorsmentés az operációs rendszer helyi alkalmazásadat-könyvtárának `ForesTycoon/quicksave.json` fájljába kerül. A részletes eszközök és gyorsbillentyűk a játék súgójában találhatók.

## Motor és szabályeditor

C# és .NET 8, OpenTK 4.9.4, OpenGL 3.3 core, GLSL és ImGui.NET. A fix lépéses szimuláció grafika nélkül is futtatható; a megjelenítés külön erőforrás-környezetet és háttérben épülő chunkgeometriát használ.

| Projekt | Feladat |
| --- | --- |
| [ForesTycoon](ForesTycoon) | A játék indítása és futtatható diagnosztikája |
| [ForesTycoon.Desktop](ForesTycoon.Desktop) | A játék és az editor közös jelenete, grafikus erőforrásai, bemenete és hangja |
| [ForesTycoon.Engine](ForesTycoon.Engine) | Órák, fix lépések, rendszerek, feladatütemezés és animációs időzítés |
| [ForesTycoon.Ecology](ForesTycoon.Ecology) | Erdő, fajok, növekedés, talaj, víz, regionális klíma és időjárás |
| [ForesTycoon.Map](ForesTycoon.Map) | Terepadatok, generálás, hidrológia, utak és szerkesztési szabályok |
| [ForesTycoon.TreeModels](ForesTycoon.TreeModels) | Fafajspecifikus ágváz, törzs, korona és részletességi szintek |
| [ForesTycoon.Rendering](ForesTycoon.Rendering) | GPU-eszközök, shaderek, bufferek és renderelési környezetek |
| [ForesTycoon.Platform](ForesTycoon.Platform) | Ablak, képkockaóra, felület és hanglejátszás; a játék nélkül is fut ([minta](samples/EngineSample)) |
| [ForesTycoon.Models](ForesTycoon.Models) | glTF/GLB modellek, csontvázak, animáció és megjelenítés |
| [ForesTycoon.Effects](ForesTycoon.Effects) | Csapadék, felhőzet, köd, villámlás és vizuális effektek |
| [ForesTycoon.Rules](ForesTycoon.Rules) | Verziózott szabálykatalógus és szerkeszthető szabálymodellek |
| [ForesTycoon.Editor](ForesTycoon.Editor) | Önálló szabályrendszer-editor |
| [ForesTycoon.Tests](ForesTycoon.Tests) | Szimulációs, architektúra-, mentési és erőforrás-tesztek |

```sh
dotnet run --project ForesTycoon.Editor -c Release
```

Az editor [alap-szabályprojektjét](ForesTycoon.Rules/GameRules/default.project.json) a játék is futtatja. Az objektumszabályok és a számítási gráfok szerkeszthetők: többek között az erdő, víz, szállítás, építési költségek, faeladás, vadállomány és küldetések döntései. A törölt szabály nem tér vissza betöltéskor; a mentés a teljes szabálykönyvet és minden hangolási értéket megőriz. Új állatosztály mezői, megjelenítési neve és állományvezérlése automatikusan felismerhetők. A játékban **F12 → Fejlesztői eszközök → Szabálymodell → Szabálymodell alkalmazása** tölti be a projektet. [Editor használata és a kódból felismert objektummodell](docs/rule-editor.md).

## Ellenőrzés és dokumentáció

Az [Engine validation](https://github.com/primuszp/ForesTycoon/actions/workflows/engine-validation.yml) Windows/Linux buildet, egységteszteket és Linux Mesa/Xvfb natív grafikai próbákat futtat. A külön [hardveres ellenőrzés](https://github.com/primuszp/ForesTycoon/actions/workflows/engine-hardware-validation.yml) Windows natív és teljesítményvizsgálatokra szolgál.

```sh
dotnet build ForesTycoon.sln -c Release -warnaserror
dotnet test ForesTycoon.Tests -c Release
dotnet run --project ForesTycoon -c Release -- --smoke-test
```

A 10 másodpercnél tovább futó tesztek `Slow` kategóriát kaptak. Napi munkához a gyors kör elég, a teljes készlet commit előtt és a CI-ban fut:

```sh
dotnet test ForesTycoon.Tests --filter "Category!=Slow"
```

PowerShellben a teljes ellenőrzőcsomag:

```powershell
./tools/verify-engine.ps1 -Native
```

A közeli, két erdőéves, valódi 48× játékbeli évszakpróba képkockánként ellenőrzi a részletességet és képeket ment:

```sh
dotnet run --project ForesTycoon -c Release -- --capture-seasons artifacts/seasonal-48x
```

A `0caaa28` revízió 2026. október 10-i ellenőrzésében **1589 egységteszt és a Windows natív csomag sikeres**, a Release build figyelmeztetés és hiba nélkül készült. Az újabb revízióknál a hivatkozott CI-futások és a fenti parancsok mérvadók. A tiszta GPU-n futó új teljesítménykapu-mérés még hátralévő feladat.

A [dokumentációs tartalomjegyzék](docs/README.md) rendezi az aktuális útmutatókat, review-kat, terveket és a generált fájlok takarítását. Előnézet és takarítás a repó gyökeréből:

```powershell
./tools/clean-generated.ps1 -WhatIf
./tools/clean-generated.ps1
```

## Támogatás és visszajelzés

A pénzügyi támogatási oldal még nincs létrehozva; ide kerül a hivatalos link, amikor elérhetővé válik. Addig a projekt követésével, GitHub-csillaggal, valamint reprodukálható [hibajelentésekkel és ötletekkel](https://github.com/primuszp/ForesTycoon/issues) segítheted a fejlesztést. Hibajelentéshez add meg az operációs rendszert, a videókártyát, a használt revíziót és a reprodukálási lépéseket.

## Licenc és a tervezett fizetős kiadás

A cél az, hogy a ForesTycoon saját kódját mások ne használhassák engedély nélkül kereskedelmi termékben vagy bevételszerző szolgáltatásban. Ehhez a kiválasztott **PolyForm Noncommercial 1.0.0** licenc [változatlan tervezete](docs/licensing/PolyForm-Noncommercial-1.0.0.md) elkészült. **Ez még nem a teljes játék hatályos licence.**

A jelenlegi fagenerátor közvetlenül befordított DendroKit/Arbaro GPL-kódot és GPL-es származtatott paraméterkészleteket használ. A teljes összekapcsolt játékra ezért nem vezethető be egyszerűen kereskedelmi tiltás: előbb a GPL-függőséget kell megfelelően kiváltani vagy külön jogosultsággal rendezni. A harmadik felek licencei megmaradnak; a tervezet nem korlátozza az általuk megadott jogokat.

Az aktuális jogállás, a kivételek és a fizetős kiadás előfeltételei: **[LICENSING.md](LICENSING.md)**. A nyilvános forrás önmagában nem jelent szabad kereskedelmi felhasználási engedélyt.

A fagenerátor kiváltása külön, későbbi feladat. A [kiváltási terv](docs/own-tree-generator-plan.md) rögzíti a mostani fafajformák, részletesség és dioráma megőrzését. A tervezés idején a jelenlegi generátor és algoritmus marad aktív.
