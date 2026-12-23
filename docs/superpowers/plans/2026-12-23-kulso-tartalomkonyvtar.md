# Külső tartalomkönyvtár (1–2. szakasz) – megvalósítási terv

**Spec:** [2026-12-23-kulso-tartalomkonyvtar-design.md](../specs/2026-12-23-kulso-tartalomkonyvtar-design.md) · Végrehajtás: ugyanabban a munkamenetben, tesztekkel.

**Cél:** a játék és az editor a `FORESTYCOON_CONTENT_DIR` mappából olvas; az editor Könyvtár oldala listáz, megjelenít, lejátszik és a már köthető szerepekhez köt.

## Korlátok

- Megvásárolt fájl és személyes útvonal nem kerül a repóba.
- Könyvtár nélkül minden a mostani módon működik.
- `Assets/Licensed/...` útvonalú mentések érvényesek maradnak.

## Feladatok

- [x] **1. Feloldó** – `ForesTycoon.Engine/ContentFiles.cs`: `Root`, `Find(string file)`, `Find(string file, string root)`.
  `Library/x` → `<root>/x`; `Assets/Models/x` → `own/models/x`; `Assets/Licensed/x` → `derived/x`, majd `models/glb/Separate_assets_glb/x`; ha nincs ott, a játék melletti fájl. `..` és abszolút útvonal: `InvalidDataException`.
  Teszt: `ContentFilesTests` (sorrend, visszaesés, hiányzó könyvtár, kitörés a mappából).
- [x] **2. Betöltések átállítása** – minden modellbetöltés és az `AudioContent.Read` a feloldót használja.
- [x] **3. Saját textúrák** – `ProceduralSurfaceTextures.WithOwn(byte[] data, string folder)`: `surface-NN.png`, 256×256; hibás fájlnál a kódból készült réteg marad. `--export-textures <mappa>` írja ki őket. Teszt: oda-vissza azonos; hibás méret kimarad.
- [x] **4. Eszközök** – a generátor a repóba és az `own/` mappába is ír; az átalakítók `derived/`-be; `train_platform_003` és `Wind` a telepítőben.
- [x] **5. Editor** – `ContentLibrary` (lista), `PreviewTarget` (közös képpuffer), `ContentLibraryView` (oldal). Teszt: lista és csoportok; képernyőkép a szerkesztő füstpróbájából.

## Külön figyelendő

- A külső saját modell elavulhat a repóéhoz képest: a generátor mindkettőt írja.
- Sérült GLB vagy WAV: hibaüzenet az oldalon, az editor fut tovább.
- Nincs beállítva a könyvtár: az oldal megmondja, mit kell beállítani, és a szállított fájlokat mutatja.
- Oldalváltáskor a lejátszás leáll.
- Az épületszerepek köthetősége a 3. szakasz, itt nem készül el.
