# Telephely: férőhelyek és bővítés

**Cél.** A járműpark növelése építési döntés legyen. A félkör alakú csarnok teljes méretű, négy férőhely tartozik hozzá, és több járműhöz parkolót vagy új csarnokot kell építeni.

## Jóváhagyott szabályok

- **Férőhely:** egy hely egy jármű, bármelyik típus, a tűzoltóautó is. A kint dolgozó jármű helye foglalt marad.
- **Csarnok:** 3×3 csempe, a modell 29 m hosszú, 4 hely, egy szervizhely. Az első ingyenes, és adja a kezdő gépeket. A további ára 4000 eFt, járművet nem ad.
- **Parkoló:** 2×2 csempe, +4 hely, 1500 eFt. A csarnok telkéhez és úthoz is csatlakozik.
- **Útkapcsolat:** az út csak az épület kapuszemeihez csatlakozik, külön behajtóelem nélkül. Részletek: „Kapuszemek”.
- **Felső határ:** csarnokonként két parkoló, összesen 12 hely.
- **Vásárlás:** betelt telephelyen tiltott, és a panel megmondja, mit kell építeni.
- **Bontás:** a parkoló csak akkor bontható, ha a járművei máshol elférnek. A csarnok csak a parkolóival együtt vagy azok után.
- **Régi mentés:** minden jármű megmarad. Ha több van, mint hely, a többlet a gépszínből indul, és új csak bővítés után vehető.

## Megközelítések

1. **A parkoló egy csarnok nélküli `Depot`** (választott). Saját kijárata, állásai és tolatási zárja van, ezért az útkeresés, a mentés és a mozgás változatlanul működik, és több gép mozoghat egyszerre.
2. A csarnok alaprajza nő. Egyetlen kapu és egyetlen tolatási zár maradna, vagyis 12 jármű állna sorba.
3. Csak a szám nő, parkoló nélkül. Nem építési döntés.

## Döntések a megvalósításhoz

- `Depot.Hall`: a parkoló csarnoka, csarnoknál `null`. `Depot.Site`: maga a csarnok. A mentésben a csarnok sorszáma + 1, a 0 csarnokot jelent.
- A tűzoltóautó a csarnokban áll, így egy hely üresen látszik, de foglalt.
- Az erdei gépek balról, a rönkszállítók jobbról foglalják az állásokat, ezért egy vásárlás nem tol arrébb parkoló járművet.
- Az árak a `DepotPrice` és `ParkingPrice` hangolható értékek.

**Kipróbálva a futó játékban** egy korábbi mentésen: a régi telephely két kapuval töltődik be; új csarnok lerakása, forgatása útsaroknál és a parkoló építése rendben.

**Nem része:** jármű eladása, áthelyezése, és parkoló elhelyezése a térképszerkesztőben.

## Lépések

1. Állások geometriája: minden állás minden kapuból a szomszédok érintése nélkül (`DioramaScaleTests`).
2. Férőhely, parkoló, vásárlási korlát, ár, mentés, bontás (`DepotCapacityTests`).
3. Csarnok és parkoló rajza, építési előnézet.
4. Eszköz, telephelypanel, súgószövegek, szabálykatalógus.
5. Érintett tesztek és ellenőrzés a futó játékban.

## Kapuszemek

**Miért.** Ha minden út melletti rácsszem útágat kap, egy csarnok két parkolóval hét ágat rajzol egymás mellé.

**Minták.** OpenTTD: egy, a játékos által forgatott ajtó; a hiányzó útdarab magától elkészül (`ConnectRoadToStructure`). Simutrans: a telephely csak zsákutca végére kerülhet. Workers & Resources: egy vagy két útcsatlakozás (csak keresési kivonatból ismert). Anno 1800: bármelyik oldal jó.

**Szabály** (`TerrainMap.Gates.cs`; a rajz és az útkeresés ugyanazt a listát olvassa)

- Csarnok: a homlokoldal két szélső rácsszeme. Parkoló: egy, a csarnoktól távolabbi. Egy sorban minden második rácsszem kapu.
- Malom, üzem, erdészet: minden út felőli oldal nyitott. Nincs udvaruk, és egyetlen oldallal a hosszú forgalmi próbában az egyik malom kiszolgálása leállt.
- A homlokoldal a leghosszabb út felé néz. A játékos a Tab billentyűvel másik, úttal érintkező oldalra fordíthatja. Lerakás után új út nem fordítja el; ha a homlokoldal útját elbontják, a telephely a megmaradt út felé fordul. Az irány mentett adat.
- Ha egy út a kapukból nem érhető el, a legközelebbi rácsszem is kapu lesz. Így régi mentésben sem szakad meg kapcsolat.

**Mérés** (`RoadTrafficTrack`, 480 s, a csarnok két vagy három kapujával, 3–16 kamion, 16 párosított futás): összesen 14 331 és 13 794 m³. Egy futáson belül mindkét irányban akár 20% az eltérés. Két kapuval az első perc lassabb, mert a kamionok ritkábban hagyják el a csarnokot, ezért a `ExpandedLanding…` próba két percet fut.

**Kipróbálva a futó játékban** egy korábbi mentésen: a régi telephely két kapuval töltődik be; új csarnok lerakása, forgatása útsaroknál és a parkoló építése rendben.

**Nem része:** a homlokoldal tárolása a pályaszerkesztő jelenetfájljában; ott mindig a leghosszabb út felé néz.
