# Napalapú idő, valós idejű animációk – terv

## Cél és miért
Most a gép órája a valós idő negyedével jár (`ForestCalendar.OperationalPace = 0.25`). Ezért minden animáció lassított felvételnek hat: a fák lengése, a szél, a víz, a tűz és a füst. A gépeket és a vadakat egy ×4-es szorzó (`VehicleTimeScale`, `wildlife.timeScale`) hozza vissza valós sebességre. A fák kidőlése az erdőidőhöz kötött, így 300×-on animáció nélkül, azonnal dőlnek el.

A felhasználó a Transport Tycoon időmodelljét kéri: a nap fix hosszú, a naptár napokban lép, a gyorsítás csak a dátumot hajtja, a mozgás és az animáció mindig valós sebességű.

## Célok
- **1× legyen a Transport Tycoon tempója:** egy nap kb. 2,5 s, egy erdőév 15 valós perc. (Az `EcologyTime` megjegyzése szerint ez ma a 4×.)
- **Gyorsítás csak a naptárra hat:** a 2×–300× csak az erdőidőt gyorsítja (növekedés, évszak, időjárás-esemény). A gépek, a vadak és minden animáció ugyanolyan sebességgel mozog.
- **Valós idejű animációk:** szünetben megállnak.
- **Valós idejű kidőlés:** kb. 1,2 s alatt dől le a fa, a naptár sebességétől függetlenül.
- **Dátum a HUD-on:** a meglévő `ForestWorkCalendar` napját, hónapját és évét mutatja, nem a szorzót.

## Nem célok
- Nem módosulnak a gépek és a vadak szorzói, sem a jelenetfájlok (nincs adatmigráció).
- Nem jön új naptár (365 napos év vagy szökőév). A meglévő 360 napos naptár marad.

## Anti-célok
- Megtört determinizmus vagy olvashatatlan régi mentések.
- Mérhető FPS-esés.

## Megközelítések
1. (elvetve) **A gép órája valós időben jár, a ×4-es szorzók 1-re váltanak.** Négyszer annyi szimulációs lépés futna másodpercenként, és a jelenetfájlokban tárolt szorzókat migrálni kellene.
2. **A szimulációs lépések maradnak, az új világ erdőéve 900 helyett 225 erdő-másodperc, és a látvány saját valós órát kap.** ← **Ezt választom.** (A jóváhagyás után módosítottam.) A gépi óra negyed tempójával 225 erdő-másodperc 900 valós másodperc, vagyis 1×-en egy év 15 perc, egy nap 2,5 s. A gépek és a vadak már ma is valós sebességgel mozognak a ×4-es szorzó miatt. Nincs plusz CPU-költség és nincs adatmigráció. A régi mentések a saját `ForestYearSeconds`-ukkal (900) töltődnek be, és bitre ugyanúgy játszódnak vissza. A 225-ös érték a megengedett tartományon (120–3600) belül van, és a rendszer korábban 120-szal is futott.
3. (elvetve) **Csak az animációs óra válik le, az év marad 900.** Ekkor 1×-en továbbra is egy óra egy év, ami nem a Transport Tycoon tempója.

## Felépítés (döntések)
- **Tempó:** az `EcologyTime.DefaultGameSecondsPerYear` értéke 900-ról 225-re vált. A naptársebesség (1×–300×) jelentése nem változik: az erdőidőt szorozza.
- **Animációs óra:** `AnimationSeconds = SimulationTimeSeconds / OperationalPace`. Ez valós idejű, szünetben megáll, és nem függ a naptársebességtől. Ez hajtja az időjárás-látványt, a széllökéseket, a lengést és a részecskéket. A víz már most valós időt (`TotalTimeSeconds`) használ.
- **Kidőlés:** a shader új uniformot kap (`forest_fall_years`), amely az 1,2 valós másodpercnek megfelelő erdőév-hossz a mostani naptársebességen. A `forestFallAngle` ezzel oszt a 0,004 helyett. Shortcut: ha kidőlés közben vált a sebesség, a dőlés ugrik egyet.
- **HUD:** az időválasztó mellett megjelenik a meglévő dátumformátum („3. év május 14.”, a Lodge-ból), és a „1 erdőév = … perc” sor az új tempót mutatja.

## A megvalósítóra bízva
- A pontos kidőlési idő és a dátum formátuma.
- Ha a 225-ös év miatt hangolt tesztek elcsúsznak, azokat a tesztek világához kell rögzíteni (900), ne a szabályokat igazítsuk.
