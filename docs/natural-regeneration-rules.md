# Természetes erdőmegújulás – 2026-10-16

A játék természetes újulata a projekt hét közös válaszgráfjából fut. A Szabályok
listából ugyanaz a gráfszerkesztő nyílik meg, mint a termőhelyi és versengési
válaszokhoz. Nincs külön újulatszerkesztő vagy natív tartalék szabály.
Forrás: `ForesTycoon.Rules/ForestRegenerationRules.cs`.

| Gráf | Mit dönt el? | Alapértelmezés |
| --- | --- | --- |
| `forest.seedCrowding` | A szomszédos lombterhelés válasza | Átlagos biomassza / 1,2, 0–1 közé korlátozva |
| `forest.seedSupply` | Egy szomszédos állomány mennyi magot ad | Egy egység mag, ha legalább egy fa elérte a faj érési korát, és ennek a fának az egészsége legalább 0,45 |
| `forest.seedSelection` | Melyik magadó fafaja telepedjen meg | Termőhelyi alkalmasság × forrás egészsége × árnyéktűrési válasz |
| `forest.germination` | Legyen-e megtelepedés ebben a hónapban | Alkalmasság legalább 0,18; vízválasz legalább 0,3; sorsolás az éves esély időarányos részére |
| `forest.seedlingCount` | Hány új faegyed jelenjen meg | Egy csemete |
| `forest.seedlingAge` | A csemeték kezdő átlagéletkora | Egy erdőhónap |
| `forest.seedlingHealth` | A csemeték kezdő egészsége | 0,55 + alkalmasság × 0,35 |

Az éves alap-esély a gráfon látható minimum: 0,30 vagy a magellátottság × 0,055.
A képletek csak a kezdő gráfok létrehozására szolgálnak; játék közben a mentett
csomópontok futnak. Szerkesztéskor nincs szükség képletírásra. A forrásoknál
előbb objektumot, majd mezőt választasz; a számértékeket beírhatod vagy csúszkával
állíthatod, az összefüggést a közös művelet- és görbecsomópontokkal alakíthatod.
A nulla kimenettel a magadás, kiválasztás, csírázás, létszám vagy egészség
külön is leállítható; nem veszi át a helyét beégetett számítás.

## Elérhető objektumok és tényleges bemenetek

- **Magadó állomány:** `source.age`, `source.maturity`, `source.health`,
  `source.biomass`, `source.distance`. Az életkor és az egészség az élő egyedek átlaga. A távolság a két csempe középpontja közötti méter.
- **Magtermő korú fák**. A `source.matureCount` az érési kort elérő élő egyedek száma. A `source.bestMatureHealth` közülük a legjobb egészségi érték, üres csoportnál nulla. Az alapgráf ezt a két mezőt olvassa. A korábban mentett, állományátlagra épülő gráfok továbbra is az eredeti bemeneteket kapják.
- **Célcsempe:** `tile.moisture`, `tile.fertility`, `tile.elevation`,
  `tile.suitability`, `tile.waterResponse`, `tile.crowding`, `tile.neighborBiomass`.
  Az alkalmasság és a vízválasz a már meglévő közös projektgráfok eredménye.
- **Fafaj:** `species.matureAge`, `species.shadeTolerance`, `species.maximumBiomass`.
- **Környezet:** `environment.radiation`, az elmúlt erdőhónap átlagos besugárzása.
- **Magok:** `seeds.supply`, `seeds.random`. A kiválasztásnál az adott forrás
  magmennyisége, a csírázásnál és kezdőállapotnál az összes forrás magmennyisége
  szerepel. A véletlen világseedből, célcsempéből és hónapból számolt, 0 ≤ érték < 1.
- **Időlépés:** `step.years`, egy erdőhónap hossza erdőévben.

A lombterhelésgráf a forráskiválasztás előtt fut, ezért csak a célcsempe
nedvességét és a szomszédok átlagos biomasszáját kínálja fel. A többi gráf
konkrét magadó állományt és fafajt kap. A névjegyzéket a
`RegenerationRuleSchema.cs` annotált interfészeiből a közös objektumfelderítő
olvassa; nincs második, kézzel karbantartott mezőválasztó.

## Mi marad a motorban?

Üres, erdősíthető csempére a négy közvetlen szomszédból érkezhet mag.
Részben fedett csempén a motor havonta egy kivágott vagy elhalt fa közelében
keres helyet. A megmaradt koronák vetületén kívül, az élő törzsektől legalább
fél méterre egy magonc fér el a vizsgált helyen. A csírázást és a kezdeti
vitalitást ugyanazok a projektgráfok vezérlik. Az ugyanott már megtelepedett
egyed elfoglalja a helyet. A léket a helyi állomány és az azonos fajhoz tartozó
szomszédok vethetik be. Így egy csempén több korosztály élhet együtt.

A pozitív magadó pontszámú jelöltek közül a legnagyobb kiválasztási pontszám
nyer. Egyenlőségnél a stabil szomszédsorrend dönt. Ez a redukció és a
létrehozási művelet motorprimitív; a pontszám összefüggését a gráf adja.
A csírázásgráf pozitív értéke megtelepedést enged, nem automatikusan sorsolt
valószínűség: a sorsolás és az összehasonlítás maga is szerkeszthető csomópont.

A csemeteszám egészre kerekített, legfeljebb 128 egyed megtelepedésenként;
ez a létrehozási munka fix felső határa. Az újulat létrehozásánál a régi,
biomasszából és érettségből becsült létszámképletet nem futtatjuk.
A közös `ForestTreeGrowth.Initial` továbbra is a faj és a kezdő életkor alapján
ad kezdő méretet; a seedelt hely-, méret- és életkoreltérések is megmaradtak.
Ezek nem külön újulati növekedési képletek, de a kezdő méretgörbék általános
gráfosítása még külön feladat. Az induló erdő és a játékosi ültetés létszáma
szintén nem része ennek az átállításnak.

## Szeletelés, mentés, visszajátszás

A hónapzárás a magadó állományokról csempénként másolt, közös pillanatképet
használ. A későbbi elhalás vagy egy most születő csemete nem módosítja ugyanannak
a hónapnak a magellátottságát. Nincs csempesorrendtől függő, azonnali továbbterjedés.
A célcsempék és a szomszédok vizsgálata külön munkaegységeket ad; a létrehozott
csemeték erőforrás-frissítése is a szeletelt útvonalat használja. Nincs
korlátlan befejezési adapter az újulat futási ágában. A teljes csempetér
bejárása is szeletelt, ezért a fiatal/gyenge állományokat nem vágja le
láthatatlan, régi magadó-előszűrés.

Mentés a meglévő `AtTickBoundary` határon történik: a hónap közben kért mentés
várakozik, és nem fejezi be korlátlan munkával a hónapot. A pillanatkép ideiglenes
munkamemória; nincs félig lefutott iterátor szerializálása. A kész ticken belüli
havi előkészítési gyorsítótár továbbra is menthető. Az eredeti, 2026. októberi mérés futtatóverziója
`forestycoon-simulation/2026-10-16.8`; nincs régi újulati szabályokat átvezető
betöltési ág.

## Ellenőrzés

A `ForestRegenerationGraphTests` a fiatal magadó engedélyezését, minden érdemi
szakasz letiltását, a nedvességből vett kezdőegészséget, távolsági kizárást,
kezdő életkort, pontos egyedszámot és több faj közötti kiválasztást is vizsgálja.
A közös diagnózis ugyanazt a lombterhelésgráfot futtatja. Az azonos hónapon
belüli továbbterjedés tiltása, a három egységes munkakeret, a hónaphatár közben
kért mentés, a visszatöltés és a parancsnaplós visszajátszás is tesztelt.
A felfedezett objektum-/mezőneveket a teljes válaszgráfkészleten ellenőrizzük.

## Harmincéves állománymérleg

A játékprogram `--forest-demography 30 42` kapcsolója a 42-es kezdőértékű,
16×16 csempés generált pályán harminc erdőévet futtat játékosi beavatkozás
nélkül. Az első argumentum az évek száma, a második a térképgenerátor
kezdőértéke. Az opcionális harmadik argumentum alapértéke `control`.
A `forest.light`, `forest.space` vagy `water.stress` kiválasztásával az adott
válaszgráf kimenete egy lesz a futás idejére. A kontroll is ugyanazon a
projektbetöltési úton indul. A standard kimenet CSV, soronként egy év, fafaj
és talajprofil.
A diagnosztika havonta egyedi azonosító alapján követi a fákat, így az egy éven
belül megjelent és elpusztult újulat is szerepel a mérlegben.
Minden sorra ellenőrzi a nyitóállomány + újulat − elhalás = záróállomány egyenletet.

Az elhalt fák `mean_prior_water`, `mean_prior_light`, `mean_prior_space` és
`mean_prior_stress_years` értékei az utolsó olyan havi felvételből származnak,
amelyben még éltek. Az elhalási kort az eltűnés hónapjára számítja.
Üres csoporthoz az átlagmező üres. A talajonkénti darabszám értelmezéséhez
a faj kiinduló létszámát és az újulatot is figyelembe kell venni.

A 2026. november 20-i összehasonlításban az egyedi magadóadatokra épülő
alapgráf eredménye a korábbi állományátlagos szabályhoz képest így alakult.

| Kezdőérték | Induló egyed | Újulat 30 év alatt, előtte → utána | Élő egyed a 30. év végén, előtte → utána |
| ---: | ---: | ---: | ---: |
| 17 | 278 | 23 → 24 | 157 → 158 |
| 42 | 348 | 15 → 18 | 94 → 95 |
| 83 | 199 | 14 → 17 | 83 → 85 |

A három próbapályán összesen 113 nyír indult. A módosított szabállyal két
további nyír telepedett meg, és a 30. év végére mind a 115 egyed elpusztult.
Az utolsó élő havi felvételen átlagosan 3,99 erdőévnyi felhalmozott stresszük
volt.

A 42-es pálya érzékenységi próbájában a 30. év végén a kontrollban 95 egyed,
a maximális fényt adó változatban 104, a maximális növekedési teret adóban
122, a maximális vízválasz mellett 179 egyed élt. Ugyanebben a sorrendben
0, 0, 0 és 3 nyír maradt. Minden változatban a teljes erdő ugyanazt az egy
módosítást kapta, ezért a különbségekben az újulat és a megváltozott
szomszédsági versengés hatása is szerepel.

## Későbbi kezdőméret-átvezetés

A fent leírt közös fajméret-inicializáló időközben szintén három projektgráfra
váltott: kezdő magasság, átmérő és koronasugár. A natív méretképlet megszűnt,
a létrehozás egyedenként folytatható. A korábbi „kezdő méretgörbék még külön
feladat” megjegyzés történeti. A kezdő koreltérés, az induló állomány létszáma
és az ültetvény elrendezése változatlan. [Részletek](tree-initial-size-rules.md).
