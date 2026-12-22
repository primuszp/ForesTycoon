# Világszerkesztő

A ForesTycoon világát és szabályait az editorban építed fel, a játék ezt futtatja.
A **Világ** oldalai adják a kezdőállapotot (pálya, talajok, biomok, fafajok), a **Szabályok**
pedig azt, hogy mi mit változtat. Egy szabályt egyszer írsz meg, és minden olyan
objektumon ugyanúgy fut, amelyre szól: minden csempén, fán, úton vagy gépen.

```powershell
dotnet run --project ForesTycoon.Editor
dotnet run --project ForesTycoon.Editor -- --project projekt.json
dotnet run --project ForesTycoon.Editor -- --world mentés.json --project projekt.json
```

Kapcsoló nélkül a játékkal közös projekt nyílik meg, ha már létezik. A `--world` egy
játékmentést tölt a tesztvilágba. A szállított szabályok az
[alapprojektben](../ForesTycoon.Rules/GameRules/default.project.json) vannak.

Kapcsolódó leírások: [projektfájl, parancssor és készletek](system-dynamics.md),
[az editor kódja](editor-architecture.md), [az alapprojekt](../ForesTycoon.Rules/GameRules/README.md).

## A közös keret

Felül a projektsáv, balra az oldalak, alul az állapotsor. Minden változtatás azonnal a
munkapéldányba kerül, és egy visszavonási lépés; egy ecsetvonás vagy húzás is egy lépés.

| Hely | Mit csinál |
| --- | --- |
| **Keresés mindenben…** (Ctrl+K) | Szabályt, számot, mezőt, objektumot és fafajt keres, és a találat oldalát nyitja meg. Fel/le nyíl, Enter, Esc. |
| **Vissza** / **Újra** (Ctrl+Z / Ctrl+Y) | Egyetlen közös előzmény a pályára, a számokra és a szabályokra. |
| **Jelenet…** (Ctrl+O) | **Megnyitás**, **Mentés másként**, **Új generált pálya**, **A játék nyitójelenete**, **Mentett birtok megnyitása**. Más jelenetet csak mentett állapotból nyit meg. Az új pálya a mostani szabályokkal indul. |
| **Mentés** (Ctrl+S) | A munkapéldányt és a jelenetfájlt menti. |
| **Alkalmazás a játékban** | Közzéteszi a projektet; a futó játék átveszi. |
| **« Összecsukás** | A bal sáv ikonokra csukása. |

Az állapotsorban a **tesztvilág** órája van: **Indítás** / **Szünet**, a sebesség, **+1 óra** és
**+1 nap**. Az **Élő dioráma** a tesztvilágot a játék 3D-s képével mutatja, mellette
a környezet állapotával: időjárás, talajvíz, aszálystressz, tűzveszély, fák és csemeték száma, égett
fakészlet. Gombjai: **Aszály**, **Eső**, **Vihar**, **Hóvihar**, **Hótörés**, **Tűz**, **Tűzoltó
riasztása** (autó híján **Tűzoltóautó vásárlása**; gépudvar kell hozzá) és **Törlés**. A tesztvilág a
szerkesztett pályát és szabályokat futtatja: a szerkesztés befejezésekor magától frissül.
Ha hiba miatt nem tud, az oldal tetején egy sáv megnevezi az okot, és az **Ugrás oda** vagy az
**Újraépítés** gombbal segít. Jobb szélen látszik, naprakész-e a tesztvilág, és átvette-e a
szabályokat a játék.

## Világ

### Térkép

A pálya felülnézete. A bal oldali listában felül a szerkeszthető rétegek állnak, alattuk a csak nézhetők.
A csempe adatai jobb oldalt olvashatók: rámutatva a kurzor alatti, kattintva a kijelölt csempéé.

| Réteg | Mire való |
| --- | --- |
| **Talaj** | Talajtípus festése. |
| **Domborzat** | **Emelés**, **Süllyesztés** (húzásonként egy lépcső) és **Simítás**. A szomszédos sarkok legfeljebb egy lépcsőnyire térnek el. |
| **Víz** | **Tó**: a vízszint alá süllyeszt, és partot emel. **Szárazföld**: a vízszint fölé emel. **Forrás**: folyamatosan vizet ad a csempének (mm/óra), a **Forrás törlése** megszünteti. |
| **Erdő** | Négy mód, lásd lent. |
| **Utak és épületek** | Út, közelítőnyom, ipari üzem, gépudvar és erdei kisvasút. |
| **Magassági övek** | Az övek határa itt állítható; a biomok ezekhez tartoznak. |
| **Biom**, **Felszín**, **Talajvíz**, **Járhatóság** | Csak nézet, hivatkozással oda, ahol az értéke szerkeszthető. |

- **Pályabeállítások:** név, méret (16–128 csempe oldalanként), seed, a domborzat magassága és a
  **Lankás dombok**. Az **Új seed** és a **Generálás** új terepet ad, a festés megmarad. Méretváltáskor
  a festés, a források és az építmények törlődnek; a Ctrl+Z visszahozza őket.
- **Festés:** válaszd ki az ecsetet és a sugarát, majd húzd bal gombbal. Az Esc elveti a megkezdett vonást.
- **Erdő:** a **Festés** fajfoltot, tisztást vagy kivágást készít; az **Erdőrészletek** kezelési területeket
  rögzít; az **Egyes fák** egy törzs havi adatait mutatja (víz, fény, egészség, növekedés); a **Gyérítési
  próba** megmutatja, mely fákat jelölné ki a gép.
- **Utak és épületek:** a **Kezdőpálya** módban, amit építesz, a jelenetbe kerül és ingyenes; a
  **Tesztvilág** módban csak kipróbálod, és nem mentődik. Útnál kattints a két végpontra, majd tovább a
  folytatáshoz; jobb gomb vagy Esc fejezi be. Üzemhez és gépudvarhoz sík, száraz 2×2 csempe kell;
  a gépudvar mellé út is, erdő és kitermelés nélküli helyen.

**Hogyan folyik a víz?** A felszíni víz a vízfelszín szintje (terep + vízmélység) szerint folyik az
alacsonyabb szomszédok felé: lejtőn le, síkon szétterül, az árokban végigfolyik, a mélyedést a pereméig
tölti, felfelé soha nem megy. Közben beszivárog és párolog. Az elárasztott földút nehezen járható.
A vizet mozgató szabályok a [vízháztartás](#a-vízháztartás-szabályai) alatt vannak.

Mintapálya: [Kettős-gerinc](mountain-scene-editor-review.md). Egyes fák adatai:
[környezet és erdő kapcsolata](environment-forest-coupling.md).

### Talajtípusok

Az **Új talajtípus** a kijelölt típusból készül, és festéssel kerül a térképre. Festett típus nem
törölhető. Az **Alapértékek** a beépített típust állítja vissza.

| Paraméter | Hatás |
| --- | --- |
| **Teherbírás** (0–1) | Átázva mennyire járható rajta a földút és a közelítőnyom. |
| **Termékenység** (0–1) | Termőhelyi alkalmasság: a fák növekedése és egészsége. |
| **Hervadáspont**, **Szabadföldi vízkapacitás**, **Telítettség** (mm) | Mikor szenvednek a fák, mikor szivárog el a víz, mennyi fér a talajba. |
| **Beszivárgás**, **Drénezés** (mm/óra) | Milyen gyorsan nyeli el és vezeti a mélybe a csapadékot. |
| **Nedvesség**, **Textúra** (0–1) | Hová kerül a típus a generált pályán. |

A **Rétegrend** a talaj szelvénye a dioráma oldalán; csak látvány. A talaj módosítása a tesztvilágot
újraépíti, a futó játék világa a régi talajjal megy tovább.

### Biomok

Egy biom egy magassági övhöz tartozik. Ha egy övben több biom van, a **Részarány** szerint osztoznak
rajta, nagy foltokban. A **Száraz felszín**, **Nedves felszín** és **Meredek felszín** adja a csempe
kinézetét; ezek anyagait a **Felszínanyagok** fülön szerkeszted (szín, minta).
A szabályok a `tile.biome` sorszámot olvassák. Ha egy törlés elcsúsztatná a sorszámokat, az editor
előbb megnevezi az érintett szabályokat.

### Fafajok

Új fajhoz famodell is kell, ezért itt a meglévő fajok paraméterei szerkeszthetők. A változtatás a
futó világra is hat.

- **Élettan és gazdaság:** faanyagár, legnagyobb fatömeg, korok, termőhelyi tűrések, méretek,
  egyedszám. A növekedés szabályát a **Fák növekedése ›** gomb nyitja meg.
- **Megjelenés:** a korona, a törzs és az ágak formája. A **Minden fázis** közös értékeit a játék a fa
  korához és a fényhez igazítja; egy életfázis vagy az **Elhalt** fa saját értéke végleges. A saját
  értéket kiemelés jelzi, és egy kattintással törölhető. Az előnézet a **Játékban**, **Ágszerkezet** és
  **Életút** nézetet mutatja, az **Összevetés a gyárival** a beépített formát is mellé teszi.
- **Színek és kéreg:** tavaszi, nyári és őszi lombszín, kéregszín, kéregminta, holtfa színe. Örökzöldnél
  a nyári szín érvényes egész évben.

Ha a generátor egy beállítással nem tud fát építeni, a játék a beépített formát használja, és az oldal
kiírja az okát. Részletek: [famodellek](tree-shape-system.md).

## Játék

### Küldetések

A pálya céljai: mérőszám, feltétel és határidő (0 = nincs). Az oldal kiírja a célt mondatként, és azt,
hogy a tesztvilágban most hol tart. A mérőszám bármely világmező vagy saját készlet lehet. A cél addig
kész, amíg a feltétele teljesül. Az **Éves birtokcélok** márciusban újraindulnak.

### Járművek

Felül választod a gépet: tehergépkocsi, forwarder, processzor vagy tűzoltóautó. A gép
munkaciklusa és szabályai egy sorban, gombként nyílnak.

- **1 · Tengelyelrendezés:** sablonból indulva a tengelyek, csuklók és a kormányzás; a sárga fogók húzhatók.
- **2 · Modellkötés:** milyen fizikai méretet ábrázol a 3D-modell. A modell nem nyúlik meg.
- **3 · Pályapróba:** íven és S-kanyarban mutatja a kerekek nyomát és a szükséges útszélességet.
- **Üzemi adatok:** tömeg, teljesítmény, fogyasztás, kapacitás, sebesség. A tűzoltóautónak csak ez van.

Az új tengelyelrendezést a jármű a következő szolgálatba álláskor kapja meg.
A menetszámítás szabályai: [járműválaszok](vehicle-response-rules.md).

### Számok

Minden hangolható szám téma szerint, az alapértékével és a szabállyal, amely használja; a járművek
számai a **Járművek** oldalon vannak. Húzással hangolsz, Ctrl+kattintással beírod az értéket.
Az **Utak és burkolatok · burkolatmátrix** az aszfalt, a makadám, a földút és a közelítőnyom árát,
romlását, gördülési ellenállását és elérési távolságát mutatja egymás mellett.
A **Csak a módosítottak** az alapértéktől eltérőket szűri ki.
Ha egy szám mellett **felülírja:** áll, azt éppen egy számítás adja, és a beírt érték nem hat.

### Hang és animáció

A modellek klipjei, a hangfájlok, hangerők és hallótávolságok, előnézettel és előhallgatással.
Részletek: [animációk és hangesemények](presentation-bindings.md).

## Szabályok

Egy szabály négy kérdésre felel: **mikor** fut, **hol** (melyik objektumon), **ha** mi teljesül, és
**akkor** mi változik. Balra minden szabály egy listában van, témák szerint; jobbra a kijelölt
szabály kártyája.

| Fajta | Mit csinál |
| --- | --- |
| **Változtat** (V) | Egy objektum állapotát írja, vagy műveletet hajt végre rajta: az út romlik, a tönk eltűnik. |
| **Számol** (Sz) | Egy számot ad, amelyet a játék felhasznál: mennyi fényt kap a fa, mennyi a javítás díja. |
| **Géplépés** (G) | Egy gép munkaciklusa állapotokkal és átmenetekkel. |
| **Készlet** (K) | Saját globális készletek és a köztük futó áramlások. |

A lista a fajta szerint szűrhető és kereshető; a **Csak módosított** a szállított alapprojekttől eltérő
szabályokat mutatja, ezeket pont is jelöli. Az **+ Új** gomb üres szabályt, mintából készült szabályt,
folyamatkapcsolatot, munkaciklust, készletet vagy áramlást ad, és innen nyílik a **sablontár**.

### A szabály kártyája

- **Áttekintés:** miből számol, a szabály számai és mire hat. A számok itt helyben átírhatók.
  Alatta a szabály magyar mondatokban olvasható, mindig a mentett adatból.
- **Gráf:** a kapcsolatok rajza és a kijelölt elem beállításai.
- **Próba:** a tesztvilág egy objektumán mutatja, mit tenne a szabály, és melyik kapcsolat mennyit ad
  hozzá. Nem ír a világba. Az áthaladási szabály egy áthaladást is lejátszhat a tesztvilágban.

A **Próba** fül és a mondatos leírás a **Változtat** szabályoké. Számításnál a gráf **Próbaszámítás** része való erre;
a készletnek és az áramlásnak csak áttekintése van.

A fejlécben a **módosítva** jelzés mellett az **Alap** gomb a szállított változatot adja vissza. A **…**
menüben van a **Beállítások…** (név, objektum, időzítés, csoport, saját tulajdonságok, feltétel), a
**Másolat** és a **Törlés**; számításnál és munkaciklusnál a **Saját változat egy objektumhoz…** és a
**Sablonként mentés**. A saját változat csak arra az egy objektumra érvényes, például egyetlen
forwarderre; a **Vissza a típusszabályra** megszünteti.

### Szabály készítése

1. **+ Új → Üres szabály**. Kikapcsolva születik, így nyugodtan összerakhatod.
2. A **Beállítások…** alatt válaszd ki, mely objektumokon fusson, és mikor.
3. A **Gráf** fülön a **+ Forrás, cél vagy művelet hozzáadása** alatt add meg a célt, majd a forrásokat.
   Egy forrás *új kapcsolat* vagy egy meglévő kapcsolat *szorzója* lehet. A rajzon húzással is köthetsz:
   célra ejtve új kapcsolat, hatásra ejtve szorzó lesz.
4. Kattints a kapcsolatra, és jobbra állítsd be az irányát, erősségét, görbéjét és feltételeit.
5. Nézd meg a **Próba** fülön, majd kapcsold be a listában.

**Hogyan hasson a célra?**

| Mód | Jelentés |
| --- | --- |
| **Hozzáad vagy levon** | Az eredmény a jelenlegi értékhez adódik. |
| **Felülírja** | Az eredmény az új érték. |
| **Célértékhez közelít** | Az eredmény a célérték; az érték a megadott éves sebességgel tart felé. |
| **Áramoltat egyik készletből a másikba** | Amennyi az egyikből elfogy, annyi a másikba kerül. |

**Mennyi idő alatt?** Az **Egy erdőév alatt** az ajánlott: a játék minden lépésben az eltelt idővel arányos
részt alkalmazza. Az **Egy óra alatt** ugyanígy arányos, de a környezet órájának egy órájára szól; a
vízháztartás szabályai ezt használják. A **Minden lépésben** a teljes erősséget adja lépésenként,
számlálókhoz való. Váltáskor a szám nem számolódik át.

**Erősség és feltétel.** Az erősség **Saját szám** vagy egy **Tulajdonságból** olvasott érték. Egy
kapcsolat legfeljebb nyolc feltételt kaphat, és mindegyiknek teljesülnie kell; „vagy” esetén vegyél fel
külön kapcsolatot. A küszöb rögzített szám, másik tulajdonság vagy tulajdonság görbéje lehet.

**Görbék.** A forrás értékéből szorzót adnak: 0 = nincs hatás, 1 = teljes erősség, 2 = kétszeres.
Választható egyenes, lépcső, S-görbe, telítődő, lecsengő, optimum, gyökös, fordított arányú és
töréspontos (2–16 pont) alak. A pontok húzhatók vagy számmal megadhatók.

**A rajz olvasása.** Balra a források, középen a kapcsolatok, jobbra a cél. A **+ Növeli** /
**+ Gyorsítja** és a **- Csökkenti** / **- Lassítja** a forrás hatását mondja; a kék szaggatott vonal
feltétel, amely csak engedélyez, az erősséget nem változtatja.

### Miben biztos lehetsz futáskor

- Az azonos eseményre induló szabályok a szabálykönyv sorrendjében futnak (nem a bal oldali, téma szerinti
  listáéban); új szabály a végére kerül. A későbbi már a korábbi eredményét látja. Azonos kezdőállapotból ugyanaz az eredmény.
- Ha több bekapcsolt szabály írja ugyanazt a mezőt, a kártya és a **Mezők** fül figyelmeztet rá.
- Az eredmény a célmező tartományán belül marad. Áramlásnál a forrásból nem fogy több, mint amennyi
  van, és a célba nem kerül több, mint amennyi elfér.
- Időzítések: időszakosan, erdőhónaponként, jármű áthaladásakor, növekedési ráta frissítésekor, állati
  lépésenként, állománykezeléskor és létrehozáskor.

### Kikapcsolás

- **Változtat:** a szabály nem fut. Amit eddig változtatott, megmarad, más szabályok tovább hathatnak.
- **Számol:** a játéknak kell egy szám, ezért előbb megadod a **fix eredményt**. A gráf megmarad, és
  visszakapcsoláskor újra az számol.

Egy folyamatkapcsolat törlése nem ugyanaz: a típusszabály vagy a beépített alapfolyamat lép a helyébe.

### Számítások szerkesztése

A **Számol** fajta és az összetett feltételek csomópontokból állnak: forrás, művelet, eredmény. A
**Hatás hozzáadása** kész szorzót vagy görbét köt az eredményhez. A **Folyamatnézet** magától rendezi a
csomópontokat, a **Szabad elrendezés** a saját elrendezésed, a **Teljes gráf** mindent a képbe hoz. A
**Próbaszámítás** a beírt bemenetekkel számol. Képletet sehol sem kell gépelni.

### Összesítések és saját tulajdonságok

Egy szabály a kapcsolt objektumokat is olvassa (a fa a csempéjét), a gyűjteményeket pedig összesítve:
darabszám, átlag, legkisebb, legnagyobb, összeg. Például a **Fák a csempén: átlagos magasság** kódneve
`tile.trees.avg.height`, az összes állat átlagos éhségéé `world.animals.avg.hunger`. Ha hiányzik egy
állapot, a szabály beállításainál **saját tulajdonságot** vehetsz fel; a játék menti.

Kétféle áramlás van, és nem ugyanúgy számol:

- Az **objektumok közti áramlás** egy szabály hatása. A szabályok sorrendjében fut, mindig a még
  megmaradt készletből.
- A **globális készletek áramlása** (**Készlet** fajta) minden lépés elején, az előző állapotból számol,
  és hiány esetén arányosan oszt. Részletek: [rendszerdinamika](system-dynamics.md).

### A vízháztartás szabályai

A csempe vízkészletei csak ezeken az áramlásokon keresztül változnak:

| Szabály | Áramlás |
| --- | --- |
| Csapadék és források | kívülről → lombkorona, felszín, hó |
| Hóolvadás | hó → felszín |
| Beszivárgás | felszín → gyökérzóna, a talaj képessége szerint, telítettségig |
| Párolgás | lombkorona, felszín, gyökérzóna → ki |
| Fák vízfelvétele | gyökérzóna → ki |
| Parti szivárgás | közeli állóvíz → gyökérzóna, a víztől távolodva és fölötte emelkedve lecsengve |
| Mélybe szivárgás és alaplefolyás | gyökérzóna → mélyvíz → ki |
| Felszíni lefolyás | felszín → alacsonyabb szomszédok, a pálya szélén ki |

Ezeknek a szabályoknak az erőssége **óránkénti**.
A szél általi hóhordást a motor végzi. A vízmérleg zárt: minden be- és kilépő mennyiség könyvelődik.

### Témák részletesen

| Téma | Leírás |
| --- | --- |
| Út- és nyomkopás | [Forgalmi szabályok](traffic-rules.md) |
| Növekedés, kezdő méretek | [Fanövekedés](tree-growth-rules.md), [kezdő méretgörbék](tree-initial-size-rules.md) |
| Egészség, stressz, elhalás | [Faéletciklus](tree-vitality-rules.md) |
| Fény- és térverseny, újulat | [Verseny](tree-competition-rules.md), [természetes megújulás](natural-regeneration-rules.md) |
| Termőhely, víz, időjárás | [Termőhely és vízstressz](site-water-response-rules.md), [környezeti szabályok](environment-rules.md) |
| Járművek és logisztika | [Járműválaszok](vehicle-response-rules.md), [logisztikai válaszok](logistics-rules.md) |
| Mi fut még a motorban? | [Futtatási audit](rule-runtime-audit.md) |

## Kapcsolatok

Mi mire hat? Három fül, közös kijelöléssel:

- **Térkép:** a játék rendszerei és szabályai, köztük a kapcsolatok. Rendszerre kattintva a szabályai
  látszanak; a **Megnyitás szerkesztésre** a szabályhoz visz. Itt derül ki az is, mit végez a motor
  magától, és mely számai hangolhatók.
- **Objektumok:** az objektumfajták fája, mezőikkel, kapcsolataikkal és a rájuk írt szabályokkal. Egy
  írható mező **+ Viselkedés** gombja új, kikapcsolt szabályt indít erre a mezőre. Az **Objektumok a
  játékból** adatait a **Futó játék adatainak frissítése** kéri le.
- **Mezők:** minden mező, és hogy ki írja, ki olvassa. A **Csak a több szabály által írt mezők** a
  lehetséges ütközéseket szűri ki.

## Esős próba

Két világ kap ugyanannyi esőt: az alap és a te változatod. Az alap az **Alapszabályok** (ugyanez a pálya
a játék szabályaival) vagy a **Mentett változat** (a lemezen lévő jelenet; a két pálya mérete egyezzen). A talajok, fafajok és biomok a
pályához tartoznak, ezért módosításuk csak a mentett változathoz mérve látszik. 0 eső mellett csak a
források folynak.

A **Próba indítása** után táblázat mutatja az alap és a tiéd különbségét, alatta térképpár: zöld, ahol
nálad jobb, piros, ahol rosszabb. Ha közben szerkesztettél, az eredmény **Korábbi változat** jelzéssel
megmarad, és a **Próba újra** frissíti.

## Mentés és alkalmazás

- A **Mentés** először a munkapéldányt írja ki (`projekt.json.draft.json`), majd ellenőrzi és menti a
  jelenetfájlt. Ha az ellenőrzés hibát talál, a munkapéldány akkor is megmarad.
- Az **Alkalmazás a játékban** ellenőrzi és közzéteszi a projektet, és menti a jelenetet. Az alapértelmezett
  hely `%LOCALAPPDATA%/ForesTycoon/rules/project.json`; a futó játék innen veszi át a szabályokat. Új
  térkép csak új világ indításakor épül.
- A `--project` kapcsolóval megnyitott projektnél és az új generált pályánál a jelenetfájl egyben a közzététel
  célja: már a **Mentés** is ezt írja, és az **Alkalmazás a játékban** sem a közös fájlba megy. Ezt a fájlt a játék a
  `--scene-project` kapcsolóval indítva követi.
- Ha a munkapéldányt közben más program írta, a **Mentés a sajátommal** a te változatodat menti; a külső a
  `.history` mappában megmarad.
- A jelenetfájl csak azt tárolja, amiben eltér a gyári szabályoktól (`"base": "default"`). Ha egy gyári szabály javul,
  a javítás minden olyan jelenetbe eljut, amely azt a szabályt nem írta át. A régi, teljes jelenetfájl is megnyitható.
- A gyári indulójelenetet mentve a játék legközelebb azt indítja; saját változathoz használd a
  **Mentés másként** gombot.

Ugyanezt a JSON-fájlt mesterséges intelligencia vagy szkript is szerkesztheti; a parancsok a
[rendszerdinamika](system-dynamics.md) leírásában vannak.

## Új objektum a kódból

Az editor objektum- és mezőlistája a lefordított játékkódból készül, nincs külön kézi lista.
Fordítás és újraindítás után az új mező a választókban és a **Kapcsolatok** oldalon is megjelenik.

```csharp
[DisplayName("Róka")]
internal sealed class Fox : WildlifeSystem.Animal
{
    [RuleField("A róka energiatartaléka.", Display = "Energia", Unit = "kJ", Min = 0)]
    public double Energy { get; set; }
}
```

A róka örökli az állat mezőit és szabályait, és külön hatókör is lesz: az **Állat** szabályai minden
állaton futnak, a **Róka** szabályai csak rókákon. A típus felismerése még nem hoz létre egyedeket és
3D-modellt.

| Jelölés | Mire való |
| --- | --- |
| `[RuleEntity("id")]` | Objektumfajta interfészen vagy osztályon. Az azonosító átnevezéskor is megtartja a kötéseket. |
| `[RuleField]` | Mező: `Display`, `Unit`, `Min`, `Max`. Ha van settere, írható, és az írás a két határ közé szorul. |
| `[RuleRelation]` | Másik objektum; a mezői `név.mező` alakban olvashatók. |
| `[RuleCollection]` | Sok objektum, összesítve olvasható. `Addressable` esetén áramlás is írhat bele. |
| `[RuleAction]` | Művelet, például eltávolítás. |
| `[RuleCause]` | Azt jelzi, hogy a mezőt a motor is változtatja. |
| `[RuleObjectSource]` | A világ gyűjteménye, amely egy osztályalapú fajta élő példányait adja. |
| `[RuleIgnore]` | Nyilvános tulajdonság kihagyása. |

Osztálynál a nyilvános szám, logikai és enum tulajdonságok jelölés nélkül is mezők. Interfésszel leírt
fajtához (például `ITree`) egy azt megvalósító `RuleView` osztály is kell a
[RuleEntities.cs](../ForesTycoon.Simulation/World/RuleEntities.cs) mellett. A magyar nevek és súgók a
[RuleEntityTexts.cs](../ForesTycoon.Simulation/World/RuleEntityTexts.cs) táblában vannak. A jelölések
definíciója: [RuleSchema.cs](../ForesTycoon.Rules/RuleSchema.cs).

A rendszertérkép szókincse a
[system-model.json](../ForesTycoon.Rules/Catalog/system-model.json): az alrendszerek, és minden mennyiség
neve, egysége és szerepe (készlet, áramlás, segédváltozó, adat). Az `--export-system-model` ebből és a
projektből kiírja, mi mit olvas és ír, mely mennyiségek hatnak kölcsönösen egymásra, hol vannak körök,
és mely készletek nem hatnak vissza magukra.

## Ellenőrzés

```powershell
dotnet run --project ForesTycoon.Editor -- --check-editor-coverage
dotnet run --project ForesTycoon.Editor -- --validate-project projekt.json
dotnet run --project ForesTycoon.Diagnostics -- --editor --smoke-test
```

Az első azt nézi, hogy a motor minden szabályának és számának van-e helye az editorban
([háttér](editor-engine-review-2026-10-23.md)), a második egy projektfájlt ellenőriz, a harmadik a teljes
felületet végigpróbálja, és képeket ír az `artifacts/rule-editor` mappába.
