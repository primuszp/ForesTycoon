# Vadgazdálkodás és csemetevédelem

## Magasles, vadetető, sózó

Eszköz: *Építés · Vadgazdálkodás*. Egy csempe kell hozzá, amelyen nincs fa, út, nyom, épület, rakodó vagy víz. A Tab 90°-kal forgat, a
Buldózer bontja. A csempén ezután nem nő fa, és más sem építhető rá.

| Létesítmény | Ár (eFt) | Hatás |
|---|---|---|
| Nyitott, zárt, mobil magasles | 120, 450, 650 | nincs, csak látvány |
| Vadetető, sózó | 90, 8 | a szomszédos négy csempén a legelő nem fogy el, ezért a szarvas ott marad |

Az etető közelében a fiatalost is többet éri a vad: ültetéstől távol, vagy bekerített részlet mellett jó helyen van.

A pályaszerkesztőben: *Térkép · Utak és kisvasút · Vadgazdálkodás* (`WorldScenario.GameFixtures`). Ott ingyenes, és a csempén álló fákat a
játék eltávolítja. Kód: `GameFixture`, `ForestryLogistics.GameFixtures`, `GameFixtureRenderer`. Teszt: `GameFixtureTests`.

## Csemeték az ültetésnél

A képet a `Terrain.Plantations` rajzolja, a szimulációt nem változtatja meg.

- Az ültetés utáni negyedévben a terület sarkán egy láda csemete áll az ültetett fafajból, mellette egy szabadgyökerű köteg.
- A megápolt lombos ültetvényben minden harmadik fa védőcsövet kap, amíg suhángkorú. Bekerített részletben nincs cső. A cső az ápolás
  jele: a vadkárt ma csak a kerítés csökkenti.
