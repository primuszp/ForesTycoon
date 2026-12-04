# Természetes újulat és állományszerkezet 420 erdőév alatt

A 17-es, 42-es és 83-as pályán az eredeti és a fajonkénti megtelepedési szabály ugyanazokból a faegyedekből indult. A futások 16 × 16 csempén, 300-szoros erdőnaptárral, alapértelmezett növekedési és csírázási szabályokkal, erdőgazdálkodási beavatkozás nélkül zajlottak. Az eredeti szabály az `a9b39d1` verzióé. A 17-es pályán külön kísérletben csak a csertölgy kapta meg az új lehetőséget.

| Pálya | Erdőre alkalmas terület (ha) | Törzs/ha, eredeti | Törzs/ha, fajonkénti | Medián átmérő (cm), eredeti | Medián átmérő (cm), fajonkénti |
|---|---:|---:|---:|---:|---:|
| 17 | 3,64 | 34,6 | 209,5 | 47,3 | 13,7 |
| 42 | 3,10 | 37,4 | 186,1 | 45,2 | 10,5 |
| 83 | 3,49 | 41,2 | 311,1 | 43,4 | 13,7 |

A nevező az erdőre alkalmas csempék vízszintes területe. A számláló minden élő faegyedet tartalmaz a csemetétől az idős fáig. A cserjék külön növekedési formát alkotnak. Az átmérő az erdőévre kiértékelt egyedi törzsmodell fizikai mérete. Az átmérőosztályok alsó határa beleértendő, a felső határ a következő osztályhoz tartozik.

A 420. év végén a három pálya összesített 2039 többletfájából 999 a 10 cm alatti, 621 a 10–30 cm közötti és 419 a legalább 30 cm-es osztályba tartozott. A természetesen megtelepedett, 10 évesnél fiatalabb és 10 cm-nél vékonyabb egyedeket a 10–370. évi tízéves felvételekből választottuk ki. Közülük 50 év múlva 2743/13220 élt a fajonkénti, 516/758 az eredeti szabály mellett. A felvételek között kelt és elpusztult csemeték kimaradnak ebből a túlélési mutatóból.

A 17-es pályán a csak csertölgyre alkalmazott szabállyal 133 csertölgy élt a 420. év végén. Amikor minden fafaj használhatta a világos helyeket, a kocsányos tölgy, a bükk és a hegyi juhar együtt az élő fák 94%-át adta. Az egyetlen megtelepedett csertölgy 185,8 éves korában pusztult el.

![Törzsszám és átmérőeloszlás](torzsszam-es-atmero.png)

- [Éves törzsszám és körlapösszeg](eves-torzsszam.csv)
- [Éves átmérőeloszlás hét osztályban](atmeroeloszlas.csv)
- [Fiatal fák túlélése 50 év után](fiatal-fak-50-ev-mulva.csv)
- [Tízévenkénti felvételek 1,3 m-es magassági és 5 cm-es átmérőküszöbtől](terepi-kuszobok.csv)
- [A 17-es pálya fajösszetétele és újulatszámai](fajosszetetel-420.csv)
- [A fafajok részaránya 420 éven át a 17-es pályán](fajosszetetel-420.png)

## Megismétlés

A repó gyökeréből a `dotnet run --project tools/forest-census -c Release -- 17 420 artifacts/census-17` parancs az aktuális modellel újrafuttatja a 17-es pályát. Az első argumentum a pálya magja, a második az erdőévek száma. Az `annual.csv` az éves törzsszámokat és átmérőosztályokat, az `inventory.csv` a tízévenkénti egyedi faméreteket tartalmazza. A másik két pálya magja 42 és 83. Az eredeti kontroll megismétléséhez ugyanez a mérőprogram az `a9b39d1` forrásfájában, a `tools/forest-census` könyvtárból futtatható.
