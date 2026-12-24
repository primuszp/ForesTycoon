# Játszható alap: hibák, közlekedés, motor

**Cél:** az átnézés 15 pontja kész, minden lépés után játszható a játék.

**Döntések**
- Mentésformátum: a futásidejű szabályverzió nem változik; új mező csak elhagyható (hiányozhat a régi mentésből).
- Világcsere: a világ cserélhető állapota egy `WorldState` objektum. A betöltés ezt cseréli, utána köt újra. Félbehagyott munkát mindig eldob.
- Mozgás: egy közös `RouteMotion` (hely, előző hely, sebesség, gyorsulás, fékút) adja a vonat, a tűzoltó és az erdész mozgását. A teherautó és az erdészeti gép kinematikája marad, mert azok valódi rakodó- és kormánymodellek.
- Útválasztás: a teherautó ideje ugyanabból a felület-táblából jön, mint a haladása. Az út kímélése külön, szerkeszthető tag marad a szabálygráfban.
- Motor: az erdőspecifikus puffer, shader és réteg a játékhoz kerül. Az ablak, a hang és a felület általános része külön `ForesTycoon.Platform` modul. Egy apró mintaprogram bizonyítja, hogy a motor a játék nélkül is indul.
- `engine-slim`: csak egyenként átvett részek, nem beolvasztás.

**Sorrend:** 7, 8, Linux → 9, 10, 11 → 1–4 → 5, 6 → 12, 13 → 14, 15 → teljes fordítás, célzott tesztek, kipróbálás.
