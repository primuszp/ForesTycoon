# Térképi vevők — terv

## Szándék

A fűrészáru és a papír ma a telephelyen kel el. A forrásüzemek tükörképe hiányzik: a készterméknek is legyen
helye a térképen, ahová el kell fuvarozni, és ahol többet ér.

## Célok

1. **Két vevő** új üzemfajtaként: Fatelep (a fűrészmalom fűrészáruját veszi), Nyomda (a papírüzem papírját).
   A pályaszerkesztő lerakhatja; játék közben csak fizetős beruházásként épül, mint a forrás.
2. **Véges felvevőkészség.** A vevő kereslete idővel nyílik meg a tárolási határig (`industry.storageLimit`),
   ugyanazzal az ütemmel és könyveléssel, mint a forrás készlete; minden átvett egység fogyasztja.
3. **Az eladási bérfuvar a vevőhöz megy**, ha van olyan működő vevő, amelynek kereslete fedezi a szállítmányt és
   út vezet hozzá. A vevő felárat fizet (`BuyerPremium`, 25%). Ha nincs ilyen vevő, a régi út marad: telephely, alapár.
4. **Látszik:** az üzempanel mutatja a vevő nyitott keresletét, az eladás gombja megmondja, hová megy az áru;
   a vevő saját modellszerepet és könyvtári modellt kap.

## Nem cél

- Kisvasút üzemtől vevőig: a vasúti állomásválasztó ma egy üzemet csak célként ismer, a kétirányú szerep külön kör.
  A telephelyi vonat továbbra is a telephelyen adja el a terméket, alapáron.
- Változó árak, több termék egy vevőnél, hangolható felár.

## Kudarc volna

- Vevő nélküli pálya vagy régi mentés másképp viselkedik.
- A vevő lebontása vagy az út elvágása betölthetetlen mentést vagy összeomlást hagy.

## Megközelítés

A forrásoknál bevált út: a vevő a `Sawmill` osztály példánya üres recepttel, a nyitott kereslet a már mentett
`Output − Shipped`. Az eladási fuvar célja (`Freight.Depot`) a vevő csempéje. Külön vevőosztály vagy a telephely
„piaccá” alakítása ugyanazért több kódot vagy kevesebb játékot adna.
