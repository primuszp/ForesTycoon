# Két ütem: folyamatos mozgás, pontos napi szabálylépés – terv

## Cél és miért
A felhasználó Transport Tycoon-szerű időmodellt kér. Három dolog kell egyszerre:
- a mozgás és az animáció mindig folyamatos legyen,
- a szabályok pontosan, kihagyás nélkül fussanak le,
- egy erdő felnövése játék közben látható legyen.

Ma 300×-on egy operatív lépés kb. 1 s munka. A lépésidő 1×-en 4 ms. A különbség oka, hogy a teljes szabálymotor fél erdő-másodpercenként fut, egyszer kb. 40 ms alatt, és 300×-on ez lépésenként 20 futást jelent. A gépek és a szarvasok addig állnak, amíg ez a munka el nem készül.

## Célok
- **Sebességfokozatok:** 1×, 4×, 16× és 48× (a felület „évtizedek” néven mutatja). A 300× megszűnik.

  | Fokozat | 1 év | 1 évszak |
  |---|---|---|
  | 1× | 15 perc | – |
  | 48× | ~20 s | ~5 s |

- **Mozgás:** a gépek, a vadak, a jármű- és vaddinamika minden operatív lépésben fut. Az erdőmunka sosem tartja vissza.
- **Napi lépés:** az erdő, a víz, az időjárás és a szabályok napokban lépnek. Minden nap lefut, kihagyás és összevonás nélkül.
- **Lemaradás:** ha a napi munka lemarad a kért sebességtől, a dátum lassabban halad, de nem akad. A HUD mutatja, ha a tényleges sebesség kisebb a kértnél.

## Nem célok
- A szabálymotor gyorsítása, például több szálon.
- Új naptár. Marad a 360 napos év, és egy nap = év / 360 erdő-másodperc.

## Anti-célok
- Akadó vagy megálló mozgás bármelyik fokozaton.
- Kihagyott vagy összevont szabálylépés.
- Gépfüggő eredmény: ugyanazok a parancsok ugyanazt a világot adják.
- Olvashatatlan régi mentés.

## Megközelítések
1. **Két külön ütem.** ← **Ezt választotta a felhasználó.**
   - Az operatív lépés (30/s szimulációs idő, `OperationalPace` 0,25) csak a mozgást és a gépeket futtatja.
   - Az erdőmunka külön, folytatható munkafolyamat. Minden operatív lépésben fix számú munkaegységet kap, és ennyit halad előre.
   - Egy nap csak akkor kerül be a világba, amikor teljesen lefutott, mindig egy lépéshatáron.
2. Csak a fokozatok cseréje a mai modellben. 48×-on egy lépés így is ~3 nap munka lenne, ezért terhelésnél a mozgás továbbra is megakadna.
3. Párhuzamos szabálymotor. Nagy munka, és az évszakok miatt 48× fölé úgysem kell menni.

## Felépítés (döntések)
- **Napi lépés:**
  - A `RuleStepSeconds` (0,5) helyére a nap lép: `ForestYearSeconds / 360`.
  - Egy nap sorrendje: ökológia (víz, erdő), majd a szabálylépés, majd az útidőjárás. Ez a mai sorrend, csak naphoz igazítva.
- **Naptár-adósság:**
  - Minden operatív lépés `fixedDelta × kért sebesség` erdő-másodpercet tesz az adósságba.
  - Az erdőfolyam egész napokat vesz ki belőle.
  - Ha az adósság egy bizonyos határ fölé nő, a további növekedés elvész. Ilyenkor a dátum lassabb, de a kimaradt idő nem halmozódik fel.
- **Determinizmus:**
  - Az erdőfolyam lépésenkénti kerete munkaegységben van megadva, nem ezredmásodpercben. Ezért az, hogy egy nap melyik lépéshatáron kerül be, nem függ a gép gyorsaságától.
  - A keret a kért sebességből számolódik. Úgy kell beállítani, hogy 48× ezen a gépen (RTX 5060-as profil) képkockánként kb. 7 ms-ból elférjen.
  - Lassabb gépen a képkocka nő, a lépésütem nem változik.
- **Mentés:**
  - A félig kész nap nem kerül mentésbe. Mentés előtt a folyamat befejezi az aktuális napot, mintha egy ellenőrzőpont-határ lenne.
  - Az adósság mentésbe kerül.
  - A régi mentés sebessége a legközelebbi új fokozatra igazodik, 300 → 48.
- **Animáció:** az eddigi valós animációs óra marad, az `AnimationClock` frame-alapú. A kidőlés (`ForestFall`) a tényleges, nem a kért sebességgel számol.
- **HUD:** az időválasztó a 4 fokozatot mutatja. Ha lemarad, ezt írja ki: „tényleges ~N×”.

## A megvalósítóra bízva
- A munkaegység-keret pontos értéke fokozatonként, mért adatból.
- Az adósság felső határa.
- Hogy a követett fa (`EffectiveCalendarSpeed` = 1) a keretet vagy a kért sebességet állítja-e.
- A meglévő 300×-ra és `RuleStepSeconds`-ra írt tesztek: az elvárásukat erdőidőben kell megtartani, nem a lépésszámban.
