# A tölgyes fuvarútjának fenntartása

A 8×6-os tölgyes mentett, 0%-os makadámútján az 50% alatt javító stratégia **szárazon a harmadik, esőben az ötödik 25 m³-es tétel után** fordult nyereségbe a javítás nélküli fuvarhoz képest. Az előny mindkét esetben megmaradt a 200 m³-es vizsgálat végéig. A mérés a leszállított térfogat függvényében mutat megtérülést, a géppark és a kiszolgálási rend végig azonos.

## Mit lehet hangolni az editorban?

A **Számok** oldal burkolatmátrixában a makadám száraz romlási együtthatója 0,10-ről 0,02-re, az esőintenzitással szorzott együtthatója 1,60-ról 0,21-re változott. A szerkeszthető útromlási gráf továbbra is figyelembe veszi a nedvességet. A tömegfüggő áthaladási kopás is működik. A javítási díj közös alapértéke az építési ár 0,5%-a teljes kárnál, az előző érték 80% volt. A díj burkolati egységárral és csempénként a tényleges sérüléssel arányos. A vizsgált négy, teljesen leromlott csempe javítása így 640 helyett 4 eFt. Ez játékegyensúlyi beállítás.

## Összehasonlítás az eredeti mentés útállapotán

| Időjárás | Eljárás | Javítások | Záró állapot (%) | Rakott forwarder / teherautó (l) | Ciklusidő összesen (s) | Útjavítás (eFt) | Teljes költség (eFt) | Megtakarítás (eFt) |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| Száraz | Javítás nélkül | 0 | 0,0 | 149,837 / 1,425 | 1592,50 | 0,00 | 2417,86 | 0,00 |
| Száraz | Egyszer, munkakezdéskor | 1 | 72,1 | 149,838 / 1,338 | 1590,27 | 4,00 | 2408,46 | 9,40 |
| Száraz | Egyszer, az első teherautó indításakor | 1 | 75,2 | 149,838 / 1,335 | 1590,23 | 4,00 | 2408,44 | 9,42 |
| Száraz | Tételkezdéskor, 50% alatt | 1 | 72,1 | 149,838 / 1,338 | 1590,27 | 4,00 | 2408,46 | 9,40 |
| Esős | Javítás nélkül | 0 | 0,0 | 149,897 / 1,425 | 1592,50 | 0,00 | 2417,93 | 0,00 |
| Esős | Egyszer, munkakezdéskor | 1 | 0,0 | 149,897 / 1,393 | 1591,77 | 4,00 | 2418,50 | -0,57 |
| Esős | Egyszer, az első teherautó indításakor | 1 | 0,0 | 149,897 / 1,382 | 1591,47 | 4,00 | 2416,82 | 1,11 |
| Esős | Tételkezdéskor, 50% alatt | 3 | 65,4 | 149,897 / 1,354 | 1590,73 | 8,18 | 2415,99 | 1,94 |

## Megtérülés a kezdeti útállapot függvényében

Az első előnyhöz tartozó mennyiség az első olyan lezárt tétel, amelynél a javítással együtt számolt összköltség kisebb a megfelelő kontrollénál. A tartós előny oszlopa az első olyan tételt adja meg, amelytől kezdve ez minden további mérési ponton is teljesült. A „—” jel 200 m³-ig elmaradó megtérülést jelent.

| Kezdeti állapot | Időjárás | Javítás időpontja | Első előny (m³) | Tartós előny 200 m³-ig (m³) | Megtakarítás 200 m³-nél (eFt) |
|---:|---|---|---:|---:|---:|
| 0% | Száraz | Egyszer, munkakezdéskor | 75 | 75 | 9,40 |
| 0% | Száraz | Egyszer, az első teherautó indításakor | 75 | 75 | 9,42 |
| 0% | Száraz | Tételkezdéskor, 50% alatt | 75 | 75 | 9,40 |
| 0% | Esős | Egyszer, munkakezdéskor | — | — | -0,57 |
| 0% | Esős | Egyszer, az első teherautó indításakor | 75 | 75 | 1,11 |
| 0% | Esős | Tételkezdéskor, 50% alatt | 125 | 125 | 1,94 |
| 50% | Száraz | Egyszer, munkakezdéskor | 50 | 50 | 11,09 |
| 50% | Száraz | Egyszer, az első teherautó indításakor | 50 | 50 | 10,99 |
| 50% | Száraz | Tételkezdéskor, 50% alatt | 75 | 75 | 9,35 |
| 50% | Esős | Egyszer, munkakezdéskor | 50 | 50 | 1,36 |
| 50% | Esős | Egyszer, az első teherautó indításakor | 50 | 50 | 2,40 |
| 50% | Esős | Tételkezdéskor, 50% alatt | 75 | 75 | 1,57 |
| 80% | Száraz | Egyszer, munkakezdéskor | — | — | -0,71 |
| 80% | Száraz | Egyszer, az első teherautó indításakor | — | — | -0,81 |
| 80% | Száraz | Tételkezdéskor, 50% alatt | — | — | 0,00 |
| 80% | Esős | Egyszer, munkakezdéskor | 50 | 50 | 0,89 |
| 80% | Esős | Egyszer, az első teherautó indításakor | 50 | 50 | 1,92 |
| 80% | Esős | Tételkezdéskor, 50% alatt | 100 | 100 | 2,47 |

## Forgalomsűrűség azonos időtávon

A nyolc kiegészítő futás mindegyike 1680 szimulációs másodpercig tartott. Ritka forgalomnál a két tétel a 0. és a 800. másodpercben indult. Sűrű forgalomnál a telephelyére visszaért, szervizelt gép rögtön megkapta a következő tételt. A közös záróidőpontig a gépek az utolsó fuvar után a telephelyen vártak. A számok a mentett 0%-os útállapotra és az 50% alatt javító eljárásra vonatkoznak.

| Időjárás | 25 m³-es tételek | Javítás nélkül (eFt) | Karbantartva (eFt) | Megtakarítás (eFt) |
|---|---:|---:|---:|---:|
| Száraz | 2 | 1002,86 | 1003,50 | -0,64 |
| Száraz | 8 | 2417,86 | 2408,46 | 9,40 |
| Esős | 2 | 1002,87 | 1006,30 | -3,43 |
| Esős | 8 | 2417,93 | 2415,99 | 1,94 |

## Mérési feltételek

Minden futás a 8×6-os tölgyes ugyanazon 45 éves mentéséből indult. A mentett útállapot 0%, a másik két kezdeti érték érzékenységi próba. A régi mentés saját hangolásában csak a három kiválasztott paramétert cseréli le a mérőprogram az aktuális alapértékre. A száraz ág csapadéka nulla, az esős ág előírt csúcsintenzitása 20 mm/környezeti óra. Az 50%-os küszöböt az új tétel kezdetén ellenőriztük a szakasz négy csempéjének átlagán.

Minden alkalommal 25 m³ tölgy került az erdei sarangra. A rakott forwarder a 135–134–133–132–131 közelítőnyomon szállított az út mellé, majd a rönkszállító a 146–162–178–194 makadámszakaszon vitte a fát a malomhoz. A nyolc tétel mindegyikénél megvártuk a hazatérést és a szervizt. A teljes költség a könyvelt gépüzem, a szerviz és meghibásodások, a közelítőnyom és a közút javításának összege. A korábban felmerült erdőnevelési és kitermelési költség az összes döntésnél közös. Az idő szimulációs másodpercben értendő. A mérés felbontása 25 m³.

A repó gyökeréből a Release build után a következő parancsok reprodukálják a 24 futást. A JSON-fájlokban minden lezárt tétel külön elszámolást kap.

```sh
dotnet ForesTycoon/bin/Release/net8.0/ForesTycoon.dll --oak-road-maintenance artifacts/oak-transport/8x6 artifacts/oak-road-calibrated dry --current-road-rules
dotnet ForesTycoon/bin/Release/net8.0/ForesTycoon.dll --oak-road-maintenance artifacts/oak-transport/8x6 artifacts/oak-road-calibrated rain --current-road-rules
```


Az azonos időtávú próbák futtatása:

```sh
dotnet ForesTycoon/bin/Release/net8.0/ForesTycoon.dll --oak-road-traffic-density artifacts/oak-transport/8x6 artifacts/oak-road-calibrated/density dry
dotnet ForesTycoon/bin/Release/net8.0/ForesTycoon.dll --oak-road-traffic-density artifacts/oak-transport/8x6 artifacts/oak-road-calibrated/density rain
```

## Játékos által kijelölt automatikus útfenntartás

Az Építés eszköztár naptár ikonjával válaszd az **Automatikus útfenntartás** eszközt. Húzd az egeret két közúti csempe között. Az előnézet a hálózaton a legkevesebb csempéből álló összefüggő szakaszt követi. Elágazásnál köztes végponttal több részletben is kijelölhető a kívánt út. A **Kijelölés megszüntetése** kapcsolóval ugyanígy vehető ki egy szakasz. A mentés a kijelölést és a csempék forgalmi előzményeit is tárolja.

A szabályműhelyben az **Utak és nyomok → Útjavítás és automatikus útfenntartás** alatt két gráf vezérli a döntést. Az alapbeállítás egy áthaladáskor a rakományhányaddal növeli az adott csempe forgalmi mutatóját. A korábbi forgalom súlya három erdőév alatt feleződik. A javításhoz 50% fölötti kár és 1,4 fölötti forgalmi érték kell. Az eső minden mm/h-ja 0,0125-tel emeli a forgalmi küszöböt. A javítást a motor az áthaladás kopásának elszámolása után végzi el, a kézi javítás díjszabásával és hitelkeretével.

Azonos 8×6-os mentés, négy kijelölt makadámcsempe, kezdetben 0%-os útállapot, 1680 szimulációs másodperc. A teljes költségben a gépek üzeme és szervize, az út és a közelítőnyom javítása szerepel. A javítások száma egyes csempékre vonatkozik.

| Időjárás | Malomba érkezett | Csempejavítás | Útjavítás (eFt) | Teljes költség automatikával (eFt) | Teljes költség fenntartás nélkül (eFt) | Megtakarítás (eFt) |
|---|---:|---:|---:|---:|---:|---:|
| Száraz | 50 m³ | 0 | 0,00 | 1002,86 | 1002,86 | 0,00 |
| Esős | 50 m³ | 0 | 0,00 | 1002,87 | 1002,87 | 0,00 |
| Száraz | 200 m³ | 3 | 3,00 | 2414,05 | 2417,86 | 3,82 |
| Esős | 200 m³ | 9 | 6,12 | 2417,25 | 2417,93 | 0,68 |

A sűrű sorozatban az első beavatkozás mindkét időjárásnál a második 25 m³-es tétel alatt történt. Esőben az ötödik és a nyolcadik tételnél ismét javítás kellett. A korábban vizsgált, minden tétel indításakor ellenőrzött 50%-os szakaszküszöb sűrű forgalomnál kedvezőbb volt, ritka forgalomnál többletköltséget okozott. Az automatikához a játékosnak elegendő egyszer kijelölnie az utat. A fenti két forgalomsűrűségi parancs az Automatic változatot is futtatja.

## Az automatikus döntés újrahangolása

A jármű minden áthaladása legalább 0,65 egységgel növeli a forgalmi mutatót. Teljes terhelésnél ez 1 egység. A korábbi forgalom súlya három erdőév alatt feleződik. A javítás 60% fölötti kár és 2,05 + 0,003 × esőintenzitás fölötti forgalom esetén indul. Mindkét gráf az editorban szerkeszthető. Az új alapértékek az alap-szabályprojektet használó pályákon érvényesülnek. A saját szabálygráfokat tartalmazó mentések a mentett beállításokat használják.

Ugyanazon a 8×6-os tölgyesen, azonos 1680 másodperces időtávon a következő teljes költségeket mértük. A visszaméréshez a korábbi két forgalomsűrűségi parancs kimeneti könyvtára legyen `artifacts/oak-road-automatic-retuned`. A korábbi automatika kontrollját az `artifacts/oak-road-automatic` könyvtár tartalmazza.

| Időjárás | Malomba érkezett (m³) | Csempejavítás | Javítás (eFt) | Fenntartás nélkül (eFt) | Régi automatika (eFt) | Új automatika (eFt) | Megtakarítás fenntartás nélkülhöz képest (eFt) |
|---|---:|---:|---:|---:|---:|---:|---:|
| Száraz | 50 | 0 | 0,00 | 1002,86 | 1002,86 | 1002,86 | 0,00 |
| Száraz | 200 | 4 | 4,00 | 2417,86 | 2414,05 | 2410,83 | 7,03 |
| Esős | 50 | 0 | 0,00 | 1002,87 | 1002,87 | 1002,87 | 0,00 |
| Esős | 200 | 8 | 6,76 | 2417,93 | 2417,25 | 2415,32 | 2,62 |
