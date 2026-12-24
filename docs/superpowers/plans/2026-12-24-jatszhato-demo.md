# Játszható demó – megvalósítási terv

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Letölthető, kicsomagolva futó Windows-demó: főmenü, bevezető kártya az Erdőév pályán, mentési helyek és automatikus mentés, éves értékelő csőddel és teljesítéssel, kiadási csomag.

**Architecture:** Minden új állapot a játék oldalán él (`ForesTycoon/App`, `ForesTycoon/UI`), a szimuláció és a mentésformátum nem változik. A birtok „keretállapota” (szabad játék, felszólítás, teljesítve, a kártya lépései, a lista adatai) egy kis leírófájlban utazik a mentés mellett. A döntési logika tiszta, ablak nélkül tesztelhető osztályokban van; a `Viewport` csak rajzol és hív.

**Tech Stack:** C# / .NET 8, OpenTK 4.9.4, ImGui.NET, xUnit, PowerShell.

**Spec:** `docs/superpowers/specs/2026-12-24-jatszhato-demo-design.md`

## Global Constraints

- Minden feladat végén: `dotnet build ForesTycoon.sln -c Release -warnaserror` 0 hiba, 0 figyelmeztetés; `dotnet run --project ForesTycoon -c Release -- --smoke-test` 0 kilépési kód.
- A teljes tesztkészlet tilos (20 perc); mindig `--filter`.
- A `WorldCheckpointData`, a `WorldSaveData` és a szabályprojekt formátuma nem változik. A szimulációs projektek (`Simulation`, `Ecology`, `Map`, `Rules`, `Engine`) ebben a tervben nem módosulnak, kivéve a 6. feladat egyetlen felsorolását, ha a név szerint kért fájl ott van.
- Kapcsolóval indított játék (`--scene-project`, `--world`, `--smoke-test`, `--capture-*`, `--profile-*`, `--oak-haul`, próbák) nem kap menüt, értékelő-, csőd- vagy teljesítésképernyőt, és nem ment automatikusan.
- Az új felület a `HudTheme` színeit, `GameIcons` ikonjait és a meglévő ablakmintákat használja; a szöveg magyar.
- Az `ArchitectureTests` zöld marad.
- Munkaág: `jatszhato-demo` (a `main`-ről). Commitüzenet végére nem kerül `Co-Authored-By` sor.

## Döntés a terv szintjén

A spec szerint a felszólítás, a szabad játék és a „teljesítve már megjelent” jelző „a mentés része (elhagyható mező)”. Ez a terv ezeket a mentés **mellé írt leírófájlba** (`<mentés>.session.json`) teszi, a lista adataival és a kártya állapotával együtt. Így a szimuláció és a mentésformátum érintetlen. Ára: aki csak a `.json` mentést másolja el, annál a birtok szabad játékként folytatódik.

## Review Focus

1. Régi mentés leírófájl nélkül: betölt, szabad játék, nincs csőd → `EstateSessionTests.AMissingSessionFileMeansFreePlay` (2. feladat).
2. Sérült vagy félbeírt leírófájl: a mentés ettől még betölt, a lista sora „ismeretlen” adatokkal látszik → `SaveSlotsTests.ADamagedSessionFileStillListsTheSave` (2. feladat).
3. Csőd felszólítás nélkül nem jöhet; egy jó évzárás törli a felszólítást → `EstateStakesTests` (4. feladat).
4. Kapcsolóval indított játék nem áll meg menün vagy képernyőn → `StartMenuTests.SwitchesBypassTheMenu` és a játék `--smoke-test` próbája (3. feladat).
5. Az alapcsomagba csak gitben lévő fájl kerül, a `-WithLibrary` csomagba csak a lista szerinti → `ContentManifestTests` és a script saját ellenőrzése (1., 6. feladat).

---

### Task 1: Verzió, ikon, kiadási script, próba a repón kívül (csak gitben lévő tartalommal)

**Files:**
- Modify: `Directory.Build.props` (`<Version>0.1.0</Version>`), `ForesTycoon/ForesTycoon.csproj` (`ApplicationIcon`, a verzió a szerelvénybe kerül), `ForesTycoon.Desktop/ForesTycoon.Desktop.csproj` (az `Assets/Licensed/**` másolása csak ha `$(PackLicensed)` != `false`; OpenAL Soft natív csomag), `ForesTycoon/World/WorldLoader.cs` (`OpeningScenePath`)
- Create: `ForesTycoon/App/GameVersion.cs`, `ForesTycoon/Assets/UI/forestycoon.ico`, `tools/publish-demo.ps1`
- Test: `ForesTycoon.Tests/GameVersionTests.cs`

**Interfaces:**
- Produces: `internal static class GameVersion { internal static string Text { get; } }` — a szerelvény `AssemblyInformationalVersion` értéke a `+commit` utótag nélkül, például `"0.1.0"`.
- `tools/publish-demo.ps1 [-WithLibrary] [-Output <mappa>]`: `dotnet publish ForesTycoon -c Release -r win-x64 --self-contained -p:PackLicensed=false` → `artifacts/demo/ForesTycoon-<verzió>-win-x64/` és `.zip`; ellenőrzi, hogy a mappában van `openal32.dll` vagy `soft_oal.dll`; a zipet ideiglenes mappába bontja, törli a `FORESTYCOON_CONTENT_DIR` változót a gyerekfolyamatban, futtatja `ForesTycoon.exe --smoke-test`-et, és nem 0 kilépési kódnál hibával áll meg. Semmit nem tölt fel. A `-WithLibrary` ág a 6. feladatban készül el; addig hibát ad, hogy még nincs kész.
- `OpeningScenePath()`: előbb az állomány melletti `Content/Scenes/opening.project.json`-t keresi, és csak utána megy fel a szülőmappákon (így a csomag nem függ attól, hogy egy tároló alatt van-e).

- [ ] **Step 1: Bukó teszt**

```csharp
public class GameVersionTests
{
    [Fact]
    public void TheVersionIsThreeNumbersWithoutTheCommit() =>
        Assert.Matches(@"^\d+\.\d+\.\d+$", GameVersion.Text);
}
```

- [ ] **Step 2:** futtatás `FullyQualifiedName~GameVersionTests` szűrővel → FAIL (nincs `GameVersion`).
- [ ] **Step 3:** Verzió, `GameVersion`, ikon (a meglévő felületi ikonokból vagy előnézeti képből készített `.ico`), a `Licensed` másolás feltétele, az OpenAL Soft natív csomag (ha a NuGet-csomag `soft_oal.dll` néven adja, a kiadás `openal32.dll` néven is az állomány mellé teszi), `OpeningScenePath` sorrendje.
- [ ] **Step 4:** `tools/publish-demo.ps1` megírása; futtatás → a csomag elkészül, a repón kívüli füstpróba 0-val lép ki. Ha a hangkönyvtár csomagja nem érhető el vagy nem tölt be, megállni és jelezni.
- [ ] **Step 5:** Global Constraints; commit: `Version, icon and a self-contained Windows package that is tried outside the repository`.

### Task 2: Mentési helyek, leírófájl, automatikus mentés, figyelmeztetés

**Files:**
- Create: `ForesTycoon/App/SaveSlots.cs`, `ForesTycoon/App/EstateSession.cs`
- Modify: `ForesTycoon/App/Viewport.cs` (a `QuickSave`/`QuickLoad` környéke: a mentés célja paraméter, automatikus mentés hónapfordulón, „nem mentett” jelző)
- Test: `ForesTycoon.Tests/SaveSlotsTests.cs`, `ForesTycoon.Tests/EstateSessionTests.cs`

**Interfaces:**
- Produces:

```csharp
internal enum SaveKind { Quick, Auto, Slot1, Slot2, Slot3 }

/// <summary>What the game keeps about an estate beside its save: the list row and the stakes.</summary>
internal sealed record EstateSession(string Scene = null, string Name = null, long Year = 0, int Month = 0, double Balance = 0,
    DateTime SavedUtc = default, bool FreePlay = true, bool Warned = false, bool CompletedShown = false,
    int FirstStepsDone = 0, bool FirstStepsClosed = false)
{
    internal static EstateSession Read(string saveFile);          // missing or damaged file: new EstateSession() (free play)
    internal void Write(string saveFile);                          // <saveFile>.session.json, written to a temp name and moved
}

internal sealed record SaveEntry(SaveKind Kind, string File, EstateSession Session, DateTime WrittenUtc);

internal static class SaveSlots
{
    internal static string File(string directory, SaveKind kind);  // quicksave.json, autosave.json, save-1.json … save-3.json
    internal static IReadOnlyList<SaveEntry> List(string directory); // existing files only, newest first; WrittenUtc from the save file
    internal static SaveEntry Latest(string directory);            // null when there is none
}
```

- A `quicksave.json` neve és helye változatlan (`SaveGamePath.Default` könyvtára a `directory`).
- `Viewport`: `Save(SaveKind kind, string name = null)` a mostani gyorsmentés útján (tick-határon, háttérírással), utána a leírófájl; `bool HasUnsavedProgress` (igaz, ha a legutóbbi mentés vagy betöltés óta lépett a szimuláció); automatikus mentés, amikor a naptári hónap vált, ha `autosave` be van kapcsolva, nincs folyamatban mentés, és a játék menüből indult (lásd Global Constraints).

- [ ] **Step 1: Bukó tesztek**

```csharp
public class SaveSlotsTests
{
    private static string Folder() => Directory.CreateTempSubdirectory("ft-saves").FullName;

    [Fact]
    public void TheQuickSaveKeepsItsName() => Assert.EndsWith("quicksave.json", SaveSlots.File("x", SaveKind.Quick));

    [Fact]
    public void TheListShowsExistingSavesNewestFirst()
    {
        string folder = Folder();
        File.WriteAllText(SaveSlots.File(folder, SaveKind.Slot2), "{}");
        File.SetLastWriteTimeUtc(SaveSlots.File(folder, SaveKind.Slot2), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.WriteAllText(SaveSlots.File(folder, SaveKind.Auto), "{}");
        File.SetLastWriteTimeUtc(SaveSlots.File(folder, SaveKind.Auto), new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(new[] { SaveKind.Auto, SaveKind.Slot2 }, SaveSlots.List(folder).Select(entry => entry.Kind));
        Assert.Equal(SaveKind.Auto, SaveSlots.Latest(folder).Kind);
    }

    [Fact]
    public void AnEmptyFolderHasNothingToContinue() => Assert.Null(SaveSlots.Latest(Folder()));

    [Fact]
    public void ADamagedSessionFileStillListsTheSave()
    {
        string folder = Folder(), save = SaveSlots.File(folder, SaveKind.Slot1);
        File.WriteAllText(save, "{}"); File.WriteAllText(save + ".session.json", "{ not json");
        var entry = Assert.Single(SaveSlots.List(folder));
        Assert.True(entry.Session.FreePlay);
        Assert.Null(entry.Session.Scene);
    }
}

public class EstateSessionTests
{
    [Fact]
    public void AMissingSessionFileMeansFreePlay() =>
        Assert.True(EstateSession.Read(Path.Combine(Directory.CreateTempSubdirectory("ft-session").FullName, "none.json")).FreePlay);

    [Fact]
    public void ASessionTravelsBesideItsSave()
    {
        string save = Path.Combine(Directory.CreateTempSubdirectory("ft-session").FullName, "save-1.json");
        var written = new EstateSession("erdoev", "Első birtok", 3, 9, -1250.5, new DateTime(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc), FreePlay: false, Warned: true, FirstStepsDone: 4);
        written.Write(save);
        Assert.Equal(written, EstateSession.Read(save));
    }
}
```

- [ ] **Step 2:** futtatás → FAIL (nincsenek a típusok).
- [ ] **Step 3:** `SaveSlots`, `EstateSession` megírása; a `Viewport` mentése paraméteres lesz, a `Ctrl+S`/`Ctrl+L` viselkedése változatlan.
- [ ] **Step 4:** `--filter "FullyQualifiedName~SaveSlotsTests|FullyQualifiedName~EstateSessionTests|FullyQualifiedName~SavedWorld"` → PASS; Global Constraints.
- [ ] **Step 5:** Commit: `Three named saves, a monthly autosave and a session file beside each save`.

### Task 3: Főmenü, szünetmenü, pályalista, beállítások, névjegy

**Files:**
- Create: `ForesTycoon/App/StartMenu.cs` (állapot és döntések), `ForesTycoon/App/Viewport.Menu.cs` (rajzolás), `ForesTycoon/App/Scenarios.cs`
- Modify: `ForesTycoon/App/GameLauncher.cs`, `ForesTycoon/App/Viewport.cs` (Esc, indulás állva), `ForesTycoon/App/Viewport.Hud.cs` (a sarokmenü pálya- és mentéssorai helyett **Menü** sor)
- Test: `ForesTycoon.Tests/StartMenuTests.cs`

**Interfaces:**
- Consumes: `SaveSlots`, `EstateSession`, `Viewport.Save`, `HasUnsavedProgress` (2. feladat); `GameVersion.Text` (1. feladat).
- Produces:

```csharp
internal sealed record Scenario(string Title, string Description, string StartsWith, string SceneFile, bool FreePlay, bool Recommended = false);

internal static class Scenarios
{
    /// <summary>Erdőév first (recommended, stakes on), the two oak estates (stakes on), Kettős-gerinc and the opening (free play).</summary>
    internal static IReadOnlyList<Scenario> All { get; }
}

internal static class StartMenu
{
    /// <summary>The menu opens at start only for a plain launch: no scene, world, smoke, capture, profile or probe switch.</summary>
    internal static bool ShowsAtStart(string[] args, bool hasProbe);
}
```

- `Viewport`: `menuOpen` állapot; nyitva a szimuláció áll (`simulationClock.IsPaused`), bezáráskor az előző állapot áll vissza. Indításkor nyitva, ha `ShowsAtStart`. **Esc** nyitja, ha a meglévő Esc-kezelők (betöltés megszakítása, gesztus, lánc, rögzített csempe, kijelölés) egyike sem fogyasztotta el és a megfigyelő eszköz az aktív; nyitott menünél az Esc bezárja (kivéve az induló főmenüt).
- Lapok: fő (Folytatás – csak ha `SaveSlots.Latest != null`; Új játék; Betöltés; Beállítások; Névjegy; Kilépés; szünetmenüként elöl Vissza a játékba és Mentés), pályalista, betöltés (sor: hely neve, `Session.Scene`/`Name`, év és hónap, egyenleg, helyi idő; leíró nélkül „ismeretlen birtok”), mentés (három hely, névmezővel), beállítások (a meglévő hangerő-, némítás- és famodell/részletesség-vezérlők ugyanazokra a változókra kötve, plusz „Automatikus mentés” és „Éves értékelő” kapcsoló), névjegy (`GameVersion.Text`, a `THIRD-PARTY-NOTICES.md` szövege, ha az állomány mellett van).
- Új játék, betöltés és kilépés előtt, ha `HasUnsavedProgress`: **Mentés és folytatás / Folytatás mentés nélkül / Mégse** (a mentés a gyorsmentés helyére megy).
- Pálya indítása: a meglévő `NextSceneProject` úton; az új birtok `EstateSession`-je a `Scenario.FreePlay` értékét kapja. A szabad játék lap a mostani véletlen térkép-, erdőtípus- és méretválasztást hívja (`RegenerateTerrain`, `MapSizeMenuItem`).

- [ ] **Step 1: Bukó tesztek**

```csharp
public class StartMenuTests
{
    [Fact]
    public void APlainLaunchOpensTheMenu() => Assert.True(StartMenu.ShowsAtStart([], hasProbe: false));

    [Theory]
    [InlineData("--smoke-test")]
    [InlineData("--scene-project")]
    [InlineData("--world")]
    [InlineData("--oak-haul")]
    [InlineData("--capture-frame")]
    [InlineData("--capture-seasons")]
    [InlineData("--profile-frames")]
    public void SwitchesBypassTheMenu(string argument) => Assert.False(StartMenu.ShowsAtStart([argument, "x"], hasProbe: false));

    [Fact]
    public void AProbeBypassesTheMenu() => Assert.False(StartMenu.ShowsAtStart([], hasProbe: true));

    [Fact]
    public void TheForestYearIsTheRecommendedStartAndHasStakes()
    {
        var first = Scenarios.All[0];
        Assert.True(first.Recommended);
        Assert.False(first.FreePlay);
        Assert.Contains("erdoev", first.SceneFile);
        Assert.All(Scenarios.All, scenario => Assert.True(File.Exists(WorldLoader.ResolveSceneProjectPath(scenario.SceneFile)), scenario.SceneFile));
    }
}
```

- [ ] **Step 2:** futtatás → FAIL.
- [ ] **Step 3:** `Scenarios`, `StartMenu`, a menü rajzolása és bekötése.
- [ ] **Step 4:** `--filter "FullyQualifiedName~StartMenuTests|FullyQualifiedName~ArchitectureTests"` → PASS; Global Constraints; próba valódi ablakban: indítás kapcsoló nélkül → a menü látszik, Új játék → Erdőév betölt, Esc → szünetmenü, Mentés → a hely megjelenik a Betöltés lapon. Ha a munkamenetből nem lehet valódi ablakot kattintani, ezt a végső jelentés „nem ellenőriztem” sorába kell írni.
- [ ] **Step 5:** Commit: `Main menu and pause menu: scenarios with descriptions, saves, settings and about`.

### Task 4: Éves értékelő, csőd, teljesítés

**Files:**
- Create: `ForesTycoon/App/EstateStakes.cs`, `ForesTycoon/App/Viewport.YearReview.cs`
- Modify: `ForesTycoon/App/Viewport.Lodge.cs` (a `TrackSeason` évzárási ága az új értékelőt is hívja)
- Test: `ForesTycoon.Tests/EstateStakesTests.cs`

**Interfaces:**
- Consumes: `EstateSession` (2. feladat); `world.YearClosing`, `world.Balance`, `world.Tuning[Tune.CreditLimit]`, a küldetések állapota (`MissionState`).
- Produces:

```csharp
internal enum YearOutcome { Fine, Warned, Bankrupt }

internal sealed record YearReview(long Year, double Income, double Spent, double Balance, double Delivered, double PlantedHectares,
    double StockChange, int GoalsReached, int Goals, YearOutcome Outcome, bool Completed, string Verdict);

internal static class EstateStakes
{
    /// <summary>At or beyond the credit line at a year close: a warning the first time, bankruptcy the next. Free play never warns.</summary>
    internal static (EstateSession Session, YearOutcome Outcome) AtYearClose(EstateSession session, double balance, double creditLimit);

    /// <summary>Shown once: the scene has missions and every one is reached at this year close.</summary>
    internal static (EstateSession Session, bool Completed) Completion(EstateSession session, IReadOnlyList<MissionState> missions);
}
```

- „A kereten vagy azon túl”: `balance <= -creditLimit` (a hitelkeret pozitív szám, az egyenleg negatív oldalán).
- Az értékelő ablak megállítja a szimulációt és a **Tovább** gombra folytatja, a meglévő évszakkártya mintájára (`showSeasonCard`); kimarad, ha a beállítás ki van kapcsolva, vagy a játék nem menüből indult. A csőd- és a teljesítésképernyő a beállítástól függetlenül megjelenik (menüből indult játékban). Csődnél: **Mentés betöltése / Új játék / Folytatás szabad játékként** (ez `FreePlay = true`, `Warned = false`). Felszólított birtoknál a felső sávban állandó jelzés.
- `Verdict`: egy mondat a `GoalsReached`/`Goals` és az egyenlegváltozás alapján; a küszöböket az építő választja, a szöveg magyar.

- [ ] **Step 1: Bukó tesztek**

```csharp
public class EstateStakesTests
{
    private static readonly EstateSession Staked = new(FreePlay: false);

    [Fact]
    public void TheFirstYearAtTheCreditLineOnlyWarns()
    {
        var (session, outcome) = EstateStakes.AtYearClose(Staked, -30000, 30000);
        Assert.Equal(YearOutcome.Warned, outcome);
        Assert.True(session.Warned);
    }

    [Fact]
    public void ASecondYearAtTheCreditLineIsBankruptcy() =>
        Assert.Equal(YearOutcome.Bankrupt, EstateStakes.AtYearClose(Staked with { Warned = true }, -31000, 30000).Outcome);

    [Fact]
    public void AGoodYearClearsTheWarning()
    {
        var (session, outcome) = EstateStakes.AtYearClose(Staked with { Warned = true }, -29999, 30000);
        Assert.Equal(YearOutcome.Fine, outcome);
        Assert.False(session.Warned);
    }

    [Fact]
    public void FreePlayNeverWarns() =>
        Assert.Equal(YearOutcome.Fine, EstateStakes.AtYearClose(new EstateSession(), -90000, 30000).Outcome);

    [Fact]
    public void AnEstateIsCompletedOnceWhenEveryMissionIsReached()
    {
        var (session, completed) = EstateStakes.Completion(Staked, [MissionState.Reached, MissionState.Reached]);
        Assert.True(completed);
        Assert.False(EstateStakes.Completion(session, [MissionState.Reached, MissionState.Reached]).Completed);
    }

    [Theory]
    [InlineData(new MissionState[0])]
    [InlineData(new[] { MissionState.Reached, MissionState.Active })]
    [InlineData(new[] { MissionState.Reached, MissionState.Failed })]
    public void NoMissionsOrAnOpenOneIsNotCompletion(MissionState[] missions) =>
        Assert.False(EstateStakes.Completion(Staked, missions).Completed);
}
```

- [ ] **Step 2:** futtatás → FAIL.
- [ ] **Step 3:** `EstateStakes` és az értékelő, csőd- és teljesítésképernyő megírása és bekötése a `TrackSeason` évzárási ágába; a meglévő naplósor (`AddYearCard`) megmarad.
- [ ] **Step 4:** `--filter "FullyQualifiedName~EstateStakesTests"` → PASS; Global Constraints (a füstpróba nem állhat meg képernyőn).
- [ ] **Step 5:** Commit: `A yearly review, a warned bankruptcy and an estate-completed screen`.

### Task 5: Első lépések kártya

**Files:**
- Create: `ForesTycoon/App/FirstSteps.cs`, `ForesTycoon/App/Viewport.FirstSteps.cs`
- Test: `ForesTycoon.Tests/FirstStepsTests.cs`

**Interfaces:**
- Consumes: `EstateSession.FirstStepsDone`, `FirstStepsClosed` (2. feladat); a világból: bekötött részletek száma, az éves beültetett terület, jóváhagyott gyérítés, kiadott fuvar, leszállított faanyag; a `Viewport`-ból: történt-e mentés.
- Produces:

```csharp
/// <summary>What the card reads from the estate each frame.</summary>
internal readonly record struct FirstStepsFacts(int ConnectedCompartments, int StartConnected, int PlantedTiles, bool ThinningApproved, bool HaulOrdered, double Delivered, bool Saved);

internal static class FirstSteps
{
    internal const int Count = 6;
    internal static readonly (string Title, string Hint)[] Steps;   // the six lines of the spec, in order
    /// <summary>The steps done so far never go back: a step counts once its fact is true and every earlier one is done.</summary>
    internal static int Done(int doneBefore, FirstStepsFacts facts);
}
```

- Sorrend és feltétel: 1 `ConnectedCompartments > StartConnected`; 2 `PlantedTiles > 0`; 3 `ThinningApproved`; 4 `HaulOrdered`; 5 `Delivered >= 1`; 6 `Saved`. A `StartConnected` a pálya induló értéke (a kártya első képkockáján rögzítve, a leíróban tárolva nem kell: új birtoknál a kezdőérték, betöltött birtoknál a `FirstStepsDone` már hordozza az 1. lépést).
- A kártya csak akkor látszik, ha a pálya az Erdőév (`Scenario` szerint), a birtok menüből indult vagy betöltött, `FirstStepsDone < Count` és nincs bezárva. A **Mutasd** gomb a meglévő kameraugrást és eszközmegnyitást hívja (a naplókártyák mintájára). A 6. lépés után egy záró sor az Erdőnapló éves céljaira mutat, majd a kártya eltűnik. A szünetmenüben „Első lépések” sor nyitja újra.

- [ ] **Step 1: Bukó tesztek**

```csharp
public class FirstStepsTests
{
    private static readonly FirstStepsFacts Start = new(1, 1, 0, false, false, 0, false);

    [Fact]
    public void NothingIsDoneAtTheStart() => Assert.Equal(0, FirstSteps.Done(0, Start));

    [Fact]
    public void StepsCountInOrder()
    {
        Assert.Equal(1, FirstSteps.Done(0, Start with { ConnectedCompartments = 2 }));
        Assert.Equal(0, FirstSteps.Done(0, Start with { PlantedTiles = 3 }));          // planting before the road does not skip step 1
        Assert.Equal(2, FirstSteps.Done(1, Start with { PlantedTiles = 3 }));
        Assert.Equal(6, FirstSteps.Done(0, new FirstStepsFacts(2, 1, 3, true, true, 1.5, true)));
    }

    [Fact]
    public void DoneStepsNeverGoBack() => Assert.Equal(4, FirstSteps.Done(4, Start));

    [Fact]
    public void ThereAreSixSteps() => Assert.Equal(FirstSteps.Count, FirstSteps.Steps.Length);
}
```

- [ ] **Step 2:** futtatás → FAIL.
- [ ] **Step 3:** `FirstSteps` és a kártya megírása; a múló tények (gyérítés jóváhagyva, fuvar kiadva, mentve) a `FirstStepsDone` számlálóban rögzülnek.
- [ ] **Step 4:** `--filter "FullyQualifiedName~FirstStepsTests"` → PASS; Global Constraints; kézi próba az Erdőév pályán: a kártya látszik, az 1. lépés a közelítőnyom megépítése után kipipálódik.
- [ ] **Step 5:** Commit: `First steps card on the forest-year estate`.

### Task 6: Tartalomlista, `-WithLibrary` csomag, licencek, olvasnivaló, csendes hiányjelzés

**Files:**
- Create: `ForesTycoon/App/ContentManifest.cs`, `THIRD-PARTY-NOTICES.md`, `tools/demo/OLVASSEL.txt`
- Modify: `ForesTycoon/App/GameLauncher.cs` (`--list-content`), a név szerint kért megvásárolt fájlokat ma szétszórva megnevező rajzolók (`RailwayRenderer`, `ForestMachineRenderer`, `VehicleRenderer`, `WorldContentRenderer`, gépmodellek): a fájlnevek egy közös felsorolásból jönnek; `ForesTycoon/Audio` (a hiányzó hang összesített jelzése); `tools/publish-demo.ps1`; `ForesTycoon.Desktop/ForesTycoon.Desktop.csproj` (a két szövegfájl a kimenetbe)
- Test: `ForesTycoon.Tests/ContentManifestTests.cs`

**Interfaces:**
- Produces:

```csharp
internal static class ContentManifest
{
    /// <summary>Licensed files the code asks for by name; the renderers read their names from here.</summary>
    internal static IReadOnlyList<string> NamedInCode { get; }
    /// <summary>Every "Library/…" and "Assets/Licensed/…" path the game can load: rule project, shipped scenes and NamedInCode. Sorted, no duplicates.</summary>
    internal static IReadOnlyList<string> Files(IEnumerable<string> projectJsons);
}
```

- `ForesTycoon.exe --list-content` soronként kiírja `ContentManifest.Files(alap-szabályprojekt + minden szállított pálya)` eredményét és 0-val kilép, ablak nélkül.
- `publish-demo.ps1 -WithLibrary`: a listát a kiadott állománytól kéri; minden sort a `ContentFiles.Find` szabálya szerint old fel a helyi `FORESTYCOON_CONTENT_DIR`-ből, illetve a `ForesTycoon/Assets/Licensed` mappából, és a csomagba `Library/…`, illetve `Assets/Licensed/…` alá másolja; a végén kiírja a bemásolt és a hiányzó fájlokat; a csomag neve `…-win-x64-library`. Más fájl onnan nem kerül be.
- `THIRD-PARTY-NOTICES.md`: DendroKit/Arbaro (GPL v2-or-later), OpenTK, ImGui.NET, OpenAL Soft (LGPL), a CC BY modellek a GLB-metaadatukban szereplő szerzővel, a megvásárolt hang- és modellcsomagok megnevezése „csak a -library csomagban” megjegyzéssel; `log-truck.glb` és `ThirdParty/CadStroke` „forrás és licenc tisztázandó” megjegyzéssel. Adatot csak a tárolóban fellelhető forrásból; ami nincs meg, az „tisztázandó”.
- Hiányzó hangfájl: fájlonként legfeljebb egyszer jegyzi fel a játék, és az indulás végén egy sorban összesíti (`N hangfájl hiányzik; a játék nélkülük fut.`), a fájlonkénti „Audio cue … skipped” sorok helyett.

- [ ] **Step 1: Bukó tesztek**

```csharp
public class ContentManifestTests
{
    [Fact]
    public void OnlyLibraryAndLicensedPathsAreListed()
    {
        var files = ContentManifest.Files(["""{"a":"Library/sound_fx/UI/UI_Click.wav","b":"Assets/Models/fence-post.glb","c":"Assets/Licensed/depot.glb","d":"Library/sound_fx/UI/UI_Click.wav"}"""]);
        Assert.Contains("Library/sound_fx/UI/UI_Click.wav", files);
        Assert.Contains("Assets/Licensed/depot.glb", files);
        Assert.DoesNotContain("Assets/Models/fence-post.glb", files);
        Assert.Equal(files.Distinct().OrderBy(file => file, StringComparer.Ordinal), files);
    }

    [Fact]
    public void FilesNamedInCodeAreAlwaysListed() =>
        Assert.All(ContentManifest.NamedInCode, file => Assert.Contains(file, ContentManifest.Files([])));

    [Fact]
    public void NoListedPathLeavesItsFolder() =>
        Assert.All(ContentManifest.Files([File.ReadAllText(Path.Combine(RepositoryRoot(), "ForesTycoon.Rules/GameRules/default.project.json"))]),
            file => Assert.False(file.Contains("..") || Path.IsPathRooted(file), file));
}
```

(`RepositoryRoot()` az `ArchitectureTests` mintájára.)

- [ ] **Step 2:** futtatás → FAIL.
- [ ] **Step 3:** `ContentManifest`, a közös felsorolás bekötése a rajzolókba (viselkedés nem változik), `--list-content`, a hiányjelzés összesítése.
- [ ] **Step 4:** A két szövegfájl, a script `-WithLibrary` ága.
- [ ] **Step 5:** `--filter "FullyQualifiedName~ContentManifestTests|FullyQualifiedName~Audio"` → PASS; Global Constraints; commit: `The game lists the content it can load; the library package, notices and a player readme`.

---

## Záró ellenőrzés

- [ ] `dotnet build ForesTycoon.sln -c Release -warnaserror`
- [ ] `dotnet test ForesTycoon.Tests -c Release --filter "FullyQualifiedName~GameVersionTests|FullyQualifiedName~SaveSlotsTests|FullyQualifiedName~EstateSessionTests|FullyQualifiedName~StartMenuTests|FullyQualifiedName~EstateStakesTests|FullyQualifiedName~FirstStepsTests|FullyQualifiedName~ContentManifestTests|FullyQualifiedName~ArchitectureTests|FullyQualifiedName~SavedWorld"`
- [ ] `dotnet run --project ForesTycoon -c Release -- --smoke-test`
- [ ] `./tools/publish-demo.ps1` → csomag, a repón kívüli füstpróba 0
- [ ] `./tools/publish-demo.ps1 -WithLibrary` → csomag, a bemásolt és hiányzó fájlok listája, a repón kívüli füstpróba 0
- [ ] A kész csomag elindítása kézzel a repón kívül: menü, Új játék → Erdőév, Első lépések kártya, mentés és betöltés.
- [ ] `README.hu.md` és `README.md`: rövid szakasz a főmenüről, a mentési helyekről, az éves értékelőről és a csomag készítéséről.
