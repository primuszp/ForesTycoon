# Egységes játékmotor – megvalósítási terv

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A négy motorprojekt (Engine, Rendering, Platform, Models) a játék nélkül, kivételezés nélkül használható legyen, a játék és a szerkesztő ugyanarra az ablakra és nézetépítésre épüljön, és ezt tesztek rögzítsék.

**Architecture:** A projektek maradnak. Az erdészeti tudás (évszakfény, levélminták, tartalommappák) a motorból a `ForesTycoon/` alá költözik, amelyet a `ForesTycoon.Desktop` fordít. A mintaprogramhoz szükséges típusok nyilvánosak lesznek. A szerkesztő ablaka a játék ablakplatformját és `RenderDevice`-át használja.

**Tech Stack:** C# / .NET 8, OpenTK 4.9.4 (OpenGL 3.3, OpenAL), ImGui.NET, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-24-egyseges-motor-design.md`

## Global Constraints

- Minden feladat végén: `dotnet build ForesTycoon.sln -c Release -warnaserror` 0 hibával és 0 figyelmeztetéssel, és `dotnet run --project ForesTycoon -c Release -- --smoke-test` 0 kilépési kóddal.
- A teljes tesztkészletet tilos futtatni (20 perc); mindig `--filter`.
- A mentés- és a szabályprojekt-formátum nem változik; a játék képe és viselkedése nem változik.
- A szimulációs könyvtárak (`Engine`, `Rules`, `Ecology`, `TreeModels`, `Map`, `Simulation`) nem kapnak grafikus vagy ablakkezelő függőséget.
- Fájl költöztetése `git mv`-vel történik. A költöző típus névtere megmaradhat, ha az `EachLibraryKeepsItsOwnNamespace` teszt engedi; ha nem, a célprojekt névterét kapja.
- Munkaág: `egyseges-motor` (a `main`-ről). A commitüzenetek végére nem kerül `Co-Authored-By` sor.
- Nem része: `SurfaceKind` és `RenderLayer` szétszedése, a játékprojektek levétele a motor `InternalsVisibleTo` listáiról, a `SandboxSession` átírása, a szerkesztő GL-kódjának átírása `RenderDevice`-ra.

## Review Focus

1. Tartalomkönyvtár beállítva és beállítatlanul: a `Library/…`, `Assets/Models/…`, `Assets/Licensed/…` útvonalak ugyanoda oldódnak fel, mint eddig → a `ContentFilesTests` változatlan állításokkal fut tovább (3. feladat).
2. Abszolút vagy `..`-t tartalmazó tartalomútvonal továbbra is `InvalidDataException` → ugyanott (3. feladat).
3. A mintaprogram hangeszköz nélküli gépen (CI): a füstpróba a hangot kihagyja és 0-val lép ki (4. feladat).
4. A szerkesztő rejtett ablakkal és 1-nél nagyobb képpontaránnyal: a meglévő `WindowLifecycleSmokeTest` és `RuleEditorSmokeTest` fut le (5. feladat).
5. A játék és a szerkesztő vetítése bitre egyezik a mostanival, fél képpontos igazítással és anélkül is → `WorldViewTests` (6. feladat).

---

### Task 1: Az évszakfény számítása a játékhoz kerül

**Files:**
- Modify: `ForesTycoon.Rendering/Daylight.cs` (marad: `DaylightState`, `Daylight.Neutral`, `Daylight.Current`, `Daylight.Override`)
- Create: `ForesTycoon/Rendering/SeasonLight.cs`
- Modify: a `Daylight.At` és `Daylight.DaysPerYear`/`StartHour` hívói (`ForesTycoon/`, `ForesTycoon.Editor/`, `ForesTycoon.Diagnostics/`, `ForesTycoon.Tests/DaylightTests.cs`)
- Test: `ForesTycoon.Tests/ArchitectureTests.cs`

**Interfaces:**
- Produces: `internal static class SeasonLight` a `ForesTycoon` névtérben: `const double DaysPerYear = 12`, `const double StartHour = 0.33`, `static DaylightState At(double forestYears)`, `static DaylightState At(float yearFraction, float dayFraction, float summer)`. A törzsek változatlanul költöznek (a `SeasonGround` segéddel együtt).

- [ ] **Step 1: Bukó teszt** az `ArchitectureTests`-ben:

```csharp
[Fact]
public void TheGpuCoreHoldsTheLightButNotTheCalendar()
{
    var daylight = Renderer.GetType("ForesTycoon.Rendering.Daylight", true);
    Assert.Empty(daylight.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Where(m => m.Name == "At"));
    Assert.Null(daylight.GetField("DaysPerYear", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));
}
```

- [ ] **Step 2:** `dotnet test ForesTycoon.Tests -c Release --filter "FullyQualifiedName~TheGpuCoreHoldsTheLightButNotTheCalendar"` → FAIL.
- [ ] **Step 3:** A két `At`, a `SeasonGround`, a `DaysPerYear` és a `StartHour` átkerül a `SeasonLight`-ba; a hívók `SeasonLight.`-ra váltanak. A `DaylightTests` állításai nem változnak, csak a hívott típus.
- [ ] **Step 4:** `dotnet test ForesTycoon.Tests -c Release --filter "FullyQualifiedName~ArchitectureTests|FullyQualifiedName~DaylightTests"` → PASS; Global Constraints fordítás és füstpróba.
- [ ] **Step 5:** Commit: `Season light is computed by the game; the GPU core only holds the frame's light`.

### Task 2: A fafajok levélmintái a játékhoz kerülnek

**Files:**
- Move: `ForesTycoon.Rendering/OpenGl/ProceduralSurfaceTextures.cs` → `ForesTycoon/Rendering/OpenGl/ProceduralSurfaceTextures.cs`
- Test: `ForesTycoon.Tests/ArchitectureTests.cs`

**Interfaces:**
- Produces: ugyanaz a `ProceduralSurfaceTextures` osztály, a `ForesTycoon.Desktop` szerelvényben; tagjai és viselkedése változatlan.

- [ ] **Step 1: Bukó teszt:**

```csharp
[Fact]
public void SpeciesLeafPatternsBelongToTheGame()
{
    Assert.DoesNotContain(Renderer.GetTypes(), type => type.Name == "ProceduralSurfaceTextures");
    Assert.Contains(Desktop.GetTypes(), type => type.Name == "ProceduralSurfaceTextures");
}
```

- [ ] **Step 2:** futtatás a teszt nevével szűrve → FAIL.
- [ ] **Step 3:** `git mv`; a hiányzó `using` sorok pótlása. Ha a fájl a `Rendering` olyan belső tagját használja, amelyet a `Desktop` nem lát, az a tag `internal` marad (a `Desktop` rajta van a `Rendering` `InternalsVisibleTo` listáján).
- [ ] **Step 4:** `--filter "FullyQualifiedName~ArchitectureTests|FullyQualifiedName~GraphicsBackendTests"` → PASS; fordítás és füstpróba.
- [ ] **Step 5:** Commit: `Species leaf patterns move from the GPU core to the game`.

### Task 3: A tartalomútvonalak a játékhoz kerülnek; a motor szókincse és a Map határa rögzül

**Files:**
- Move: `ForesTycoon.Engine/ContentFiles.cs` → `ForesTycoon/App/ContentFiles.cs`
- Modify: `ForesTycoon.Models/ImportedSceneAsset.cs` (a 32. sor körül) és a példányosítói
- Modify: `ForesTycoon.Tests/ContentFilesTests.cs` (csak `using`), `ForesTycoon.Tests/ArchitectureTests.cs`

**Interfaces:**
- Produces: `ContentFiles` változatlan tagokkal a `ForesTycoon.Desktop` szerelvényben. Az `ImportedSceneAsset` már feloldott, teljes útvonalat kap: a `ContentFiles.Find(path)` hívás a hívókhoz kerül.

- [ ] **Step 1: Bukó tesztek.** A meglévő `TheEngineModulesNameNothingOfTheForest` helyére:

```csharp
private static readonly string[] GameWords = ["Forest", "Tree", "Bark", "Species", "Timber", "Mill", "Truck", "Harvest"];

[Fact]
public void TheEngineModulesNameNothingOfTheForest()
{
    var platform = Assembly.Load("ForesTycoon.Platform");
    foreach (var assembly in new[] { Engine, Renderer, platform, Models })
        Assert.Empty(assembly.GetTypes().Where(type => !type.Name.StartsWith('<'))
            .Where(type => System.Text.RegularExpressions.Regex.Split(type.Name, "(?<=[a-z0-9])(?=[A-Z])").Intersect(GameWords).Any())
            .Select(type => type.FullName));
}

[Fact]
public void ContentPathsBelongToTheGame() => Assert.DoesNotContain(Engine.GetTypes(), type => type.Name == "ContentFiles");

[Fact]
public void TheMapIsGameCodeOverEngineEcologyAndRules() =>
    Assert.Empty(References(typeof(ForesTycoon.TerrainMap).Assembly).Where(name => name.StartsWith("ForesTycoon.", StringComparison.Ordinal))
        .Except(["ForesTycoon.Engine", "ForesTycoon.Ecology", "ForesTycoon.Rules"]));
```

A `TerrainMap` névterét és a platform szerelvény betöltésének módját a fájl meglévő mintájához kell igazítani. Ha a szóvizsgálat a motorban ma is létező, jogos típust talál, a típust nem átnevezni kell, hanem megállni és jelezni.

- [ ] **Step 2:** futtatás `FullyQualifiedName~ArchitectureTests` szűrővel → a `ContentPathsBelongToTheGame` FAIL.
- [ ] **Step 3:** `git mv`, névtér igazítása, hívók `using` sorai; az `ImportedSceneAsset` a kapott útvonalat tölti be.
- [ ] **Step 4:** `--filter "FullyQualifiedName~ArchitectureTests|FullyQualifiedName~ContentFilesTests"` → PASS (a `ContentFilesTests` állításai változatlanok); fordítás és füstpróba.
- [ ] **Step 5:** Commit: `Content paths are the game's; the engine names nothing of the forest and the map's references are fixed`.

### Task 4: Nyilvános motorfelület, és a minta modellt rajzol és hangot játszik

**Files:**
- Modify: `samples/EngineSample/Program.cs`, `samples/EngineSample/EngineSample.csproj`
- Modify: `ForesTycoon.Rendering/ForesTycoon.Rendering.csproj`, `ForesTycoon.Platform/ForesTycoon.Platform.csproj` (az `InternalsVisibleTo Include="ForesTycoon.EngineSample"` sor törlése)
- Modify: a négy motorprojekt azon típusai, amelyeket a minta használ (`internal` → `public`)
- Test: `ForesTycoon.Tests/ArchitectureTests.cs`

**Interfaces:**
- Produces: nyilvános típusok legalább: `FixedStepClock`; `PlatformWindow`, `WindowBackend`, `IRenderWindowPlatform`, `OpenGlWindowPlatform`, `ImGuiController`, `OpenGlImGuiRenderer`, `OpenAlPlayback`, `PcmWave`, `OpenAlOneShotOutput` (és amit a konstruktora kér); `RenderDevice`, `IGraphicsBackend`, `OpenGlGraphicsBackend`, `VertexBuffer`, `PrimitiveTopology` és a csúcstípus; `AnimatedGlbModel`, `IModelRenderBackend`, `ModelRenderBackends`, az OpenGL-modellrajzoló. Ami egy nyilvános szignatúrában szerepel, szintén nyilvános lesz; más nem.
- A minta tartalma: `ForesTycoon/Assets/Models/rail-engine.glb` és `ForesTycoon/Assets/Audio/estate/saw.wav`, a csproj-ban `Content Include` + `Link` + `CopyToOutputDirectory` hivatkozással (nem másolat). A csproj a `ForesTycoon.Models` projektre is hivatkozik.

- [ ] **Step 1: Bukó teszt:**

```csharp
[Theory]
[InlineData("ForesTycoon.Engine")]
[InlineData("ForesTycoon.Rendering")]
[InlineData("ForesTycoon.Platform")]
[InlineData("ForesTycoon.Models")]
public void TheSampleUsesTheEngineLikeAnOutsider(string project) =>
    Assert.DoesNotContain("ForesTycoon.EngineSample", File.ReadAllText(Path.Combine(RepositoryRoot(), project, project + ".csproj")));
```

- [ ] **Step 2:** futtatás → FAIL a `Rendering` és a `Platform` sorára.
- [ ] **Step 3:** A két `InternalsVisibleTo` sor törlése; a fordítási hibák mentén a szükséges típusok és tagok `public`-ká tétele.
- [ ] **Step 4:** A minta bővítése. `LoadScene`: a modell betöltése és rajzolójának létrehozása; a hang megnyitása `try`-ban. `RenderScene`: a modell kirajzolása a háromszög mellé (jobb képfél). Új tulajdonságok: `internal bool SawModel` (a jobb képfél közepének képpontja eltér a háttérszíntől), `internal bool SoundSkipped`. Füstpróbában: ha `!SawModel` → `"The model was not drawn."` és 1; ha a hangeszköz megnyitása kivételt dob → `Console.WriteLine("No audio device: sound skipped.")`, a kilépési kód ettől nem változik.
- [ ] **Step 5:** `dotnet run --project samples/EngineSample -c Release -- --smoke-test` → 0; `--filter "FullyQualifiedName~ArchitectureTests"` → PASS; fordítás és a játék füstpróbája.
- [ ] **Step 6:** Commit: `The engine has a public surface: the sample draws a model and plays a sound without access to internals`.

### Task 5: A szerkesztő a közös ablakon fut, GL-kódja egy mappában

**Files:**
- Modify: `ForesTycoon.Editor/EditorWindow.cs`
- Move: `ForesTycoon.Editor/PreviewTarget.cs`, `TreePreviewRenderer.cs`, `MotionTrialRenderer.cs` → `ForesTycoon.Editor/OpenGl/`
- Create: `ForesTycoon.Editor/OpenGl/ContentLibraryView.OpenGl.cs` (a `ContentLibraryView` GL-t hívó tagjai `partial` osztályrészként, változatlan törzzsel); ugyanez a minta minden további szerkesztőfájlra, amelyet a teszt megnevez
- Test: `ForesTycoon.Tests/ArchitectureTests.cs`

**Interfaces:**
- Consumes: `RenderBackendSelection.Window.CreateSettings(title, size, visible, drawableSamples)`, `RenderBackendSelection.Window.Present(window)`, `RenderDevice.SetViewport(w, h)`, `RenderDevice.Clear(color)`.

- [ ] **Step 1: Bukó teszt:** a `NativeGraphicsStayInsideBackendImplementations` `[InlineData]` sorai közé a `"ForesTycoon.Editor"` könyvtár felvétele (a meglévő sorok mintájára).
- [ ] **Step 2:** futtatás → FAIL, a GL-t használó szerkesztőfájlok felsorolásával.
- [ ] **Step 3:** `EditorWindow`: a konstruktor `RenderBackendSelection.Window.CreateSettings("ForesTycoon – Világszerkesztő", new(1600, 960), visible, drawableSamples: 0)`-t ad át; a `ClearEditorFrame` és a betöltőág törlése `RenderDevice.SetViewport` + `RenderDevice.Clear(new(.08f, .1f, .12f, 1))`; a `SwapBuffers()` helyén `RenderBackendSelection.Window.Present(this)`; az `OpenTK.Graphics.OpenGL` `using` törlése. Ha a `CreateSettings` a mostani beállításoktól eltérő ablakot adna (verzió, profil), megállni és jelezni.
- [ ] **Step 4:** A többi fájl költöztetése, illetve `partial` részre bontása; törzs nem változik.
- [ ] **Step 5:** `--filter "FullyQualifiedName~ArchitectureTests"` → PASS; fordítás; a szerkesztő két ablakpróbája a `ForesTycoon.Diagnostics` meglévő kapcsolóival (`WindowLifecycleSmokeTest`, `RuleEditorSmokeTest`; a kapcsolók neve a `DiagnosticsProgram.cs`-ben) → 0.
- [ ] **Step 6:** Commit: `The editor window draws through the game's window platform; its native graphics live in one folder`.

### Task 6: Egy nézetépítő a játéknak és a szerkesztőnek

**Files:**
- Create: `ForesTycoon/Camera/WorldView.cs`
- Modify: `ForesTycoon/App/Viewport.cs` (a 232. és a 309. sor környéke), `ForesTycoon.Editor/EditorWorldPreview.cs` (50. és 67. sor környéke)
- Test: `ForesTycoon.Tests/WorldViewTests.cs`

**Interfaces:**
- Produces, `internal static class WorldView` a `ForesTycoon` névtérben:
  - `static Matrix4 Projection(double left, double bottom, float width, float height, float zoom, float near, float far, bool pixelCentred)` — `pixelCentred` esetén a játék mostani képlete: `pc = 0.5f / zoom`, szélek `left - pc … left + (width - 1) / zoom + pc`; különben `left … left + width / zoom`.
  - `static RenderContext Context(double totalSeconds, float deltaSeconds, ulong frame, TClock clock, float tilt, float yaw, double left, double bottom, float width, float height, float zoom, float pixelsPerWorldUnit, bool showNodeMarker = false, bool showTileHighlight = false, float nodeMarkerRadius = 0)` — `TClock` az a szimulációs óratípus, amelyet ma mindkét hívó átad (`PresentationTimeSeconds`, `Tick`, `InterpolationAlpha`, `MotionInterpolationAlpha`); `ViewMax = left + width / zoom`, `bottom + height / zoom`.

- [ ] **Step 1: Bukó teszt:**

```csharp
public class WorldViewTests
{
    [Fact]
    public void TheGameProjectionKeepsItsHalfPixelAlignment()
    {
        float zoom = 8, pc = .5f / zoom;
        Assert.Equal(Matrix4.CreateOrthographicOffCenter(10 - pc, 10 + 1279 / zoom + pc, 20 - pc, 20 + 719 / zoom + pc, -500, 500),
            WorldView.Projection(10, 20, 1280, 720, zoom, -500, 500, pixelCentred: true));
    }

    [Fact]
    public void TheEditorProjectionCoversTheWholePreview() =>
        Assert.Equal(Matrix4.CreateOrthographicOffCenter(10, 10 + 800 / 4f, 20, 20 + 600 / 4f, -1000, 1000),
            WorldView.Projection(10, 20, 800, 600, 4, -1000, 1000, pixelCentred: false));

    [Fact]
    public void TheContextSpansTheVisibleWorld()
    {
        var context = WorldView.Context(1, .016f, 7, new SimulationClock(), 30, 45, 10, 20, 800, 600, 4, 4);
        Assert.Equal((10d, 20d, 210d, 170d), (context.ViewMinX, context.ViewMinY, context.ViewMaxX, context.ViewMaxY));
        Assert.Equal((30f, 45f, 4f, 7ul), (context.CameraTilt, context.CameraYaw, context.PixelsPerWorldUnit, context.FrameIndex));
    }
}
```

A `-500, 500` helyén a `Viewport` `Z_NEAR`/`Z_FAR` értéke áll; a `new SimulationClock()` helyén a tényleges óratípus alapállapota.

- [ ] **Step 2:** futtatás `FullyQualifiedName~WorldViewTests` szűrővel → FAIL (nincs `WorldView`).
- [ ] **Step 3:** `WorldView` megírása; a `Viewport` és az `EditorWorldPreview` ezt hívja. A `Viewport` megtartja az `AnimationSeconds` beállítását és a jelölők kiszámítását, csak az eredményt adja át.
- [ ] **Step 4:** `--filter "FullyQualifiedName~WorldViewTests|FullyQualifiedName~ArchitectureTests"` → PASS; fordítás; a játék füstpróbája; a szerkesztő `RuleEditorSmokeTest` próbája.
- [ ] **Step 5:** Commit: `The game and the editor build their view in one place`.

---

## Záró ellenőrzés

- [ ] `dotnet build ForesTycoon.sln -c Release -warnaserror`
- [ ] `dotnet test ForesTycoon.Tests -c Release --filter "FullyQualifiedName~ArchitectureTests|FullyQualifiedName~DaylightTests|FullyQualifiedName~ContentFilesTests|FullyQualifiedName~WorldViewTests|FullyQualifiedName~GraphicsBackendTests"`
- [ ] `dotnet run --project samples/EngineSample -c Release -- --smoke-test`
- [ ] `dotnet run --project ForesTycoon -c Release -- --smoke-test`
- [ ] A `docs/architecture.md` projekt-táblájában egy sor arról, hogy a motor a négy projekt, és mi került a játékhoz.
