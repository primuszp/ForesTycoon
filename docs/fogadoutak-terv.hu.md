# Fogadóutak: érkezés, átvétel és felrakodás minden üzemnél

Állapot: az 1–4. lépés (fogadóút, egyirányú forgalom, a faanyag átvétele, mérleg és rakodógép az állásoknál, kitérős erdei rakodó,
minden más áru saját kocsival) kész a játékban és a pályaszerkesztőben. Az 5. lépés terv.

## Miért

A fogadóút nélküli üzemnél (régi mentés, vagy ha nincs hely az útnak) ma is így van:

- A kocsi a közúton áll meg az üzem mellett, és elzárja a forgalmat.
- A farakás helye az üzem homlokzatán van, de kapu minden oldalon nyílhat (`EverySide`). Az oldalt megálló kocsi rönkje a
  kerítésre kerül.
- Az üres szerelvény a szemközti réten fordul meg, mert ugyanazon az útvonalon megy vissza.
- A szén, a kaolin, a vegyszer és a papír a rönkszállítón utazik, színes dobozként (`VehicleCargoGeometry`), és érkezéskor a
  kocsi törlődik (`UpdateIndustryFreightWork`).

## A megoldás

Az üzem elé egy sor saját út kerül, két végén egy-egy bekötéssel a közútba. A kocsi az egyik végén bejön, az állásnál megáll,
ott rakják le vagy meg, és a másik végén kimegy. Így bármelyik irányból jöhet, bármerre mehet, és sosem kell megfordulnia.

- A telkek mérete nem változik. A fogadóút a telek és a közút közötti csempesor, mindkét végén egy csempével hosszabb a
  teleknél, így a kanyarok nem esnek az állásokra.
- A fogadóút egyirányú, ezért a kocsi az út közepén megy, középvonal nincs, és mindig ugyanott áll meg a mérlegen.
- **Forgatás:** az üzem bármelyik oldala lehet a homlokzat. Ha nem az út felé néz, a fogadóút az óramutató járása szerint
  megkerüli a telket, így a kocsi mindig a homlokzat előtt áll meg (három oldal, 3n + 4 csempe).
- Jobbra tarts: a behajtó a homlokzat felől nézve a jobb oldali vég, a kihajtó a bal oldali.
- A hídmérleg maga az állás: a kocsi egyszer áll meg, a mérlegen rakják le.
- A fogadóút burkolata a bekötő közúté, az uradalmi fűrészmalomnál és az erdőn makadám.

Elvetett változatok: leállósáv a közút szélén (a kocsi továbbra is a réten fordulna); járműtelepi módra kötött pályás beállás
a telken belül (nagyobb telek kellene, és a mozgás nem venné figyelembe a többi kocsit).

## Minden hely

`u` a pótkocsi közepe méterben, a behajtó tengelyétől a haladás irányában. A játékban ezek a `ForestIndustry.Stands()` értékei:
a fogadóút hányadik csempéjén, a közepétől hány méterre áll meg a kocsi (a pótkocsi közepe a megállási pont mögött 3,8 m).

| Hely | Telek | Állás | `u` | Gép | Kocsi |
|---|---|---|---|---|---|
| Fűrészmalom | 2×2 | rönk be, fűrészáru ki | 17 | `weighbridge`, `loader-landing`; `forklift` | `semi-log`; `semi-flat` |
| Uradalmi fűrészmalom | 2×2 | rönk be | 17 | `loader-landing`, mérleg nélkül | `semi-log` |
| Papírgyár | 3×3 | rönk be | 17 | `weighbridge`, `loader-pedestal` | `semi-log` |
| | | papír ki; kaolin be; vegyszer be | 40 | `forklift-clamp`; `tip-pit`; `tank-loader` | `semi-paper`; `semi-tipper`; `semi-tank` |
| Hőerőmű | 4×4 | tűzifa be | 17 | `weighbridge`, `loader-pedestal` | `semi-log` |
| | | szén be | 44 | `tip-pit` | `semi-tipper` |
| Szénbánya | 3×3 | szén ki | 42,8 | `weighbridge`, `loading-chute` | `semi-tipper` |
| Kaolinbánya | 3×3 | kaolin ki | 17 | `weighbridge`, `loader-bucket` | `semi-tipper` |
| Vegyiüzem | 3×3 | vegyszer ki | 22 | `weighbridge`, `tank-loader` | `semi-tank` |
| Fatelep | 2×2 | fűrészáru be | 17 | `forklift` | `semi-flat` |
| Nyomda | 2×2 | papír be | 17 | `forklift-clamp` | `semi-paper` |
| Erdei rakodó, kiépítve (4 csempe hosszú) | 1 csempe | rönk ki | 27 | `loader-landing` vagy a kocsi daruja | `semi-log`, darus kocsi |

A gépek helye a kocsi tengelyéhez képest (`du` előre, `dy` az üzem felé, méter): `weighbridge` +1,2 / 0;
`loader-landing` a pótkocsi és a farakás között félúton, várakozáskor 7 m-rel előrébb; `loader-pedestal` +1,5 / 6,6; `forklift`, `forklift-clamp` −1 / 5; `loader-bucket` −2 / 6,2;
`tank-loader` 0 / 2,6; `tip-pit` −9 / 0 (a pótkocsi vége alatt); `loading-chute` 0 / 0, a siló a kocsitól 10,4 m-re.

A munkaerő és az építőanyag kis kocsival (`truck-light`) jön, az első állásra. A járműtelepnek és az erdésziának saját
udvara van, azokon nem kell változtatni.

## Szabályok

- **Építés:** a fogadóutat az üzem építése magával hozza, külön ára nincs. A közút mellé mutatva a telek egy csempével hátrébb
  ugrik, és nyilak mutatják a fogadóút irányát. Ha nincs hely a csempesornak, az üzem a régi módon épül meg, a kocsik a
  közúton állnak meg; a súgósor ezt előre megmondja.
- **Forgatás:** elhelyezéskor a Tab 90°-kal fordít. Ehhez a telek körül is kell egy sor üres, sík csempe; ha nincs, az üzem csak a
  közút felé nézhet, és a súgósor megmondja. Úttól távol az üzem szabadon forgatható. Az erdészet, a járműtelep és a parkoló
  csak olyan oldalára fordítható, amelyik mellett út van, mert oda autók hajtanak be. Kész épület nem fordítható el.
- **Bontás:** az üzemmel együtt a fogadóút is eltűnik; külön nem bontható.
- **Forgalom:** a fogadóút egyirányú, átmenő forgalom nem használhatja. Állásonként egy kocsi áll, a többi a behajtó mögött vár.
- **Széles bekötés:** makadám közúton a két bekötés és a köztük lévő szakasz magától kétsávos szélességű lesz, ár nélkül, és a
  fogadóúttal együtt visszaszűkül. Enélkül a bekötésnél várakozó és a szembejövő kocsi hat kocsinál végleg elzárta egymást.
- **Régi mentések:** a már álló üzemek a mostani módon működnek. A bontás és újraépítés adja meg nekik a fogadóutat.
- **Áruszállítás:** egy állás felé egyszerre egy bérelt kocsi tart; a következő a telephelyen vár. A rakodás 16 másodperc. A
  készlet akkor nő, amikor a kocsi kiürült, nem a rendeléskor. Fogadóút nélküli üzemnél a kocsi a kapuig megy, és ott eltűnik.
  Az élelem továbbra is azonnal megérkezik.
- **Erdei rakodó:** az egyszerű rakodó marad az olcsó megoldás. A kitérős rakodó a Sarang eszköz *Kitérővel* jelölőjével építhető
  az út mellé, a már meglévő rakodó pedig a Járművek ablak *Rakodók* részében kap kitérőt. Ára négy csempe út. A rakodó a fájával
  együtt egy csempével hátrébb kerül, a helyén a kitérő megy; az útban álló fákat kivágják, a fájuk a rakodóra kerül. Munkában lévő
  rakodó nem építhető át: előbb haza kell hívni a járműveit. A közelítő nyom hátulról, az erdő felől érje el a rakodót.

## Lépések

1. **Fogadóút és útvonal. Kész.** Csempesor mind a kilenc üzemmel együtt (`TerrainMap.Lanes`), egyirányú bejárás, a faanyag
   átvétele a négy faátvevő üzemnél az üzem saját farakására, mentés. A visszautat a meglévő útvonalkereső találja meg.
   Tesztje: `ReceivingLaneTests`.
2. **Gépek az állásoknál. Kész.** Az útba süllyesztett mérleg lámpával (piros, amíg kocsi áll rajta), oszlopos daru a
   papírgyárnál és az erőműnél, a többi faátvevőnél a rakodógép, amely két kocsi között az állás előtt vár. A mérőkapu a mérleg
   elején van, és az egész utat átíveli: a kanyarból jövő szerelvény 2,4 m-t kilendül, a daru pedig nem érhet a kapuhoz.
3. **Kitérős erdei rakodó. Kész.** `TerrainMap.FindSiding`, `ForestryLogistics.BuildSidingWork`. Négy csempe hosszú, a kocsi a
   harmadikon áll meg, így egyik kanyarba sem lóg bele. A terepet követi, mint az út. Tesztje: `LandingSidingTests`.
4. **A többi áru saját kocsival. Kész.** Szén, kaolin, vegyszer, papír, fűrészáru: a bérelt kocsi üresen indul a telephelyről, a
   forrásnál megrakják, a fogadónál lerakják, és üresen elmegy (`IndustryFreight`, `FreightRig`). A gépek az áruállásoknál a kocsi
   haladásával együtt mozognak (`StandMachines`). A kaolinnak saját, fehér rakományú pótkocsija van: `semi-tipper-kaolin`.
   Tesztje: `ContractLorryTests`.
5. **A rönk útja a gépekig** (`log-deck`, `debarker`, `chipper-station`, `saw-line`).

Minden lépés után: a teljes tesztsor, a `DrawnTrucksDoNotOverlap…` a fogadóutas pályán is, és mérés sok járművel.

## Mennyi kocsit bír

Mérés: egyetlen közút, két fűrészmalom, két rakodó, 6 perc játék (a két malom átvett faanyaga, m³). A régi elrendezésben a kocsik
a közúton állnak meg. Az új elrendezés rövid úton kevesebbet szállít (a kocsi megkerüli az üzemet), sok kocsinál viszont nem áll le.
Ha az állás és a behajtó is foglalt, a következő kocsi a közúton várakozik.

| Kocsi | makadám, régi | makadám, fogadóúttal | aszfalt, régi | aszfalt, fogadóúttal |
|---|---|---|---|---|
| 4 | 721 | 450 | 724 | 450 |
| 6 | 622 | 464 | 600 | 458 |
| 8 | beszorul | 475 | beszorul | 438 |
| 12 | – | – | beszorul | 275 |

## Még nem ellenőrzött

Mennyibe kerül számításban a fogadóút sok járműnél.

Ha egy kocsi az állásnál indulásra vár, és közben a következő már odaállna, a játék a várakozót leveszi az útról, és a képről is
eltűnik, amíg a hely felszabadul. Ez a közös rakodóhelyek régi szabálya; a fogadóutakon szebb megoldás kellene.
