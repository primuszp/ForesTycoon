using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

/// <summary>An estate the main menu offers: what the player reads before starting it, and whether it can go bankrupt.</summary>
internal sealed record Scenario(string Title, string Description, string StartsWith, string SceneFile, bool FreePlay, bool Recommended = false, bool Rival = false)
{
    /// <summary>The scene document beside the opening scene: the checkout's copy in a build, the shipped copy in a package.</summary>
    internal string Path() => System.IO.Path.Combine(
        System.IO.Path.GetDirectoryName(WorldLoader.OpeningScenePath()) ?? System.IO.Path.Combine(AppContext.BaseDirectory, "Content/Scenes"),
        System.IO.Path.GetFileName(SceneFile));
}

internal static class Scenarios
{
    /// <summary>How the rival of the next contest plays, as picked in the menu.</summary>
    internal static RivalLevel RivalLevel { get; set; } = RivalLevel.Skilled;

    internal static string LevelName(RivalLevel level) => level switch { RivalLevel.Beginner => "kezdő", RivalLevel.Hard => "kemény", _ => "haladó" };
    internal static string LevelTip(RivalLevel level) => level switch {
        RivalLevel.Beginner => "Havonta egyszer néz körül, üzemet nem alapít, és csak akkor vesz földet, ha a sajátján elfogyott a fa.",
        RivalLevel.Hard => "Hitelből is vesz földet, amint futja rá, és mindig a legértékesebb fát viszi el először.",
        _ => "Üzemeket alapít, és évente legfeljebb egy földrészletet vesz." };

    /// <summary>The working estate the first-steps card belongs to.</summary>
    internal static Scenario ForestYear { get; } =
        new("Erdőév – a hegyaljai birtok",
            "Működő birtok a hegy lábánál. Egy erdőév munkáján vezet végig: gyérítés, telepítés, ápolás, útbekötés és szállítás.",
            "Kijelölt erdőrészletek, gépudvar, fűrésztelep, kisvasút · öt éves cél · az Első lépések kártya vezet",
            "Content/Scenes/" + WorldLoader.ForestYearFile, FreePlay: false);

    internal static IReadOnlyList<Scenario> All { get; } = [
        new("Pályafutás – a Kettős-gerinc",
            "Egy vonszolós brigáddal és egy régi teherautóval kezded. A leszállított fa nyitja meg az új gépeket, épületeket és üzemeket.",
            "3 000 eFt, brigád, teherautó, rakodógép · fejlődési fa · a papírgyárig vezető út",
            "Content/Scenes/palyafutas.project.json", FreePlay: false, Recommended: true),
        new("Verseny – a Kettős-gerinc",
            "Ugyanaz a gerinc, de csak négy földrészlet a tiéd, négy pedig a gép vezette Hegyaljai Erdészeté. A többi az államé: aki előbb megveszi, azé. A 25. év végén az nyer, akinek többet ér a birtoka.",
            "3 000 eFt, 4 földrészlet (kb. 325 m³ álló fa) · földvásárlás · közös piac · csőd",
            "Content/Scenes/verseny.project.json", FreePlay: false, Rival: true),
        ForestYear,
        new("Tölgyes-fuvar",
            "Kis tölgyes birtok egyetlen feladattal: juttasd el az első tölgyrakományt a fűrésztelepre.",
            "Vágásérett tölgyes, rakodó, fűrésztelep · egy cél",
            OakHaulScenario.ScenePath, FreePlay: false),
        new("Tölgyes – telepítéstől a malomig",
            "Üres parcellától a fűrésztelepig: telepíts tölgyet, neveld fel, és szállítsd le az első rakományt.",
            "Üres parcella, fűrésztelep · egy cél · hosszabb játék",
            OakHaulScenario.PlantingScenePath, FreePlay: false),
        new("Kőris-patak és a Kettős-gerinc",
            "Nagy hegyvidéki terep két gerinccel és patakvölggyel. Nincs kitűzött cél: gazdálkodj, ahogy jólesik.",
            "Fűrésztelep, gépudvar, néhány út · szabad játék, csőd nélkül",
            "Content/Scenes/kettos-gerinc.project.json", FreePlay: true),
        new("Nyitóterep",
            "A játék nyitóterepe: mindent te építesz fel az első úttól az első szállítmányig.",
            "Erdő, utak és üzem nélkül · két cél · szabad játék, csőd nélkül",
            WorldLoader.OpeningSceneFile, FreePlay: true),
    ];

    /// <summary>The session a started scene begins with. A scene the menu does not offer is free play.</summary>
    internal static EstateSession SessionFor(string scenePath)
    {
        string file = scenePath == null ? null : System.IO.Path.GetFileName(scenePath.Replace('\\', '/'));
        var scenario = All.FirstOrDefault(known => string.Equals(System.IO.Path.GetFileName(known.SceneFile), file, StringComparison.OrdinalIgnoreCase));
        return scenario == null ? new() : new(Scene: scenario.Title, FreePlay: scenario.FreePlay);
    }
}
