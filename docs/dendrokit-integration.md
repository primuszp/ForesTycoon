# DendroKit alapú, kis poligonszámú növényzet

> A váz, életfázisok, lombhullás, életerő és környezet leírása: [tree-shape-system.md](tree-shape-system.md). Az alábbi szöveg a korábbi állapotot írja le részleteiben.

Az alapértelmezett **Eljárásos fák (kor és fény)** mód a DendroKit.Core
Weber–Penn generátort használja. A .NET 8 forrás, forrásmegjelölés és GPL v2
licenc a `ForesTycoon.TreeModels/Generation/Dendro` könyvtárban van. A forrás közvetlenül a `ForesTycoon.TreeModels` részeként fordul;
nincs külön DendroKit assembly vagy projektfüggőség. A játék buildjéhez nem
kell a helyi DendroKit projekt vagy WPF.

## Levélpontokból tömör korona

Az érett és idős kocsányos tölgy közelnézeti modellje az alábbi általános
burkolástól eltér: egymásba érő, külön-külön zárt lombtömegekből áll.
Részletek: [a tölgy modelljének felépítése](oak-model-study.md).

1. A DendroKit elkészíti a fajra, életfázisra és fénysávra jellemző ágrendszert
   és a levelek helyét. A fajparaméterek botanikai hátterét a
   [fagenerálási irodalmi áttekintés](tree-generation-literature.md) írja le.
   Levélháló nem készül; legfeljebb 160 levélpont marad mintának.
2. Gyűrűnként és irányonként a levélpontok **szögablakos radiális támasza** adja a
   sugarat. (A vetületek maximuma a konvex burkot adná; a szögablak a vázágak közti
   hézagokat karéjként megtartja.) A fajprofil (legszélesebb pont helye, alj és
   tető laposága) súlyozottan keveredik ezzel: a tölgy mélyen karéjos, a bükk sima.
3. Egyetlen zárt, összefüggő, szabályos topológiájú koronaháló készül. A lucnál
   gyűrűpárok (lelógó szoknya + keskeny váll) adják az örvemeleteket.
4. A törzs kevés oldalú csövekből épül; a látható vázágak száma fajfüggő, a
   képernyőn 0,6 px-nél vékonyabb ágak elmaradnak.

A lomb teljesen tömör, a szín- és árnyékpasszban sincs alfa-kivágás vagy
lombtextúra-mintavétel.

A korona oldalszáma a képernyőtérbeli sziluetthibából adódik (≤ 1 px a LOD finom
végén), ezért a kis fák kevesebb, a nagyok több háromszöget kapnak:

| Részletesség | Korona háromszögei | Érett élő fa összesen |
|---|---:|---:|
| Közel | 30–192 | ≤ 320 |
| Közepes | 30–108 | ≤ 130 |
| Távol | 16–20 | 16–20 |

## Fajok, kor, fény és cserjék

A lucfenyő, nyír, tölgy és bükk csemete, fiatal, középkorú és idős alakot kap.
A fizikai magasság, törzsátmérő és koronaméret a szimulációból származik.
A `ForestTree.Resources.Light` három fénysávban módosítja az ágrendszert;
kevés fényben a korona keskenyebb és magasabban kezdődik. Ez alakmodell,
nem irányfüggő fototropizmus. A havi növekedés továbbra is GPU-skálázás,
a fény- és életfázisváltás meglévő, időkeretes geometriacserét használ.

A `DendroTreeGenerator.GenerateShrub` két cserjeformát ismer (`ShrubForm`):
a mogyoró 5–8 tőhajtásos, felfelé szélesedő váza, a galagonya rövid, villás
törzsű, sűrű, gömbölyded bokor. Közelről legfeljebb ~170 háromszög. A réten megjelenő kis galagonyák is a galagonya Arbaro-profiljából kapják az ágaikat. A réti komócsin saját, elágazás nélküli tőhajtásokat, a cickafark a hajtás felső részén elágazó vázat kap. A játék fajonként nyolc vázváltozatot használ. A leveleket, virágokat, bugákat és terméseket az editor havi szabályai szerint illeszti a hajtásokhoz.

A normalizált ágvázak és levélpontok szálbiztos cache-ben vannak, amely minden
lehetséges kulcsot (fák és cserjék, 1728 bejegyzés, egyenként ~5 KB) megtart. Faj/életfázis/fénysáv/növekedési forma kombinációnként
32 seedváltozat használható; minden LOD ugyanabból az ágvázból készül.
Az egyed teljes seedje továbbra is módosítja a koronadudorokat és színt,
mérete és elfordulása különbözhet. A cache sem GL-erőforrást, sem teljes
DendroKit fát nem tart meg, csak pozíciókat és ritka törzsszakaszokat.

## Mérés és ellenőrzés

### Kevés csúcsból teltebb korona és kerekebb törzs

A 2026-10-07-i látványjavítás a meglévő koronaháló csúcsszámát megtartja:

- A gyűrűk csúcsai kis, determinisztikus magasságeltolást kapnak, így a lomb
  kevésbé szabályos vízszintes sávokból áll. Az eltolás a szomszédos gyűrűk
  távolságának legfeljebb 12%-a.
- A négyszögsávokat a rövidebb átló mentén háromszögeljük. A normálokban a
  simított rész súlya 82%, a lapnormálé 18%; a mély hajlatoknál külön védelem
  akadályozza meg a kifelé néző lappal ellentétes megvilágítást.
- A csúcsok RGB-színe sötétebb koronaaljat és finom lombtömeg-árnyalást ad.
  Ez geometriai helyzetből becsült árnyalás, nem sugárkövetett AO. A fajkódot
  hordozó alfaérték változatlan, a korona továbbra is tömör.
- A faanyag shadere használja a csőháló simított normáljait. A főtörzs
  közelről legalább öt-, közepes távolságból legalább négyoldalú; a vékony
  ágak háromoldalú csövek maradhatnak. A sugárirányú normálok miatt a
  megvilágítás hengeres felület benyomását kelti.

A 25 fás/cserjés előnézeti mintában a közeli korona átlagosan 137,2
háromszög maradt; a faanyag átlaga 170-ről 172,16-ra nőtt. A korona
háromszögszáma mindhárom LOD-nál változatlan. Ez geometriai mérés, nem FPS-mérés.
A LOD-tesztek a kitöltött sziluettet és a felülettel súlyozott évszakos
átlagszínt ellenőrzik; az eltérő csúcssűrűség miatt az árnyalt színminták
listája már nem lehet azonos.

Az alkalmazott fogások szakmai háttere:
[Blender: egyedi normálok low poly felületeken](https://docs.staging.blender.org/manual/en/latest/modeling/meshes/structure.html)
és [Epic/SpeedTree: csúcsonkénti ambient occlusion és LOD](https://dev.epicgames.com/documentation/en-us/unreal-engine/creating-models-for-ue4?application_version=4.27).
Az előbbi az árnyalás geometriától való részleges függetlenítését, az utóbbi
a csúcsonként tárolt árnyékolási információ használatát támasztja alá;
a fenti paraméterek a ForesTycoon saját megvalósításához tartoznak.

```powershell
dotnet test ForesTycoon.sln
dotnet run --project ForesTycoon.Diagnostics -- --vegetation-preview
dotnet run --project ForesTycoon.Diagnostics -- --vegetation-benchmark
dotnet run --project ForesTycoon.Diagnostics -- --dendro-tree-preview
dotnet run --project ForesTycoon.Diagnostics -- --dendro-tree-smoke-test
dotnet run --project ForesTycoon.Diagnostics -- --forest-smoke-test
```

A `vegetation-preview` az `artifacts/vegetation-benchmark/vegetation.png`
kontaktlapon soronként lucot, tölgyet, nyírt, bükköt és cserjéket mutat
(csemete, fiatal, érett, idős, érett árnyékban), és kiírja LOD-onként a
háromszögszámokat. A `dendro-tree-preview`
négy faj × négy életfázis képeit készíti el azonos méretben, képenként 12%,
48% és 100% fényellátással.

2026-10-07, Intel UHD Graphics, Debug build, azonos 960×640-es kamera és
1304 fás jelenet, árnyékokkal, időjárás/köd nélkül, `GL.Finish` méréssel:

| Mérőszám | Előtte | Optimalizálás után |
|---|---:|---:|
| Átlagos közeli háromszög/fa, 128 minta | 1341 | 190 |
| Jelenet előkészítése | 3987 ms | 1011 ms |
| Medián képkockaidő | 42,3 ms | 11,5 ms |
| 95. percentilis képkockaidő | 43,3 ms | 11,8 ms |
| 128 fa ismételt generálása | 194 ms | 10 ms |

Ez rögzített renderelési teszt, nem a teljes játék minden térképére ígért
képkockasebesség. A JSON riportok az `artifacts/vegetation-benchmark` mappában
vannak. A tesztek a zárt éleket, összefüggést, normálokat, méretkorlátot,
determináltságot, fényválaszt, cserjéket, tömör szín/mélység/árnyékfedést és
a helyi, illetve késleltetett erdő-cache frissítéseket ellenőrzik.
