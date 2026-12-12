# Éves birtokcélok és vasúti fuvarterv

Az [elfogadott terv](../specs/2026-12-12-estate-goals-design.md) végrehajtása C# és ImGui.NET környezetben, a meglévő küldetések és világmentések felhasználásával.

- [ ] A ForestRailTests mutassa meg az elvesző járatot. A TimberHaulDraft és a Viewport a kiválasztott vonal végpontjait előre kitölti. A visszalépés és a jóváhagyás külön tesztet kap.
- [ ] Az EstateGoalTests ellenőrizze a sikeres csempéket, a járhatóságot, az évváltást, az átvételt és a mentést. A SimulationWorld tárolja az évi munkát és a nyitó szállítási értéket. A RuleEntities tegye elérhetővé a négy mérőszámot.
- [ ] A ForestYearScenario adja a mintacélokat. A MissionEditorView mutassa együtt a négy küszöböt. Az Erdőnapló jelezze a teljesítést és a hiányt. Próbáld ki az editorban módosított értékeket a betöltött játékban.
- [ ] Release build, dotnet test, képes próba a játékban és az editorban. A helyi modelleket és a képernyőképeket hagyd a verziókezelésen kívül.
