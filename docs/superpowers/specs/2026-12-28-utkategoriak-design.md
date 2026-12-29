# Útkategóriák és méretek

2026-12-28 · megvalósítva. Kiváltja a „minden út egyforma széles” rajzot.

A kategória adja a sávok számát, a szélességet és az árat; a burkolat csak azt, min gurul a kerék (kopás, sebesség, zaj).
A rajz és a szimuláció **ugyanazt** a méretet használja (`TerrainMap.SurfaceWidth`, `CrownWidth`).

| | Közút | I. osztályú | II. osztályú |
|---|---|---|---|
| Forgalmi sáv | 2 | 2 | 1 |
| Burkolat | 7,6 m | 6,6 m | 4,0 m |
| Padka oldalanként | 1,5 m | 1,5 m | 1,8 m |
| **Korona** | **10,6 m** | **9,6 m** | **7,6 m** |
| Választható burkolat | aszfalt | aszfalt | aszfalt, makadám, földút |
| Szembejövő | elfér a sávjában | elfér a sávjában | makadámon és aszfalton a padkára húzódva; földúton csak kitérőben |
| Felfestés | középvonal, szélvonal | középvonal | nincs |
| Építés, eFt/csempe | 1040 | 650 | aszfalt 390, makadám 200, földút 70 |

- **Kitérő:** csak II. osztályon építhető, az I. osztályú út szélességére bővít.
- **Csomópont:** a kétsávos útba bekötő II. osztályú út nem szűkíti le a csomópontot.
- **Ár:** a közút és a II. osztályú aszfalt az I. osztályú ár 1,6- és 0,6-szorosa (`RoadCosts`), így a hangolható aszfaltárral együtt mozog.
- **Régi mentés:** az aszfalt I. osztályú, a makadám és a földút II. osztályú lesz.

**Forrás és eltérés.** Kiindulás: *Segédlet erdészeti utak tervezéséhez* (MMK, 2015), 2.1-1. táblázat (I.: 6,0 m burkolat, 8,0 m korona;
II.: 3,5 m és 5,0 m). A játék csempényi ívei jóval szűkebbek a valódiaknál, ezért a korona szélesebb: ennyi kell, hogy a nyerges
szerelvény a kanyarban is az úton maradjon. Ezt a `RoadClassTests` méri minden úttípuson.
