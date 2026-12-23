# Hangok és háttérzene – terv

Állapot: a felhasználó egyben kérte a tervet és a megvalósítást. Előzmény: [külső tartalomkönyvtár](2026-12-23-kulso-tartalomkonyvtar-design.md), 4. és 6. szakasz.

## Cél

- A játék eseményeihez, műveleteihez és járműveihez hang tartozzon, amelyet az editorban bárki átköthet.
- A háttérzene hangulatonkénti lejátszási listákból szóljon, és kövesse, mi történik a birtokon.
- Hangcsomag vagy hangeszköz nélkül a játék ugyanúgy induljon, csak némán.

Nem cél: MP3/OGG olvasása, a hangfájlok szerkesztése vagy a repóba másolása.

## Megközelítések

1. **Kötések a projektben, alapértékek a kódban (választott).** A projekt csak az eltérést tárolja, a játék és az editor ugyanazt az adatot olvassa. Régi projektek és mentések maguktól megkapják az új hangokat.
2. Külön hangleíró fájl a hangkönyvtárban. Projektek között közös lenne, de kimaradna a visszavonásból és a mentésekből.
3. A hangok szabályként kötve a szabálygráfban. A legrugalmasabb, de a hang nem módosíthatja a szimulációt, és ember számára nehezebb.

## Zene

| Sorrend | Hangulat | Mikor | Kiinduló számok |
|---|---|---|---|
| 1 | Dráma | erdőtűz, vagy a vihar tömegesen dönti a fát | Jungle_Discovery, Rainforest_Groove |
| 2 | Vihar | viharos idő | Hidden_Jungle_Sanctuary |
| 3 | Eső | legalább 0,5 mm/h eső | Golden_Hour_Woodland, Hidden_Jungle_Sanctuary |
| 4 | Tavasz | évszak | High_Meadow_Winds, Summit_Dawn |
| 4 | Nyár | évszak | High_Trails_and_Open_Skies, Higher_Horizons, Jungle_Vibes |
| 4 | Ősz | évszak | Golden_Hour_Woodland, Campfire_Dusk |
| 4 | Tél | évszak | Campfire_Dusk, Summit_Dawn |

- Mindig a legelső érvényes, nem üres hangulat szól. Üres vagy kikapcsolt listánál a következő érvényes jön.
- A kiosztás mért adatokon alapul (hangerő, becsült tempó, becsült hangnem), nem meghallgatáson. A csomagban nincs kifejezetten drámai vagy szomorú szám.
- Hangulatváltás: az új hangulatnak 4 másodpercig fenn kell állnia, és a szóló szám legalább 30 másodpercet kap. A dráma ezt nem várja meg. Áttűnés 4 s, számok közti szünet 15 s; mind állítható.
- A számok hangerejét a betöltő egy szintre hozza, mert 5 dB eltérés van köztük.
- A beolvasás háttérszálon fut, a lejátszás fél másodperces darabokból áll, hogy a kép ne akadjon meg.

## Események

Egyszeri hangok: egy eseményhez több változat köthető, ezekből véletlenszerűen szól egy. Állítható a hangerő és a két megszólalás közti legkisebb idő. A helyhez kötött hang a kamerától távolodva halkul.

- **Műveletek:** gombnyomás, elutasítás, ültetés, kijelölt vágás, építés, út, terepmunka, új jármű.
- **Birtok:** faszállítmány a malomban, küldetés teljesült vagy lejárt, évszakváltás, figyelmeztetés.
- **Járművek:** meghibásodás, vonat indulása.
- **Erdő:** fa dől a harveszternél, vihar töri a fát, tűz keletkezik, a tűz kialszik, áradás.

A folyamatos géphangok köre bővül: vonat, tűzoltóautó, dolgozó üzem és égő erdő. A csomagban nincs motorhang, ezekhez a saját `estate` hangok maradnak.

## Editor: „Hangok és zene” oldal

Bal oldalt minden hangulat, esemény, jármű és környezeti hang egy listában, keresővel. Jobb oldalt a kiválasztott elem be- és kikapcsolása, hangereje és fájljai: meghallgatás, sorrend, törlés, hozzáadás a könyvtárból kereséssel. A változás visszavonható és a projektbe mentődik. A távolság és az ismétlési idő finomhangolása a „Hang és animáció” oldalon marad.

## Ami hibának számít

- Hiányzó alapértelmezett fájl megállítja a közzétételt vagy a játékot.
- A zene gyors naptárnál vagy változó időben ide-oda kapkod.
- Betöltött mentésnél a már égő tűz vagy a régi események egyszerre megszólalnak.
- A hang bármit változtat a szimuláción.
