# Erdőév és erdei kisvasút megvalósítási terve

**Cél** — Működő erdei vasút, úthálózattól függő gazdálkodási év és használható térképszerkesztés.

**Felépítés** — A szimuláció a közös rönkkészletet és a gépudvari elérést használja. A szerkesztett kapcsolatokból és a játékos parancsaiból ugyanaz a pályatervező épít vonalat. A játék és az editor ugyanazokat a 3D-s modelleket és állapotot jeleníti meg.

**Technológia** — C#, .NET 8, xUnit, ImGui és a játék OpenGL megjelenítője.

**Terv** — docs/superpowers/specs/2026-12-12-forest-rail-design.md

## Közös feltételek

Engedélyezett munkák, újratöltéskor folytatható fuvar, külső assetek csak helyben. A szerkesztett világban a RailwayConnection From mezője a rakodó, To mezője az üzem. A RailLine Tiles tömbje az állomások közötti pálya, a Position csempeegységű helyzet.

## Ellenőrzési szempontok

Elzárt vagy sérült út, ütemezett munkák, idényváltás közbeni részrakomány, elutasított építési terv, közös készlet és hiányzó magáncsomag.

## 1. Gazdálkodási év
- [ ] Teszteld a gyérítést, a véghasználatot és a gépudvari elérést. Figyeld meg a sikertelen eseteket.
- [ ] A szimuláció parancsai, a processzor, a ForestYearSurvey és a mintabirtok szabályai közösen kövessék a két idényt.
- [ ] Futtasd az Erdőév tesztjeit és ellenőrizd a korábbi pályákat.

## 2. Vasút
- [ ] ForestRailTests először bizonyítsa a hiányzó működést. A ForestryLogistics.Railway tervezzen pályát és kezelje az átrakást. A SimulationWorld parancsai, a jelenet és a pillanatkép őrizzék meg a járatot.
- [ ] Mérd meg a bevételt, az út, a pálya és a közúti szállítás hatását, próbáld ki a mentést a fuvar közben.

## 3. Térképszerkesztés és megjelenítés
- [ ] A MapEditorView adjon közvetlen kapcsolatépítést és törlést. Teszteld a visszavonást és az újranyitást.
- [ ] A WorldContentRenderer rajzolja ki a pályát és a készletet követő vonatot. Ellenőrizd a jármű helyzetét és az opcionális helyi modelleket.

## 4. Kezelőfelület és kiadás
- [ ] A Viewport mutassa a pénzügyeket, a munkákat, a vasút állapotát és az építés előnézetét. A ForestYearScenario adjon használható mintát.
- [ ] Ellenőrizd a Release buildet, az editor és játék képét, az összes tesztet és a Gitbe kerülő fájlokat.
