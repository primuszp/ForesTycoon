# Fuvarszervezés: járatmérleg, gyűjtőlánc, feltártság, torlódásjel

2026-12-24 · a [hálózat-játékhurok terv](../../halozat-jatekhurok-terv.hu.md) 3–6. pontjának első, kis köre.

## Szándék

A Transport Tycoon magja, hogy a játékos látja, melyik járműve és járata keres pénzt, és ebből dönt. A ForesTycoonban a flotta, a vasút, a forgalom és az üzemek megvannak, de a pénz csak birtokszinten látszik. Ez a kör járműre és járatra bontja az eredményt, és a hálózat állapotát megmutatja az évzárón és a térképen. A meglévő rendszer marad; új szabály nem készül.

## Mit talált a felmérés (ezért kisebb a kör, mint a vázlat)

- **Gyűjtő–továbbító lánc:** a teherautó ma is hordhat sarangról sarangra, a kisvasút pedig a rakodó sarangjától az üzemig. A lánc tehát kiadható; hiányzik a próbája, és a felületen nem látszik, melyik sarang vasúti rakodó.
- **A vonat teherbírása** 45 m³ (a teherautó 25 m³-e fölött), a szabályprojektben szerkeszthető. Nem változik.
- **Fűrésztelep udvara:** az üzem készletét ma is rönkrakat mutatja az udvaron (`DrawPile(..., yard: true)`). Nem készül új látvány.

## Célok

1. **Járatmérleg.** Minden rönkszállító és kisvasúti vonal könyveli az idei és a tavalyi bevételét és költségét.
   - Bevétel: amit a jármű üzemi lerakodása a birtoknak hozott (`economy.sale`); saját üzemnél, ahol az átvétel nem eladás, a fa könyv szerinti értéke.
   - Költség: üzemanyag, javítás, szerviz (teherautó); üzemanyag (vonat).
   - Sarangról sarangra hordó autónak nincs bevétele: „gyűjtőjárat" felirattal, eredmény-minősítés nélkül, költséggel és m³-rel látszik.
   - Erdőév-fordulókor (március 1.) az idei a tavalyiba lép.
   - A gépudvar paneljén „Járatok eredménye" lista, eredmény szerint rendezve, a veszteséges pirossal.
2. **Gyűjtőlánc.** Próba: autó az erdei sarangról a vasúti rakodóra, vonat onnan az üzembe; az üzem megkapja a fát, a vonat mérlege nő. A munkára küldés listájában a vasúti rakodó sarangja „· kisvasút → üzem" jelölést kap.
3. **Évzáró.** Két új sor: **Feltártság** (út és közelítőnyom hossza a szárazföld hektárjára, fm/ha) és **Fuvar eredménye** (a járatmérlegek záruló évi összege).
4. **Torlódásjel.** Ahol egy jármű fennakadt (`Vehicle.RoadDelay`), a terepen jel látszik a csempe fölött a várakozás okával.

## Nem cél

- Szakaszonkénti útmérleg (forgalom, fenntartás, kivitt érték szakaszra bontva): külön kör, csempeszintű könyvelést kér.
- Hitel, kamat, iparlánc (térképi kaolin-, vegyszer-, szénforrás): második kör.
- A kihordók és processzorok mérlege: nem fuvarjárművek.
- Új modellek bekötése.

## Ami kudarc lenne

- Régi mentés nem tölt be, vagy a mentés–visszatöltés után más a mérleg, mint megszakítás nélkül.
- A járatmérlegek összege nem vezethető vissza a könyvelt tételekre. (Saját üzemnél a mérleg a fa könyv szerinti értékét mutatja, ezért ott a fuvar eredménye meghaladhatja a birtok bevételét; a kihordók lerakodása egyik mérlegben sincs.)

## Megkötések

- Az új mentésmezők elhagyhatók (`WhenWritingDefault`).
- A könyvelés a szimulációban él, a lista és a jel a játék oldalán (`ForesTycoon/UI`, `ForesTycoon/App`).
- Célzott tesztek `--filter`-rel; `dotnet build -c Release -warnaserror` és `--smoke-test` hibátlan.

## Megközelítések

**A. Mérleg a járművön (választott).** A `FleetTruck` és a `RailLine` kap egy kis mérleget; a meglévő könyvelési pontok (`Receive`, `ChargeTruckFuel`, javítás, szerviz, vonat-üzemanyag) oda is írnak. Kevés kód, a mentéssel együtt jár.

**B. Eseménynapló.** Minden könyvelés esemény, a felület összesít. Rugalmasabb (szakaszmérleg is kijönne), de új tároló, mentés és visszajátszás kell hozzá.

**C. Csak a felületen, a `FleetCostBooked` eseményből.** Nem kerül mentésbe, betöltés után elvész.

A tulajdonos a „fuvarszervezés először" sorrendet választotta; az A megközelítés és a kör szűkítése az én döntésem a felmérés alapján.

## Ellenőrzés

- Egységtesztek: üzemi lerakodás növeli az autó bevételét és a birtokét ugyanannyival; az évforduló átlépteti; mentés–visszatöltés megőrzi; a gyűjtőlánc végigmegy; a feltártság egy ismert hosszú útra a várt fm/ha.
- Régi mentés (mérleg nélkül) betölt.
