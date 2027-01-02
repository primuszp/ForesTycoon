# ForesTycoon – felhasznált összetevők

Ez a jegyzék azt sorolja fel, amit a játék csomagja másoktól tartalmaz, a tárolóban fellelhető adatok alapján.
Nem jogi állásfoglalás. A „tisztázandó” sorok forrását vagy licencét a tároló nem rögzíti: ezekről a kiadás előtt
a tulajdonosnak kell döntenie. A projekt saját kódjának licencéről a `LICENSING.md` szól.

## Programkód

| Összetevő | Licenc | Megjegyzés |
| --- | --- | --- |
| DendroKit.Core (az Arbaro 1.9.9 fagenerátor C# változata; Arbaro: Wolfram Diestel, 2002) | GNU GPL 2 vagy későbbi | A játékba fordítva. Szöveg és jegyzék: `Licenses/DendroKit-GPL-2.0.txt`, `Licenses/DendroKit-NOTICE.md`. |
| Arbaro faparaméterek és a belőlük származtatott fafajkészletek | GNU GPL 2 | https://github.com/wdiestel/arbaro |
| OpenTK 4.9.4 (ablak, OpenGL, OpenAL-kötés) | MIT | https://github.com/opentk/opentk |
| ImGui.NET 1.91.6.1 és Dear ImGui (kezelőfelület) | MIT | https://github.com/ImGuiNET/ImGui.NET, https://github.com/ocornut/imgui |
| GLFW (`glfw3.dll`, az OpenTK ablakkezelője) | zlib/libpng | https://www.glfw.org |
| cimgui (`cimgui.dll`, a Dear ImGui C-kötése) | MIT | https://github.com/cimgui/cimgui |
| OpenAL Soft (`soft_oal.dll`, `openal32.dll`; a Silk.NET.OpenAL.Soft.Native 1.23.1 csomagból) | GNU LGPL 2 vagy későbbi | https://openal-soft.org – a két fájl ugyanaz a könyvtár, a játék mappájában kicserélhető. |
| .NET 8 futtatókörnyezet | MIT | https://github.com/dotnet/runtime |
| CadStroke árnyalórészletek (`shaders/common`, `cca2ed94` változat) | tisztázandó | A tároló a forrás változatát rögzíti, a licencét nem. |

## Modellek a játék mappájában

| Fájl | Mű és szerző | Licenc |
| --- | --- | --- |
| `Assets/Wildlife/elk.glb` | „Realistic Animated Elk 3D Model” – WildMesh 3D (https://sketchfab.com/WildMesh_3D) | CC BY 4.0 |
| `Assets/Wildlife/fish.glb` | „Animated Low poly Fish” – Atlas (https://sketchfab.com/Atlasmodels) | CC BY 4.0 |
| `Assets/Buildings/sawmill.glb` | „sawmill paropank” – kornilov-lenya (https://sketchfab.com/kornilov-lenya) | CC BY 4.0 |
| `Assets/Vehicles/log-truck.glb` | Egy „trucks_collection” csomag rönkszállítójából válogatva | forrás és licenc tisztázandó |
| `Assets/Models/*.glb` | A projekt saját modelljei (`tools/cad/build_models.py`, az emberek: `tools/figures`) | a projekté |

A CC BY 4.0 szövege: https://creativecommons.org/licenses/by/4.0/ – a modelleket a játékhoz átméreteztük és átalakítottuk.

## Fejlesztői szkriptek (a játék csomagjában nincsenek benne)

| Fájl | Forrás | Licenc |
| --- | --- | --- |
| `.agents/skills/forestycoon-figurak/scripts/` – `_bpyx.py`, `rig_check.py`, `loop_check.py`, `bake_action.py` | https://github.com/EL4CTEO/blender-skills | MIT, a szövege a `licenses` mappában |
| ugyanott – `review_render.py`, `compose_review.py`, `validate.py`, `roundtrip.py` | https://github.com/majidmanzarpour/blender-game-skills | MIT, a szövege a `licenses` mappában |

## Hangok a játék mappájában

| Fájl | Forrás | Licenc |
| --- | --- | --- |
| `Assets/Audio/estate/*.wav` | a tároló nem rögzíti | tisztázandó |

## Csak a „-library” csomagban

Az alapcsomag ezeket nem tartalmazza; a játék nélkülük egyszerűbb modellekkel és kevesebb hanggal fut.

| Tartalom | Forrás | Licenc |
| --- | --- | --- |
| `Assets/Licensed/*.glb` – erdészeti gépek, rönkrakások, kisvasút, üzemi épületek („Logging Facility” modellcsomag és a belőle készített változatok) | megvásárolt csomag; a fájlokban nincs szerzői vagy licencadat | továbbadhatósága tisztázandó |
| `Assets/Licensed/log-truck-textured.glb` | megvásárolt járműcsomagból átalakítva | továbbadhatósága tisztázandó |
| `Assets/Licensed/Audio/*.wav` – évszakok, eső, szél, mennydörgés, szarvas | megvásárolt hangcsomag | továbbadhatósága tisztázandó |
| `Library/sound_fx/**` – eseményhangok, géphangok, zene | megvásárolt hangcsomag | továbbadhatósága tisztázandó |

## Betűk

A játék a Windows saját betűkészleteit használja; betűfájlt nem tartalmaz.
