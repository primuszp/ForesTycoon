# Környezeti szabályok a közös gráfszerkesztőben

A 4. csomag hat katalógustétele (`weather.events`, `weather.evaporation`,
`climate.regional`, `forest.canopy`, `water.snowdrift`, `trail.trafficability`)
31 projektben tárolt válaszgráfból fut. Az alapgráfok forrása
`ForesTycoon.Rules/EnvironmentRules.cs`. A játék a projektből fordított gráfokat
hívja; nincs mellettük natív időjárási, lombvíz-, hóhordási vagy járhatósági képlet.

## Szerkesztés

A Szabályok lap közös, pipás listájában vannak. A forrásnál előbb objektumot
(Naptár, Időjárási esemény, Levegő, Régió, Csempe, Talaj, Lombkorona, Fa,
Fafaj, Szomszéd, Hó, Lépés), majd mezőt választasz. A kódbeli azonosítók
angolok, például `weather.temperature`, `tile.snow`, `soil.bearingCapacity`.
Ezek a gráfok is a közös művelet-, görbe-, szám- és csúszkaszerkesztőt használják.
Nem szükséges képletet írni.

A „Mikor fut, mire hat, ki használja?” rész leírja a lekérdezés időpontját,
a ténylegesen bekötött bemeneteket, az eredményt és annak felhasználóit.
A pipa kivételekor meg kell adni a visszaadandó fix értéket; a régi gráf
megmarad és visszakapcsolható. Például a hóhordási hányad 0 értéke helyben
hagyja a havat; a helyi csapadékszorzó 0 értéke kizárja a csempét a csapadékból.
Az induló időjárás gráfjai csak új világ létrehozásakor hatnak.

## A számítás útja

| Csoport | Gráfok és eredményük | Motorfeladat |
| --- | --- | --- |
| Időjárási események | Induló típus/idő/erősség; következő típus/idő/erősség; kért időjárás alapideje/erőssége; csapadék rámpája | Seedelt sorsolási számok, óra, típus egészre kerekítése, évszakhatár, a lineáris csapadékszakaszok pontos integrálása |
| Légkör | Hőmérséklet, páratartalom, szél, felhőátmenet, sugárzás, párologtató képesség | A naptár évszakos szinusz-bemenete; az időjárási pillanatkép továbbítása |
| Helyi klíma | Hőmérséklet, páratartalom, csapadékszorzó | Seedelt, sima régióminta; a klímakatalógus kontrasztjai; csempénkénti gyorsítótár |
| Lombkorona | Fa koronaterülete, vízfogása, lombfelülete; összegzett borítás, vízkapacitás, lombfelületi index | Fák mért mérete és egészsége, csempeterület, rögzített sorrendű összegzés |
| Hóhordás | Szomszéd iránypontszáma, szélvédettség, visszatartott hó, elmozduló hányad | Legfeljebb négy szomszéd; legnagyobb pozitív pontszám választása; készletkorlát; késleltetett, konzervatív publikálás |
| Járhatóság | Talaj teherbírási válasza, átnedvesedés, járhatóság | Talajtípus és vízkészletek olvasása; az eredmény átadása a járműveknek és az áthaladási kopásnak |

A külön kért eseményidő és intenzitás továbbra is felülírja a megfelelő
alapértéket. A következő esemény ideje az évszakhatárig tart. A pozitív
minimális eseményidő és a legfeljebb fél esemény hosszúságú rámpa az idővonal
előrehaladását védi, nem biológiai vagy időjárási döntés.

A száraz események nem fogyasztanak csapadékintenzitási véletlenszámot.
A sorsolási stream ugyanúgy mentett, mint korábban. A gráf nem hívhat
véletlengenerátort, fájlt, órát vagy másik élő világot.

## Szeletelés, mentés és visszajátszás

A környezeti munka csempénként, a lombok összegzése fánként adja vissza a
vezérlést. A hófluxus nullázása, forrásvizsgálata, ellenőrzése és publikálása
is csempénként szeletelt. A beérkezett hó csak a következő környezeti
lépésben szállítható tovább; zárt pályaszélen megmarad.

A gráfok és a sorsolási állapot a meglévő projekt- és világmentés részei.
Félkész logikai tick közben továbbra is a teljes tick határára vár a mentés.
Nincs szerializált iterator vagy eltérő, gyorsított visszajátszó számítás.
A helyi csapadék tényleges szorzója a vízmérlegben is megjelenik, egyenletes
klímájú régi térképen is.

A környezeti gráfok cseréjekor a helyi klíma és a lombadatok gyorsítótára
érvénytelenedik. Mentés betöltésekor a már mentett lombrevízió megmarad;
a futtató bekötése önmagában nem módosítja a visszaállított állapotot.

A futtató verziója `forestycoon-simulation/2026-10-16.11`. A szállított
nyitójelenet frissített gráfokat tartalmaz; nincs a korábbi natív számításokat
fenntartó futtatási ág.

## Ellenőrzés

`EnvironmentRuleTests`: valódi mezők és világfutás, hőmérsékletből szerkesztett
párolgási görbe, induló és következő időjárás, explicit parancsértékek,
csapadékintegrálás, helyi klíma, lombcache-csere, hóirány megfordítása,
vízmegmaradás és kaszkádmentes átrendezés. A teljes checkpoint 1, 7 és 64
munkadarabos szeleteknél, mentés/betöltés és csak naplóból visszajátszás után
is egyezik. A meglevő szeletelési tesztek a tickhatárra halasztott mentést és
projektcserét is ellenőrzik.
