# Logging Facility modellcsomag – mit használhatunk fel?

A 2026. október 8-án áttekintett helyi csomag 387 fájlt tartalmaz, összesen 408 MB. A Blender glTF-exportban nincs beágyazott szerzői vagy licencadat. A motorral készített áttekintő kép helye `artifacts/logging-facility/contact-sheet.png` (`--tree-asset-preview <glb>` modellenként).

## Technikai állapot

- Mind a 20 kipróbált modell hibátlanul betölt a meglévő `AnimatedGlbModel`-lel (textúra, skin), a mostani
  low-poly dioráma stílusával egyező, atlasztextúrás megjelenéssel.
- Méter-skála, Y-fel tengely (a betöltő már Z-felre fordít). Teherautó 6,75 m, forwarder 12,1 m, harvester 7,3 m.
- A járművek riggeltek, de animáció nélkül: a csontok nevesítettek, így kódból mozgathatók.
  - `forestry_vehicle` (forwarder): `knee_1..5` daru, `claw.L/R` markoló, `wheel_1..4.L/R`, `trailer` csukló.
  - `harvester_vehicle`: `knee_1..4` daru, `claw.L/R`, `disk.L/R` (vágófej), 4 kerék.
  - `tractor` (darus traktor), `truck` (6 kerék), `truck_trailer` (6 kerék, rakoncás).
- Szinte minden fájlba be van ágyazva ugyanaz a 250 KB-os atlasz (`Textures1`), a fákba és rönkökbe egy 1,6 MB-os
  `tree_1` textúra is: a felhasznált ~25 modellt közös atlaszú csomagba kell összefűzni (a `tools/import_scene_glb.py`
  mintájára), így a játékba kerülő méret néhány MB.

## Mit, hová (a játéklogika igéi szerint)

| Ige / rendszer | Modellek | Felhasználás |
|---|---|---|
| **Termel** – kitermelés | `harvester_vehicle`, `forestry_vehicle` (forwarder), `tractor` | A kitermelési területen dolgozó gépek: a harvester dönt és darabol (daru + vágófej kódból animálva), a forwarder a rönköket az út menti depóba hordja. A mostani „rakodás közben fogyó fák” logikára ráilleszthető. |
| **Termel** – rönkdepó | `logs_001..016`, `log_001..009` | Az út menti depó (`ForestTreeStore.Patch.Depot`) rakásai a térfogat szerint 3–4 méretlépcsőben; egyedi rönkök a pótkocsin. |
| **Szállít** | `truck` + `truck_trailer_004` | Az új rönkszállító: külön vontató és rakoncás pótkocsi (csuklós követés, kerékforgatás csontokkal), rakomány a `log_*` modellekből. Kiváltja a mostani `log-truck.glb`-t. |
| **Szállít** – kisvasút | `locomotive_002`, `train_platform_001`, `building_004` | A pálya íveit a motor illeszti a terepre. A mozdony és a rakoncás vagon külön követi az íveket. A rönkök száma a töltést mutatja. |
| **Épít** – fűrészüzem | `building_009` (kéményes csarnok), `building_005/004`, `hangar_001`, `loading_belt`, `crusher`, `circular_saw`, `sawdust_001/002`, `wood_group_*`, `stand_wood_001`, `forklift` | A malom bővíthető telephelyként: csarnok + rönktér + szalag + fűrészpor-halom + fűrészáru-rakat. A rakatok mérete a készletet mutatja (a látvány maga a mérleg). |
| **Épít** – erdészház | `cabin_001..005`, `fence_wood_*`, `barrier_*`, `road_cone` | Az erdőbirtok központja (a HUD birtokkártyájának „helye” a világban), sorompó az erdei út elején. |
| **Gondoz** / erdő | `deadwood_009..031`, `stone_*`, `bush_*`, `grass_*`, `reed_*`, `water_lily_*` | Holtfa a pusztuló állományokba (`ForestDeadTree`) és viharkárhoz; kövek, nád és tavirózsa a pangóvizes/vizes élőhelyekhez; cserjék és fű a tisztásokra. |
| Kellékek | `chainsaw`, `axe`, `barrel_*`, `box_*`, `pallet`, `generator`, `liquid_storage_*` | Díszítés a telephelyeken; nem játékmenet-elem. |
| Nem kell | `tree_*`, `pine_tree_*`, `fir_*` | A saját eljárásos fáink jobban illeszkednek a szimulációhoz (kor, egészség, koronatér). Legfeljebb távoli háttérerdőnek. |
| Látvány – útépítés | `bulldozer_001`, `dump_truck_001`, `road_cone_001` | Friss út végén rövid ideig állnak (lásd lent). Nem játékelem. |
| Látvány – üzemudvar | `wheeldozer_002` (rönkmarkolós homlokrakodó), `forklift_001` | Minden fűrészüzem mellett állnak. Nem játékelem. |
| Nem illik | `car_*`, `excavator_001/002`, `building_013/014` lakóépületek | Városi elemek. A két `excavator` valójában lánctalpas döntőgép döntőfejjel; kanalas kotró nincs a csomagban. |

## Javasolt sorrend

1. **Rönkszállító csere** (truck + trailer + log): azonnal látható, a meglévő szállítási logikára épül.
2. **Rönkdepók** a kitermelési helyeken a `Depot` térfogata szerint.
3. **Harvester és forwarder** a kitermelési területen, egyszerű kódolt mozgással (daru lengetés, kerékforgás, ingajárat a depóig).
4. **Fűrészüzem-telephely** a mostani `sawmill.glb` helyett, készletet mutató rakatokkal.
5. **Holtfa és vizes élőhely kellékek** a pusztulás és a pangóvíz megjelenítéséhez (a kezelőnézet diagnózisával összhangban).

## Erdőév és kisvasút

A `python tools/install-forest-pack.py "<csomag mappája>"` telepíti a három vasúti modellt, a fűrésztelep téglacsarnokát (`building_009`) és a hét erdei hangot, ha van `sound_fx` mappa. A részletes, textúrázott nézetben a játék és az editor előnézete ugyanazokat a helyi modelleket használja. A megosztható pályában a vonal végpontjai szerepelnek. A járműveket és a pályát a motor önállóan is kirajzolja.

## Licenc – döntés: nem kerül a repóba

A GitHub-repó **nyilvános**. A csomagban nincs licencfájl; a legtöbb megvásárolt modellcsomag licence megengedi a
felhasználást egy kiadott játékban, de **a forrásfájlok nyilvános továbbterjesztését nem**. Amíg ez nincs
tisztázva, a modelleket nem tesszük a repóba: a játék a helyi könyvtárból (vagy egy nem verziókezelt
`Assets/Licensed/` mappából) töltheti be őket, hiányuk esetén a mostani modellekre esik vissza.

**Döntés (2026-10-08):** a modellek nem kerülnek a repóba. Helyük a git által figyelmen kívül hagyott `ForesTycoon/Assets/Licensed/` mappa; a játék onnan tölti be őket, hiányukban a mostani modelleket használja.

**Rönkszállító (kész, 2026-10-08):** `python tools/convert_licensed_truck.py <Separate_assets_glb>` a `truck_001` + `truck_trailer_004` + `log_002` modellekből elkészíti a textúrás `ForesTycoon/Assets/Licensed/log-truck-textured.glb`-t (git-ignored; eredeti UV és atlaszok, külön kerék- és rönkcsomópontok, `TexturedTruckModel`). A játék ezt használja, ha megvan; különben az `Assets/Vehicles/log-truck.glb`-t.

**Harveszter és forwarder (kész, 2026-10-09):** `python tools/install_licensed_machines.py <Separate_assets_glb>` a `harvester_vehicle_001` és `forestry_vehicle_001` modellt a git-ignored `ForesTycoon/Assets/Licensed/` mappába másolja (`harvester.glb`, `forwarder.glb`). A játék forgatja a kerekeket és mozgatja a darut; a modellek hiányában egyszerű helyettesítő gépeket rajzol.

**Vonszoló traktor (kész, 2026-12-25):** ugyanez a szkript a `tractor_001` modellt `skidder.glb` néven másolja be. A vonszoló a kihordó egy változata: a darus markolóval egy fogásra rakodik, három rönköt húz a földön, a hátsó bogie kerekei nem látszanak. A modell hiányában a kihordó helyettesítő gépe rajzolódik.

**Látványgépek (kész, 2026-12-25):** a szkript a `wheeldozer_002`, `forklift_001`, `bulldozer_001`, `dump_truck_001` és `road_cone_001` modellt is bemásolja. A rönkrakodó és a targonca minden fűrészüzem mellett áll. A dózer, a billencs és két bója kb. 8 másodpercre megjelenik ott, ahol egy új út három egyenes, friss csempében végződik, és követi az út lejtését; az út ettől függetlenül azonnal elkészül. Modell hiányában egyik sem rajzolódik. A nyitott hibákat az [ismert hibák](ismert-hibak.hu.md) sorolja fel.

## Külső tartalomkönyvtár

A `FORESTYCOON_CONTENT_DIR` környezeti változó a csomag mappájára mutat (`models/`, `sound_fx/`, `derived/`, `own/`). Ha be van állítva, a játék és az editor közvetlenül onnan olvas; ami ott nincs, az a játék mellől jön. A projektekben a `Library/...` kezdetű útvonal a könyvtár egy fájlját jelenti.

- `own/models`, `own/step`: a `tools/cad/build_models.py` ide is ír, a repó mellett.
- `own/textures`: `dotnet run --project ForesTycoon.Diagnostics -- --export-textures <könyvtár>/own/textures`. A 256×256-os `surface-NN.png` fájlok felülírják a kódból készült felületeket.
- `derived`: az átalakító szkriptek kimenete.

Az editor Könyvtár oldalán modell köthető a fűrésztelephez, papírgyárhoz, erőműhöz, erdészethez, telephelyhez, az erdész autójához, a mozdonyhoz és a vasúti kocsihoz. A kötés a projekt `presentation.sceneModels` mezője (`file`, `turn` fokban, `scale` szorzó). A játék a modellt a szerep helyére illeszti; ha a fájl hiányzik, az alapmodellt rajzolja.
