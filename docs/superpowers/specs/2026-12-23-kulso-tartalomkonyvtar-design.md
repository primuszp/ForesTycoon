# Külső tartalomkönyvtár: modellek, hangok, textúrák – terv

Állapot: **jóváhagyva**. Az 1–3. szakasz elkészült, a 4. szakasztól nyitott. Az alapmodellek maradtak a sajátok; a megvásároltak az editorban köthetők.

## Cél

A játék és az editor egy helyi, a repón kívüli könyvtárból dolgozzon a megvásárolt modellekkel és hangokkal, valamint a saját OpenCascade-modellekkel és a generált textúrákkal. Az editor tudja ezeket listázni, megjeleníteni, meghallgatni és a játék szerepeihez kötni.

Nem cél: a megvásárolt fájlok feltöltése GitHubra; általános glTF-megjelenítő; a saját fák lecserélése.

Ami hibának számít: ha a könyvtár nélkül a játék nem indul, vagy ha megvásárolt fájl kerül a repóba.

## Mi van a mappában (mért adatok)

| Rész | Tartalom | Állapot |
|---|---|---|
| `models/glb/Separate_assets_glb` | 358 modell | Mind betölt a játék saját betöltőjével. |
| `models/glb/*.glb` | 2 összesített jelenet | Nem tölt be: az egyik 128 MiB-nál nagyobb, a másik kibontva 256 MiB fölötti. Nem kell, a külön fájlok kiváltják. |
| `models/formats` | Blender, FBX, OBJ, STL, Godot | Kb. 630 MiB archívum; a játék nem olvassa. |
| `textures`, `models/glb/textures` | Ugyanaz a 13 PNG és 1 HDR | A PNG-k a modellekbe is be vannak ágyazva. HDR-t a játék nem olvas. |
| `sound_fx` | 248 WAV, 16/24 bit | A fejlécek formátuma támogatott, és mind a 32 MiB-os határ alatt van. Meghallgatva nincs. |

A modellekben nincs animáció. Csontváza a teherautónak, pótkocsinak, harveszternek, forwardernek, traktornak, targoncának, buldózernek, dömpernek, homlokrakodónak és kotrónak van; ezek kódból mozgathatók.

## Mit mire használjunk

### Modellek

| Sorrend | Modell | Szerep a játékban | Ma |
|---|---|---|---|
| Kész | harveszter, forwarder, teherautó + pótkocsi, `logs_001–015` nagy része, `hangar`, `locomotive_002`, `train_platform_003`, `building_004`, `building_009` | Gépek, rakatok, depó, vonat, fűrésztelep | Használatban |
| 1 | `cabin_001–005` | Erdészeti iroda | Saját modell |
| 1 | `factory_005/007/010`, `building_*`, `liquid_storage_*` | Papírgyár és erőmű | Saját modell |
| 1 | `car_001–006` | Erdész autója | Saját modell |
| 2 | `deadwood_*` | Pusztuló állomány, viharkár | Kódból rajzolt holtfa |
| 2 | `reed_*`, `water_lily_*`, `stone_*`, `bush_*`, `grass_*` | Vízpart, tisztás, sziklás talaj | Kódból rajzolt kövek és virágfoltok |
| 2 | `wood_group_*`, `stand_wood_001`, `sawdust_*`, `loading_belt_*`, `circular_saw_001`, `forklift_001` | Fűrésztelep udvara; a rakat mérete a készletet mutatja | Nincs |
| 2 | `cargo_car_*`, `gondola_car_*` | Más árut szállító vagonok | Rakoncás vagon |
| 3 | `bulldozer_001`, `excavator_*`, `dump_truck_001`, `road_barrier_*`, `road_cone_001` | Útépítés és a buldózer eszköz látványa | Nincs jármű |
| 3 | `fence_*`, `barrier_*`, `barrel_*`, `box_*`, `pallet_*`, `generator_001`, `chainsaw_001`, `axe_*` | Kellékek az épületek körül | Nincs |
| Nem | `tree_*`, `pine_tree_*`, `fir_*` | A saját fák kötődnek korhoz, egészséghez, évszakhoz | – |
| Nem | `ground_*`, `road_*`, `water_001`, `mountain_001`, `wall_*`, `door_*` | A terepet, utat és vizet a motor maga rajzolja; a falak építőkockák | – |

### Hangok

| Sorrend | Mappa | Szerep | Ami hiányzik hozzá |
|---|---|---|---|
| Kész | Eső, négy évszak, mennydörgés, szarvas | Környezeti hang | – |
| 1 | `Weather/*Wind*`, `Forest/Windy_*` | Szél | Semmi: a szélnek van helye, de a telepített kiosztásból kimaradt. Három pálya saját szélhangot használ. |
| 1 | `UI` (35) | Kattintás, hiba, építés kész, teljesített cél | Felületi hangcsatorna |
| 1 | `Fire` | Kis, közepes és nagy tűz; oltás | Helyhez kötött környezeti hang |
| 2 | `Water`, `Forest/Stream_*` | Patak, csatorna | Ugyanaz a helyhez kötött hang |
| 2 | `Birds`, `Insects`, `Forest/*Night*` | Hajnal, nappal, éjszaka | Napszakfüggő réteg |
| 2 | `Forest/Branch_Snap_*`, `Trees_Creaking_*` | Fadöntés, viharkár | Eseményhez kötött hang |
| 3 | `Music` (10; ebből 6–7 illő) | Háttérzene | Folyamatos beolvasás, hogy ne a teljes szám üljön a memóriában |
| Nem | `Desert`, `Jungle`, trópusi állatok, óceán | Nem ide való élőhely | – |

A csomagban **nincs** motor-, fűrész- és hidraulikahang. Ezekhez a saját `estate` hangok maradnak.

## Megközelítések

1. **Közvetlen olvasás a külső könyvtárból (javasolt).** Egyetlen közös útvonalfeloldó először a külső könyvtárban, majd a játék mellett szállított fájlok között keres. Nincs másolat, az új fájl azonnal látszik.
2. **A mostani másolás bővítése.** Kevesebb kód, de minden fordítási mappába bekerül a csomag, és minden új modellhez szkriptet kell futtatni.
3. **Mappahivatkozás a projekten belül.** A fordítás követné a hivatkozást, és az egész mappát másolná; véletlen feltöltésre is ez a legveszélyesebb.

## Terv

### A könyvtár felépítése

```text
<könyvtár>/
  models/  sound_fx/  textures/    a megvásárolt csomag, változatlanul
  derived/                         átalakított vásárolt modellek (teherautó, depó, gépek)
  own/
    models/                        saját GLB-k
    step/                          saját CAD-fájlok
    textures/                      generált PNG-k
```

- Helyét a `FORESTYCOON_CONTENT_DIR` környezeti változó adja meg, a meglévő `FORESTYCOON_AUDIO_DIR` mintájára. A gép saját útvonala nem kerül a repóba.
- A feloldó csak a könyvtáron belüli, relatív útvonalat fogad el; a mostani ellenőrzés marad.
- A meglévő mentések `Assets/Licensed/...` útvonalai tovább működnek.
- Ha a könyvtár vagy egy fájl hiányzik, a mostani saját modell jelenik meg, a hang pedig kimarad.

### Saját modellek és textúrák

- A modellgenerátor az `own/models` és `own/step` mappába ír.
- A saját GLB-k egy példánya **a repóban is marad**. Ezek a mi fájljaink, a játék több helyen tartalék nélkül számít rájuk, és nélkülük a friss másolat és a tesztek sem működnének. Eltérésnél a külső példány az elsődleges.
- A 27 felületi textúra ma induláskor, kódból készül, fájl nincs belőlük. Egy exportparancs PNG-be írja őket az `own/textures` mappába; ha ott érvényes PNG van, a játék azt tölti be, különben a kódból készültet.
- A saját kis modellek rajzolója ma csak egyszínű felületet ismer. Textúrás saját modellhez a másik, már meglévő modellrajzolót kell használni.

### Editor: „Könyvtár” oldal

- Bal oldalt mappák és kereső, külön a megvásárolt és a saját tartalom.
- Középen forgatható, nagyítható előnézet a játék saját rajzolójával; egyszerre csak a kiválasztott modell van betöltve.
- Jobb oldalt méret, háromszögszám, csontok, textúrák, betöltési hiba.
- Modell kötése szerephez, méretezéssel és elforgatással, a projektbe mentve és visszavonhatóan. Szerepek: fűrésztelep, papírgyár, erőmű, iroda, depó, erdészautó, mozdony, vagon, gépek.
- Hangoknál lejátszás, megállítás és kötés eseményhez, a meglévő hangoldal kötéseivel.
- „Újraolvasás” gomb, hogy az újragenerált saját modell újraindítás nélkül látszódjon.

## Szakaszok

1. **Alap:** közös feloldó, a mostani betöltések átállítása, saját tartalom kihelyezése, hiányzó könyvtár tesztje.
2. **Editor:** Könyvtár oldal, előnézet, meghallgatás.
3. **Szerepek:** épületek és autó köthetősége, szélhang; az 1. sorrendű modellek bekötése.
4. **Hangok:** felület, tűz, víz, napszak.
5. **Látvány:** holtfa, vízpart, fűrésztelep udvara, példányosított rajzolással.
6. **Később:** zene, útépítő gépek.

Minden szakasz magában is használható. A megvalósítási terv először az 1–2. szakaszra készül el.

## Kiadás és jog

- A külső mappa a repón kívül van, így közönséges `git add` nem éri el. A régi `Assets/Licensed/` kizárása is marad.
- A kiadott játékba csak a ténylegesen kötött fájlok kerülnek. Ennek csomagolása külön lépés, a kiadás előtt kell megírni.
- A hangok licence játékban engedi a használatot, önálló továbbadást nem. A modellcsomag mappájában és archívumaiban nincs licencfájl; a fizetős kiadás előtt a vásárlási feltételeket ellenőrizni kell.

## Ismert hibák, amelyeket az 1. szakasz javít

- Az `install-forest-pack.py` a `train_platform_001` vagont telepíti, a játék viszont a `train_platform_003` fájlt keresi. Friss telepítésnél ezért a saját vagon jelenik meg.
- Ugyanennek a szkriptnek a hangkiosztásából hiányzik a szél.

## Döntés

A modellek szerepekhez köthetők. Szabad lerakás a pályára nem készül; ha később kell, külön terv.
