# Egységes játékmotor: a négy motorprojekt mint kiadható egység

2026-12-24 · első kör a kiadás felé; a játszható demó (főmenü, bevezetés, tét, csomagolás) a második kör, külön tervvel.

## Szándék

A ForesTycoon alatt már van egy majdnem tiszta motor, de ma csak a játék tudja használni: a típusai belsők, a mintaprogram `InternalsVisibleTo` kivétellel fordul, a szerkesztő pedig a játék mellett saját ablak- és rajzolási kódot futtat. A cél, hogy a motor egy kívülről használható, tesztekkel körülhatárolt egység legyen, amelyre a játék és a szerkesztő ugyanúgy épül. Ez az alapja annak, hogy a játék később lépésenként kiadható legyen.

## Mi a motor

Négy projekt: `ForesTycoon.Engine` (órák, fix lépés, rendszerek, ütemezés), `ForesTycoon.Rendering` (GPU-eszköz, pufferek, shaderek), `ForesTycoon.Platform` (ablak, képkockaóra, felület, hanglejátszás), `ForesTycoon.Models` (GLB-betöltés, csontváz, animáció, rajzolás).

Minden más játék: `Rules`, `Ecology`, `TreeModels`, `Map`, `Effects`, `Simulation`, `Desktop`, a játék és a szerkesztő. A `Map` és az `Effects` erdő- és időjárásfogalmakra épül, ezért játékkódnak számít; általánosítani akkor érdemes, amikor egy második játék kéri.

## Célok

1. **Nyilvános felület.** A motor négy projektjében nyilvános lesz minden típus, amelyre egy külső programnak szüksége van ablak nyitásához, fix lépésű léptetéshez, rajzoláshoz, felülethez, GLB-modell betöltéséhez és rajzolásához, valamint hang lejátszásához. A `samples/EngineSample` kikerül a `Rendering` és a `Platform` `InternalsVisibleTo` listájáról, és így is fordul.
2. **A minta a teljes motort bizonyítja.** Az `EngineSample` a mostani háromszög és panel mellett betölt és kirajzol egy GLB-modellt, és lejátszik egy WAV-hangot. A két fájlt a játék gitben lévő saját tartalmából hivatkozza (nem másolat). A `--smoke-test` ezeket is ellenőrzi; hangeszköz nélkül a hang kimarad, a próba ettől nem bukik.
3. **Nincs erdészeti tudás a motorban.** A játék oldalára kerül: a `Rendering` fafaj-specifikus levélmintái (`ProceduralSurfaceTextures`), a `Daylight` erdőévből számoló része, valamint az `Engine` `ContentFiles` osztályából a környezeti változó neve és a tartalommappák (ezeket a játék adja át). A motorban marad, mert a `Models` és a rajzolási sor erre épül: a `Daylight` mint a nap- és égszín tárolója, az `ISurfaceVisuals`, a megvilágítás, a légkör és a nedvesség árnyalása (`OpenGlWeatherShading`), a `RenderContext` és a `DioramaPostProcess`. Megvilágított, időjárásos jelenet rajzolása motorképesség. A `SurfaceKind` és a `RenderLayer` ebben a körben a helyén marad: a nyilvános rajzolási sor kulcsai, szétszedésük a képet kockáztatná.
4. **A szerkesztő a közös ablakon fut.** Az `EditorWindow` ugyanazzal az ablakbeállítással és megjelenítő-eszközzel dolgozik, mint a játék (`RenderBackendSelection.Window`, `RenderDevice`, a platform `Present` hívása); közvetlen `GL.*` és `SwapBuffers` nem marad benne. A szerkesztő többi közvetlen GL-kódja (`PreviewTarget`, `TreePreviewRenderer`, `MotionTrialRenderer`, a `ContentLibraryView` GL-része) változatlan tartalommal a `ForesTycoon.Editor/OpenGl` mappába költözik; átírásuk `RenderDevice`-ra nem része a körnek.
5. **Egy nézetépítő.** A vetítés és a `RenderContext` felépítése egy közös helyen történik; a játék `Viewport`-ja és az `EditorWorldPreview` ezt hívja.
6. **A határ tesztben rögzül.** Az `ArchitectureTests` kiegészül:
   - a négy motorprojekt csak egymásra és külső csomagra hivatkozhat (a meglévő engedélylista szerint), a `Map` és az `Effects` hivatkozásai is rögzítve;
   - a motorban tiltott a játékszókincs a típusnevekben, egész PascalCase szóként (a mostani Forest/Tree/Bark mellé: Species, Timber, Mill, Truck, Harvest); a szabály a `Models` projektre is kiterjed; tagnevekre és forrásszövegre nem vonatkozik;
   - a „GL csak az `OpenGl` mappákban" szabály a szerkesztőre is érvényes;
   - a `ForesTycoon.EngineSample` egyik motorprojekt `InternalsVisibleTo` listáján sem szerepel. A játék, a szerkesztő és a diagnosztika ebben a körben a listán marad: a nyilvános felületet a minta igénye szabja meg, nem a játéké.

## Nem cél

- NuGet-csomag, külön repó, a projektek átnevezése.
- A négy projekt összevonása egy szerelvénybe.
- A `Map` és az `Effects` általánosítása.
- A `SurfaceKind` és a `RenderLayer` szétválasztása motor- és játékrészre.
- A játékprojektek levétele a motor `InternalsVisibleTo` listáiról.
- Második megjelenítő háttér.
- A szerkesztő tesztvilág-léptetésének (`SandboxSession`) átírása; csak az ablak, a rajzolás és a nézetépítés közös.
- A demó köre: főmenü, bevezetés, csőd, mentési helyek, hangok csomagolása, kiadási script, licencdöntés.

## Ami kudarc lenne

- Megváltozik a játék képe vagy viselkedése, vagy egy régi mentés, illetve szabályprojekt nem nyílik meg.
- A szimulációs könyvtárak grafikus vagy ablakkezelő függőséget kapnak.
- Bármelyik lépés után nem indul a játék vagy a szerkesztő.

## Megkötések

- Minden lépés után fordul a megoldás `-warnaserror` mellett, és indul a játék.
- A teljes tesztkészlet 20 perc; lépésenként csak célzott tesztek futnak (`--filter`).
- A mentésformátum és a szabályprojekt formátuma nem változik.
- A típusok névtere megmaradhat, amikor egy fájl a motorból a játékba költözik, ha ez kisebb változtatás; a tiltott szókincs tesztje a szerelvényre vonatkozik.

## Megközelítések

**A. Kijelölés és rögzítés (ezt választottam).** A négy projekt marad, nyilvános felületet kap, a játékfogalmak kiköltöznek, a szerkesztő a közös ablakra kerül, a tesztek rögzítik a határt. Kis, egyenként ellenőrizhető lépések; a játék végig játszható.

**B. Összevonás egy `ForesTycoon.Engine` szerelvénybe.** Egy DLL, egyszerűbb leírni. Ára: az `Engine` ma grafikamentes, ezért a szimuláció ablak nélkül fut; összevonva az OpenTK minden szimulációs könyvtárba bekerülne, és a névterek, projektfájlok nagy része változna.

**C. A terep és az időjárás beemelése is.** Így lenne valóban általános motor, de a `Map` és az `Effects` szétválasztása hetek munkája, és ma nincs második játék, amely kérné.

A sorrendről (előbb a motor, utána a demó) a tulajdonos döntött; a megközelítést (A) én választottam, mert a tulajdonos az eredményről beszélt, nem a módról.

## Amit az építő dönt el

- Pontosan mely típusok lesznek nyilvánosak: a mérce az, amit a minta és a játék kívülről használ; ami csak a motoron belül kell, belső marad.
- A kiköltöző fájlok helye a játék oldalán (a `ForesTycoon/Rendering` meglévő szerkezete szerint).
- A közös nézetépítő neve és helye.
- A lépések sorrendje; javasolt: 6. teszt vázlata → 3 → 1–2 → 4 → 5 → a tesztek végleges szigorítása.

## Ellenőrzés

- `dotnet build ForesTycoon.sln -c Release -warnaserror`
- `dotnet test ForesTycoon.Tests -c Release --filter "FullyQualifiedName~ArchitectureTests"` és az érintett területek célzott tesztjei
- `dotnet run --project samples/EngineSample -c Release -- --smoke-test`
- `dotnet run --project ForesTycoon -c Release -- --smoke-test`
- a szerkesztő meglévő ablakpróbái a `ForesTycoon.Diagnostics` alatt (`WindowLifecycleSmokeTest`, `RuleEditorSmokeTest`)
