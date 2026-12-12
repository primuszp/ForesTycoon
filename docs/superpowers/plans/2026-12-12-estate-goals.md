# Éves birtokcélok és vasúti fuvarterv

Az [elfogadott terv](../specs/2026-12-12-estate-goals-design.md) végrehajtása C# és ImGui.NET környezetben, a meglévő küldetések és világmentések felhasználásával.

- [x] A ForestRailTests mutassa meg az elvesző járatot. A TimberHaulDraft és a Viewport a kiválasztott vonal végpontjait előre kitölti. A visszalépés és a jóváhagyás külön tesztet kap.
- [x] Az EstateGoalTests ellenőrizze a sikeres csempéket, a járhatóságot, az évváltást, az átvételt és a mentést. A SimulationWorld tárolja az évi munkát és a nyitó szállítási értéket. A RuleEntities tegye elérhetővé a négy mérőszámot.
- [x] A ForestYearScenario adja a mintacélokat. A MissionEditorView mutassa együtt a négy küszöböt. Az Erdőnapló jelezze a teljesítést és a hiányt. Próbáld ki az editorban módosított értékeket a betöltött játékban.
- [x] Release build, dotnet test, képes próba a játékban és az editorban. A helyi modelleket és a képernyőképeket hagyd a verziókezelésen kívül.

## Ellenőrzés

- A hegyaljai próba során a mentett birtokon 0,09765625 ha telepítés, ugyanennyi ápolás és 4,26 m³ vasúti átvétel után három cél teljesült. A Felső-rét bekötése maradt hátra.
- A visszatöltés, az átrajzolt részlethatár, a nyom kopása és javítása, a márciusi évváltás és a részben lerakodott teherautó utáni vasúti fuvar is külön próbát kapott.
- A kezdő és a betöltött birtokon 1280 × 720 képponton látható mind a négy cél. Az editor élő nézetét 1600 × 960 képponton ellenőriztük.
