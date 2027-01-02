# Fák kezdő méretgörbéi – 2026-10-16

A korábbi természetes erdőmegújulás commitja: `b12be1e`.
A mostani átállításban minden létrehozott fa fizikai kezdő méretét a projekt
három közös válaszgráfja adja. A régi `ForestTreeGrowth.Initial` képleteit
eltávolítottuk; a megmaradt, azonos nevű adapter csak a fafaj adatait adja át
a közös gráffuttatónak és az eredményt méterben tárolja.

| Gráf | Eredmény | Korábbi gráfok olvasható eredménye |
| --- | --- | --- |
| `forest.initialHeight` | Kezdő magasság, m | Nincs |
| `forest.initialDiameter` | Kezdő törzsátmérő, m | `initial.height` |
| `forest.initialCrown` | Kezdő koronasugár, m | `initial.height`, `initial.diameter` |

A kiértékelés sorrendje magasság → átmérő → korona. Önmaga vagy egy későbbi
kimenet nem olvasható; nincs ciklikus kiértékelés. A korona saját összefüggéssel
követheti a valóban kiértékelt magasságot vagy átmérőt. A nulla kimenet
nulla méretet ad, nem kapcsol vissza beégetett minimumot vagy tartalék képletet.
A biztonsági kimeneti tartományok: 0–1000 m magasság és koronasugár, 0–100 m átmérő.

## Közös szerkesztő és felfedezett források

Mindhárom gráf a Szabályok közös listájából nyílik. Ugyanaz a forrásválasztó,
csomópont-, kapcsolat-, művelet- és görbeépítés használható, mint a többi
ökológiai válasznál. Képletírás nem szükséges. A konstansok számmal vagy
csúszkával szerkeszthetők. Nincs új külön méretgörbe-panel.

Az objektumokat és kijelzett mezőneveket a `TreeInitialSizeSchema.cs` annotált
interfészeiből fedezi fel a meglévő rendszer:

- **Új fa:** `tree.age` (az egyed kezdő életkora), `tree.random` (0 ≤ seedelt
  érték < 1), `tree.scale` (a játékban 1), `tree.planted` (ültetett fa: 1;
  generált, festett vagy természetes újulat: 0).
- **Fafaj:** `species.matureAge`, `species.matureHeight`, `species.matureDiameter`,
  `species.crownRatio`.
- **Kezdő méretek:** `initial.height`, `initial.diameter`, a fenti függőségi korláttal.

Az alapgráfok megőrzik a korábbi életkorfüggő méretburkolat alakját. A magasság és
az átmérő életkori telítődése, a kezdő méretarányok és a méretbeli változatosság
0,88 + seedelt érték × 0,24 szorzója most csomópontokként látható. A korona
alapgráfja a 0,15 m-es minimum és a magasság × faj-koronaarány nagyobbikát adja.
Ezek szerkeszthető kezdő projektadatok; játék közben a mentett gráf fut.

A gráfok bármelyikét lecserélheted egyetlen forrásra vagy állandóra. Például
az ültetett jelzővel külön kezdő méretet adhatsz az ültetett és a természetes
fáknak; a koronasugarat közvetlenül az átmérőre is kötheted.

## Mely útvonalakon fut?

A generált erdő, a teljes és helyi erdőfestés, a játékosi egyedi és területi
ültetés, valamint a természetes újulat a világ tényleges projektprogramját
adja át a közös `ForestTreeStore.CreateWork` létrehozási mechanizmusnak.
A szinkron és a háttérben készülő pályagenerálás is ugyanazokat a gráfokat kapja.
A diagnosztikai mintafák azonos alapgráfokat használnak, önálló képletük nincs.

A gráfcsere **nem méretezi át a már élő vagy mentett fákat**. A létrehozott
méret, faazonosító, seed és időhorgony továbbra is a checkpoint része.
A későbbi növekedést a külön, már gráfos `forest.growth` szabály adja.

A helyválasztás, a seed, a generált egyedek kezdő koreltérése, az induló állomány
létszáma és az ültetvény 6×6-os elrendezése változatlan mechanizmus/adat.
Az újulat létszámát a korábbi `forest.seedlingCount` gráf adja. Ezeket nem
számítjuk újra a méretgráfokban. A kezdő életkorok kiosztásának és az induló
állomány létszámának általános gráfosítása nem része ennek a lépésnek.

## Szeletelt létrehozás és helyes publikálás

A létrehozási helyek feltöltése, a rendezés egy-egy külső lépése és minden új
fa kiértékelése külön determinisztikus munkaegység. A rács és az egy csempén
létrehozható újulat 128 egyedes felső határa korlátos; az egy gráfra jutó 256
csomópontos határ is megmaradt. A rácspuffer `ArrayPool<int>`-ből jön,
`finally` ágban visszakerül, és csak a tényleges rácsméretet járjuk be.
Így a finomabb szeleteléshez nem kell minden csempén új rácstömböt foglalni.

A generálás, festés és újulat közvetlenül a létrehozás iterátorát fogyasztja.
Az ültetés `PlantCoreWork` / `PlantInAreaWork` útvonalon folytatható;
a területültetési parancs is ezt futtatja. A szinkron `Create`, `Plant` és
`PlantInArea` adapterek a diagnosztikai/tesztelési felhasználást szolgálják,
nem az interaktív parancs új korlátlan befejező ágai.

A részben létrehozott világ vagy parancs nem publikálható mentésként.
Az `AtTickBoundary` mentési kérés a teljes logikai művelethatárra vár, és nem
meríti ki korlátlan munkával az iterátort. A párhuzamos generálás leállításakor
az iterátor eldobása visszaadja a bérelt puffert, a korábbi élő világ megmarad.
A sorsolás csak a seedből és a stabil egyedazonosítóból készül, nem a munkaszeletek
időzítéséből. A futtató `forestycoon-simulation/2026-10-16.9`.

## Jelenetek és ellenőrzések

A `TreeInitialSizeGraphTests` a tényleges projektgráfok hatását vizsgálja a
festés, ültetés, újulat és pályagenerálás során. Ellenőrzi a kimeneti függőségeket,
a nulla méret natív visszahelyettesítés nélküli működését, az ültetett jelzőt,
a 128 egyedes szeletelt létrehozást és seedazonosságot, a mentett egyedeket,
a meglévő fák méretének megőrzését, az ültetési parancs közben kért mentést,
a hónaphatárt és a parancsnaplós visszajátszást. A fajkatalógus minden fajra
ellenőrzi az alapgráf monoton méretburkolatát. A közös névteszt az új források
objektum- és mezőneveit is ellenőrzi.
