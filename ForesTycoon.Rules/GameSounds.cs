using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ForesTycoon.Rules;

/// <summary>The one-shot sounds of a game event. With several files each occurrence picks one at random.</summary>
public sealed record EventSoundBinding
{
    public string[] Files { get; init; } = Array.Empty<string>();
    public bool Enabled { get; init; } = true;
    public double Gain { get; init; } = .6;
    /// <summary>Real seconds before the same event may sound again.</summary>
    public double Pause { get; init; } = .1;
}

/// <param name="Placed">Happens at a place on the map: it fades with the distance from the view.</param>
public sealed record GameSoundEvent(string Key, string Group, string Name, bool Placed, EventSoundBinding Default);

/// <summary>The game events that can have a sound. A project stores only the ones it changes.</summary>
public static class GameSounds
{
    public const string Click = "ui.click", Refused = "ui.refused", Plant = "action.plant", Harvest = "action.harvest", Build = "action.build",
        Road = "action.road", Terrain = "action.terrain", NewVehicle = "action.vehicle", Delivery = "estate.delivery", MissionReached = "estate.mission.reached",
        MissionFailed = "estate.mission.failed", Season = "estate.season", Notice = "estate.notice", Breakdown = "vehicle.breakdown", TrainDeparts = "train.departure",
        TreeFalls = "forest.treefall", StormBreaks = "forest.windthrow", FireStarts = "forest.fire", FireEnds = "forest.fire.out", Flood = "forest.flood";

    private static GameSoundEvent Event(string key, string group, string name, bool placed, double gain, double pause, params string[] files) =>
        new(key, group, name, placed, new() { Gain = gain, Pause = pause, Files = files.Select(f => "Library/sound_fx/" + f + ".wav").ToArray() });

    public static IReadOnlyList<GameSoundEvent> Events { get; } = new[] {
        Event(Click, "Műveletek", "Gombnyomás", false, .3, .05, "UI/UI_Click_v1"),
        Event(Refused, "Műveletek", "Elutasított művelet", false, .5, .5, "UI/UI_Error_v1"),
        Event(Plant, "Műveletek", "Erdőtelepítés", false, .5, .3, "UI/UI_Item_Drop_v1", "UI/UI_Item_Drop_v2"),
        Event(Harvest, "Műveletek", "Vágás kijelölve", false, .5, .3, "UI/UI_Confirm_v1"),
        Event(Build, "Műveletek", "Épület elkészült", false, .6, .5, "UI/UI_Reward_v1"),
        Event(Road, "Műveletek", "Útépítés", false, .5, .3, "UI/UI_Item_Equip_v1", "UI/UI_Item_Equip_v2"),
        Event(Terrain, "Műveletek", "Terepmunka", true, .5, .5, "Mountain/Small_Rocks_Falling_v1", "Mountain/Small_Rocks_Falling_v2"),
        Event(NewVehicle, "Műveletek", "Új jármű", false, .5, .5, "UI/UI_Item_Pickup_v1"),
        Event(Delivery, "Birtok", "Fa érkezett a malomba", false, .3, 20, "UI/UI_Reward_v2"),
        Event(MissionReached, "Birtok", "Küldetés teljesítve", false, .8, 1, "UI/UI_Quest_Complete_v1", "UI/UI_Quest_Complete_v2", "UI/UI_Quest_Complete_v3"),
        Event(MissionFailed, "Birtok", "Küldetés lejárt", false, .7, 1, "UI/UI_Locked"),
        Event(Season, "Birtok", "Évszakváltás", false, .5, 20, "UI/UI_Level_Up_v1"),
        Event(Notice, "Birtok", "Figyelmeztetés a naplóban", false, .4, 10, "UI/UI_Notification_v1"),
        Event(Breakdown, "Járművek és gépek", "Jármű meghibásodott", false, .6, 5, "UI/UI_Notification_v3"),
        Event(TrainDeparts, "Járművek és gépek", "Vonat indul", true, .6, 5),
        Event(TreeFalls, "Erdő", "Kivágott fa dől", true, .7, .3, "Forest/Branch_Snap_v1", "Forest/Branch_Snap_v2", "Forest/Branch_Snap_v3", "Forest/Branch_Snap_v4"),
        Event(StormBreaks, "Erdő", "A vihar vagy a hó fát dönt", true, .8, 1, "Forest/Trees_Creaking_v1", "Forest/Trees_Creaking_v2", "Forest/Trees_Creaking_v3"),
        Event(FireStarts, "Erdő", "Erdőtűz keletkezett", false, .8, 5, "Fire/Fire_Ignition_v1", "Fire/Fire_Ignition_v2"),
        Event(FireEnds, "Erdő", "Az erdőtűz kialudt", false, .7, 5, "Fire/Fire_Extinguishing_v1", "Fire/Fire_Extinguishing_v2"),
        Event(Flood, "Erdő", "Áradás", false, .7, 60, "Water/River_Water_Splash_v1", "Water/River_Water_Splash_v2") };

    public static GameSoundEvent Find(string key) => Events.FirstOrDefault(e => e.Key == key);

    internal static void Validate(Dictionary<string, EventSoundBinding> sounds)
    {
        if (sounds == null) throw new InvalidDataException("Hiányzó eseményhangok.");
        foreach (var (key, b) in sounds) {
            if (b == null || Find(key) == null || !(b.Gain is >= 0 and <= 1) || !(b.Pause is >= 0 and <= 600)) throw new InvalidDataException("Hibás eseményhang: " + key);
            ValidateFiles(b.Files, key);
        }
    }
    internal static void ValidateFiles(string[] files, string key)
    {
        if (files == null || files.Length > 64) throw new InvalidDataException("Hibás hanglista: " + key);
        foreach (string file in files) PresentationBindings.ValidateAssetPath(file, ".wav");
    }
}

public sealed record MusicMood
{
    public string[] Tracks { get; init; } = Array.Empty<string>();
    public bool Enabled { get; init; } = true;
    public double Gain { get; init; } = 1;
}

/// <summary>The background music: one playlist per mood. <see cref="Moods"/> stores only the playlists a project changes.</summary>
public sealed record MusicBinding
{
    public bool Enabled { get; init; } = true;
    public double Gain { get; init; } = .5;
    public bool Shuffle { get; init; } = true;
    /// <summary>Real seconds: crossfade, silence between two tracks, and the least a track plays before the mood may change it.</summary>
    public double Fade { get; init; } = 4;
    public double Gap { get; init; } = 15;
    public double MinimumPlay { get; init; } = 30;
    public Dictionary<string, MusicMood> Moods { get; init; } = new(StringComparer.Ordinal);

    public MusicMood Mood(string key) => Moods.TryGetValue(key, out var own) ? own : MusicMoods.All.First(m => m.Key == key).Default;
    internal void Validate()
    {
        if (Moods == null || !(Gain is >= 0 and <= 1) || !(Fade is >= 0 and <= 30) || !(Gap is >= 0 and <= 600) || !(MinimumPlay is >= 0 and <= 600))
            throw new InvalidDataException("Hibás zenebeállítás.");
        foreach (var (key, mood) in Moods) {
            if (mood == null || !(mood.Gain is >= 0 and <= 1) || !MusicMoods.All.Any(m => m.Key == key)) throw new InvalidDataException("Hibás zenei hangulat: " + key);
            GameSounds.ValidateFiles(mood.Tracks, key);
        }
    }
}

public static class MusicMoods
{
    public const string Drama = "drama", Storm = "storm", Rain = "rain";
    /// <summary>By index of the season; the estate year starts in spring.</summary>
    public static IReadOnlyList<string> Seasons { get; } = new[] { "spring", "summer", "autumn", "winter" };

    private static (string, string, string, MusicMood) Mood(string key, string name, string when, params string[] tracks) =>
        (key, name, when, new() { Tracks = tracks.Select(t => "Library/sound_fx/Music/" + t + ".wav").ToArray() });

    /// <summary>In order of precedence: the first one that applies and has a track plays.</summary>
    public static IReadOnlyList<(string Key, string Name, string When, MusicMood Default)> All { get; } = new[] {
        Mood(Drama, "Dráma", "Erdőtűz, vagy a vihar tömegesen dönti a fát. Minden mást megelőz.", "Jungle_Discovery", "Rainforest_Groove"),
        Mood(Storm, "Vihar", "Viharos időben.", "Hidden_Jungle_Sanctuary"),
        Mood(Rain, "Eső", "Amíg esik.", "Golden_Hour_Woodland", "Hidden_Jungle_Sanctuary"),
        Mood("spring", "Tavasz", "Tavasszal, ha nincs eső, vihar vagy tűz.", "High_Meadow_Winds", "Summit_Dawn"),
        Mood("summer", "Nyár", "Nyáron, ha nincs eső, vihar vagy tűz.", "High_Trails_and_Open_Skies", "Higher_Horizons", "Jungle_Vibes"),
        Mood("autumn", "Ősz", "Ősszel, ha nincs eső, vihar vagy tűz.", "Golden_Hour_Woodland", "Campfire_Dusk"),
        Mood("winter", "Tél", "Télen, ha nincs vihar vagy tűz.", "Campfire_Dusk", "Summit_Dawn") };
}
