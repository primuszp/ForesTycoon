# Modellek, mozgás és mozgáspróba – terv

**Cél.** A gépek mozgása valósághű legyen, a modellek fájlból jöjjenek, és az editorban látsszon, hogyan hat egy szabály a modellre.
Jóváhagyva: 2026-12-22.

## Nem cél
Modellszerkesztő, kulcskockás animációszerkesztő, új járművek, új fák. A megvásárolt modellek nem kerülnek a GitHubra
(`Assets/Licensed/`, git-ignored); a saját CAD-modellek igen (`Assets/Models/`).

## Megközelítés
| Kérdés | Választás | Elvetve |
| --- | --- | --- |
| 3D-s próba | kis valódi tesztvilág, a játék szimulációjával és kirajzolójával, képkockapufferbe | külön megtekintő: elszakadna a szabályoktól |
| Gépek kanyarodása | az útvonal és az idő marad, a vezető váz lekerekített íven megy, a hátsó csúszásmentesen követi | `RigPathFollower`: szűk helyen megáll |
| Rönk billegése | inga a fogás óta eltelt úton, minden képkockán újraszámolva | mentett ingaállapot: a mentést és a tekerést is bonyolítaná |
| Saját modellek | build123d-szkript → STEP és GLB | kézi Blender-munka: nem ismételhető |

## Szabályok
- A mozgás számai `Tune`-értékek magyar névvel, egységgel és határokkal; a kódba írt állandó csak alapértelmezés.
- A megjelenés nem ír vissza a szimulációba. Készlet és térfogat csak a szimulációban változik.
- Az inga a valódi, 24 mp-es rakodási ciklus idejében számol, így a játék gyorsabb tempója nem lendíti túl a rönköt.
- Leérkezéskor a billegés nulla, és a markoló csak ezután nyílik.
- Hiányzó modell vagy csont esetén marad a helyettesítő rajz; az editor megnevezi a hiányzó szerepet.

## Ellenőrizendő
Régi mentés betöltése; 180°-os visszafordulás; egycsempés út; hiányzó licencelt modell; próba közbeni szabályváltozás.

## Méretarányok (a felhasználó kérése, 2026-12-22)

A saját modellek méretaránya a megadott mappa művészek készítette modelljeihez igazodik, nem a valós méterekhez. Játék ez:
az út, a jármű és a fa látszódjon jól, a nagy üzem ne nyomja el őket. Tökéletes méretarány nem cél. Új modell előtt a mappa
hasonló darabjának befoglaló méretét és részletességét kell megmérni, és ahhoz viszonyítani.

## Rakodás és rönkök (a felhasználó döntése, 2026-12-22)

- A nem önrakodó jármű (nyerges, kamion, tehergépkocsi) mellé nem kerül külön rakodó: a rönkök felpattanva töltik a rakteret.
- A rönk átmérője a kivágott fáké; a vékony fa kötegben jelenik meg. A kész máglyák a megvett rönkmodellek alakjait viselik.

## Rakodó és út (a felhasználó kérése, 2026-12-22)

- Egy rönk sem ér az út padkája fölé, amíg a rakodón dolgoznak vele: sem a máglyán, sem a daruban (`LandingClearanceTests`).
- A máglya az út felőli sorral kezdődik, két rekeszben az út mentén, a további sorok az úttól távolodnak (`ForwarderLoading.Slot`).
- A kihordó a máglya és az út között áll (`TimberFrames.Dock`), rakodás előtt az utánfutójával együtt beegyenesedik.
- Közelítőnyomon lévő máglyánál a gép a nyomon áll. A processzor csak akkor dönt az útra, ha más szabad irány nincs.

## Kódból épített modellek leltára

| Volt | Lett |
| --- | --- |
| vadkerítés vonalakból | `fence-post`, `fence-panel`, `fence-fallen`; a kerítő algoritmus rakja és nyújtja őket |
| talpfa, távolságkő, sorompó, váltóállító, ütközőtábla, rakodó, pályaudvari ház | `rail-*`; a pálya algoritmusa rakja őket |
| helyettesítő mozdony és vagon | `rail-engine`, `rail-wagon`, forgóvázzal és kerekekkel |
| papírgyár, erőmű, erdészet, telephely, terepjáró, tűzoltóautó, máglya- és vágásjelző karó | azonos nevű fájlok |

Marad kódban, mert az algoritmus adja az alakját: sínszál, ágyazat és rézsű, vonókészülék, az épülő üzem (a készültséggel
nő), a rönkök, a rakomány ládái, valamint a gépek helyettesítő rajza, ha a megvett modell hiányzik.

A megvett, egy darabból álló mozdonyt és vagont a `RailCar` betöltéskor laza darabjai szerint bontja testre, forgóvázra és
kerékpárra; a fájl változatlan. Átalakítás: `tools/cad/build_models.py` (a GLB mellé `tools/cad/step/` alá STEP-et is ír,
ez nem kerül a tárba).
