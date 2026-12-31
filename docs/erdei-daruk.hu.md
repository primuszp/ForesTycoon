# Erdei gépek és a rönk megfogása

A vonszoló alapmodellje a saját **Timberjack**, csörlős vonszoló, daru nélkül (`timberjack-winch.glb`; rajzolja az `OwnSkidder`). A gép a
középső csuklójánál törik, a csörlődob a kiengedett kötéllel együtt forog. A vásárolt, darus traktor a szerkesztő gépmodell-kötésénél
továbbra is választható (`Assets/Licensed/skidder.glb`).

### A csörlős vonszoló munkarendje

Egy kattintás elég: a vonszoló a kijelölt vágásba megy, a brigádja (favágó, kötöző, rakodómunkás) vele utazik, és magától dolgozik.

1. **Odaút.** A meglévő közelítőnyomon megy; ha nincs, maga tör utat, és jobban letapossa a talajt. Az útról tolatva áll be, hogy a csörlő
   a fa felé nézzen. Egy nyomon egyszerre egy vonszoló jár, a másik az úton várja meg.
2. **Döntés, gallyazás.** A favágó a géphez közeli jelölt fákkal kezdi, a gépútra és emberre nem dönt. Két rakománynyi szálfánál többet nem készít elő.
3. **Bekötés, csörlőzés.** A kötöző kihúzza a kötelet, sorban beköti a szálfákat, félreáll, aztán a dob behúzza őket.
4. **Vonszolás.** A szálfák egészben mennek a rakodóra (legfeljebb 7 m³, egy ennél nagyobb törzs egyedül). A gép új rakodót a nyom
   torkolatától legalább három csempére nyit, hogy a szálfák egyenesbe álljanak mögötte.
5. **Lerakás, darabolás.** A rakodómunkás leoldja, ötméteres rönkökre vágja és a rakásra gurítja a fát, közben a gép visszamegy.
   Amíg feldarabolatlan szálfa fekszik a rakodón, a következő rakomány a vágásban vár.
6. **Továbbállás.** Ha a kötél hatótávján belül elfogyott a fa, a brigád felszáll, és a gép a következő helyre megy; a végén haza.

A szimuláció: `SkidderCrew.cs`, `ForestryLogistics.SkidderPlan.cs`, `.CrewWalk.cs`, `.CrewFelling.cs`, `.Winching.cs`, `.CrewLanding.cs`.
Az embereket a `CrewRenderer` rajzolja; 12 képpontnál kisebb alakot nem. Hangolható: `SkidderCapacity`, `SkidderHourCost`, `SkidderHandling`
(a brigád tempója), `SkidderRope` (a kötél hossza).

### Drótkötél és vonszolt szálfák (`WinchLoad`)

- Minden szálfához külön kötél megy. A kötél csak húzni tud: feszesen egyenes, lazán belóg és a földre fekszik.
- A szálfa merev, vékonyodó rúd súllyal, talajsúrlódással (0,55); ütközik a többivel, az álló fákkal és a gép hátlapjával.
- A kötél csak megjelenítés: hogy melyik fa hol van, a szimuláció mondja meg, ezért a kötél nem mentődik.
  Ha a gép egy ideig nem látszik, a rakomány a szimulált helyéről indul újra.

### Rönkvonszoló pálya

A megrakott vonszoló a közelítő nyomon a keréknyomok között barázdát húz (`TerrainMap.GetSkidTrailDrag`). Teli rakománnyal egy áthaladás a
hiányzó rész 15%-át adja hozzá. Mentődik, és a keréknyommal arányosan gyógyul. Csak látvány, a haladást nem lassítja.

## Mit követ a játék?

A szerkesztőben választható darus traktor a köteg mellé áll, leengedi a nyitott markolót, zárja a pofákat, majd a rönkök egyik végét emeli. Menet közben a másik végük a talajon csúszik. Ezt a munkasorrendet az [OSHA vonszolási bemutatója](https://www.osha.gov/etools/logging/mechanical-operations/grapple-skidder) és a [Guyana Forestry Commission útmutatója](https://forestry.gov.gy/wp-content/uploads/2018/03/Final-Guideline-For-Large-Concession.pdf#page=121) írja le.

A forwarder a rönköt a közepénél fogja meg, felemeli a rakoncák fölé, majd a rakfelületre süllyeszti. A forgató a fával együtt fordul. A kezelő a gémrészeket összehangolva mozgatja, hogy a markoló fokozatosan gyorsuljon és lassuljon. [BC Forest Safety Council, 43–48. oldal](https://www.bcforestsafe.org/wp-content/uploads/2021/03/WinchAssistForwarderBMP_compressed-compressed.pdf#page=43) · [John Deere, Intelligent Boom Control](https://www.deere.com/assets/pdfs/common/products/forestry-intelligent-boom-control.pdf)

A processzor függőlegesen fog rá a törzsre, döntéskor a fej a törzzsel billen. A feldolgozáskor a görgők húzzák át a törzset a késeken. [Komatsu Forest, C123](https://www.komatsuforest.com/media/newsroom/the-new-komatsu-c123--productive-and-profitable)

## A játék beállításai

A gép saját modelljéből származnak a csuklók helyei és a gémtagok hosszai. A pofák szögét a rönk átmérője, kötegnél a köteg szélessége adja. A traktor a végétől 35 cm-re fogja a rönköt, a 70 cm-nél rövidebb darabot középen. A fogási pont, a rakoncák fölötti 4,45 méteres célmagasság és a pofák illesztése a játék modelljeire választott értékek.

Alaptempónál a forwarder 4 másodperc alatt mozgat egy rönköt. A játék sűríti az időt. Egy [terepi vizsgálatban](https://www.mdpi.com/1999-4907/13/3/384) a forwarder átlagos rakodási ciklusa 16,6 másodperc volt. A zárás a játékbeli ciklus 32%-ánál fejeződik be. A markoló a lerakás után nyit, és 77%-nál engedi el teljesen a fát. A szerkesztett szabályok és a munkakörülmények módosíthatják az időzítést.

## Ellenőrzés

A mozgásszerkesztőben a **Forwarder** fel- és lerakodása, a **Vonszoló** bekötése és csörlőzése, illetve lerakása és darabolása külön visszajátszható. A **Processzor** döntési próbája a teljes törzs mozgását mutatja. A modellfájlokat igénylő tesztekhez a tartalomkönyvtárnak elérhetőnek kell lennie.

```sh
dotnet test ForesTycoon.Tests -c Release --filter 'FullyQualifiedName~ForwarderCraneTests|FullyQualifiedName~TimberCollisionTests'
dotnet run --project ForesTycoon.Diagnostics -c Release -- --forwarder-loading-preview artifacts/grapple/roadside
```
