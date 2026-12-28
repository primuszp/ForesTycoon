# Udvarok, utak és közelítőnyomok megjelenése

Stílus: modellvasút-terepasztal. A látvány a birtok gazdagodását és használatát mutatja.

## Udvarok
- Az udvar szintje a kapuinál lévő legjobb út burkolata (`TerrainMap.YardPaving`). Külön gomb és ár nincs.
- Földút: taposott föld, rönkkorlát, elöl nyitva. Murva: kavics, fehér korlát. Aszfalt: betonlapok, világos szegély, sövény, kapuoszlopok, felfestés, virágágy és lámpa.
- Épülő üzem udvara föld marad, amíg az üzem el nem indul.
- Az irodának egy kapuja van (`OneGate`), az üzemnek minden út felőli oldal két végén (`EverySide`). Két szomszédos kapu közös, széles beállót kap.
- Rajzoló: `EstateYards`. Udvaronként egyszer épül, és csak az úthálózat vagy a burkolat változásakor újra.

## Közelítőnyom
- Útvonal, nem út: az út nem növeszt felé burkolt csonkot (`GetVisibleArms`).
- Jelölve szaggatott vonal. Az áthaladás növeli a kopást, a kopás 0 / 12 / 26 / 42 / 60%-ánál jelenik meg egy-egy újabb keréknyompár, kissé más nyomvonalon. Pihenéskor ugyanígy halványul.
- A nyom a csempehatáron folytonos: helyét csak a közös él adja.
- Az útnál a keréknyomok mindkét irányba kifordulnak, és elhalványuló sarat hagynak a burkolaton.
