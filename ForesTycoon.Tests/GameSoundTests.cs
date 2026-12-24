using System.Text.Json;
using ForesTycoon.Audio;
using ForesTycoon.Effects;
using ForesTycoon.Rules;
using OpenTK.Mathematics;

namespace ForesTycoon.Tests;

public sealed class GameSoundTests
{
    private sealed class MusicOutput : IMusicOutput
    {
        internal readonly List<string> Played = new();
        internal int Stops;
        public bool Playing { get; set; }
        public string? Failed { get; set; }
        public void Play(string file, float gain, double fade) { Played.Add(file); Playing = true; Failed = null; }
        public void Stop(double fade) { Stops++; Playing = false; }
        public void Update(double seconds, float volume, bool active) { }
        public void Dispose() { }
    }
    private sealed class ShotOutput : IOneShotOutput
    {
        internal readonly List<(string File, float Gain, Vector3? At)> Played = new();
        public void Prepare(IEnumerable<string> files) { }
        public void Play(string file, float gain, Vector3? at) => Played.Add((file, gain, at));
        public void Update() { }  public void Silence() => Played.Clear();
        public void Dispose() { }
    }

    private static readonly MusicState Spring = new(false, false, 0, .1), Rain = Spring with { RainMillimetresPerHour = 3 },
        Storm = Rain with { Storm = true }, Drama = Storm with { Drama = true };
    private static MusicBinding Lists(params (string Mood, string[] Tracks)[] own)
    {
        var moods = MusicMoods.All.ToDictionary(m => m.Key, _ => new MusicMood());
        foreach (var (mood, tracks) in own) moods[mood] = new() { Tracks = tracks };
        return new() { Shuffle = false, Moods = moods };
    }
    private static void Run(MusicDirector d, MusicState state, double seconds) { for (double t = 0; t < seconds; t += .25) d.Update(state, .25, 1, true); }

    [Fact]
    public void TheMostDramaticMoodWithATrackWins()
    {
        var all = new MusicDirector(new MusicOutput(), new(), _ => true);
        Assert.Equal(new[] { "spring", "rain", "storm", "drama" }, new[] { Spring, Rain, Storm, Drama }.Select(all.Choose));
        Assert.Equal(new[] { "spring", "summer", "autumn", "winter" }, new[] { 0, .3, .6, .99 }.Select(y => all.Choose(new(false, false, 0, y))));
        var some = new MusicDirector(new MusicOutput(), Lists(("spring", new[] { "s.wav" }), ("rain", new[] { "r.wav" })), _ => true);
        Assert.Equal("rain", some.Choose(Drama));
        Assert.Null(some.Choose(new(false, false, 0, .6)));
        Assert.False(new MusicDirector(new MusicOutput(), new(), _ => false).HasMusic);
        Assert.Null(new MusicDirector(new MusicOutput(), new() { Enabled = false }, _ => true).Choose(Drama));
    }

    [Fact]
    public void WeatherFlickerDoesNotChopTheMusicButDramaStartsAtOnce()
    {
        var output = new MusicOutput();
        var d = new MusicDirector(output, Lists(("spring", new[] { "s.wav" }), ("rain", new[] { "r.wav" }), ("drama", new[] { "d.wav" })), _ => true);
        Run(d, Spring, 5); Run(d, Rain, 20);
        Assert.Equal(new[] { "s.wav" }, output.Played);
        Run(d, Rain, 10);
        Assert.Equal(new[] { "s.wav", "r.wav" }, output.Played);
        Run(d, Drama, .25);
        Assert.Equal("d.wav", output.Played[^1]);
    }

    [Fact]
    public void APlaylistGoesRoundWithAPauseAndDropsABrokenTrack()
    {
        var output = new MusicOutput();
        var d = new MusicDirector(output, Lists(("spring", new[] { "a.wav", "b.wav" })), _ => true);
        Run(d, Spring, 1); output.Playing = false;
        Run(d, Spring, 10); Assert.Single(output.Played);
        Run(d, Spring, 10); Assert.Equal(new[] { "a.wav", "b.wav" }, output.Played);
        output.Playing = false; output.Failed = "b.wav";
        Run(d, Spring, 1); Assert.Equal("a.wav", output.Played[^1]);
        output.Playing = false; output.Failed = "a.wav";
        Run(d, Spring, 60); Assert.Equal(3, output.Played.Count);
        Assert.False(d.HasMusic);
    }

    [Fact]
    public void AShuffledListDoesNotRepeatATrackAtOnce()
    {
        var output = new MusicOutput();
        var d = new MusicDirector(output, Lists(("spring", new[] { "a.wav", "b.wav", "c.wav" })) with { Shuffle = true, Gap = 0 }, _ => true, new Random(1));
        for (int i = 0; i < 40; i++) { output.Playing = false; Run(d, Spring, .5); }
        Assert.True(output.Played.Count >= 40);
        Assert.All(output.Played.Zip(output.Played.Skip(1)), p => Assert.NotEqual(p.First, p.Second));
        Assert.Equal(3, output.Played.Distinct().Count());
    }

    [Fact]
    public void AnEventKeepsItsPauseAndFadesWithDistance()
    {
        var output = new ShotOutput();
        var player = new EventSoundPlayer(output, PresentationProfile.Default, _ => true);
        void Fall(float metres) => player.Raise(GameSounds.TreeFalls, new Vector3(metres * Engine.WorldScale.MetresToWorld, 0, 0), default, Matrix4.Identity, 1);
        Fall(5); Fall(5); Assert.Single(output.Played);
        player.Update(1); Fall(200); player.Update(1); Fall(5000);
        Assert.Equal(2, output.Played.Count);
        Assert.True(output.Played[1].Gain < output.Played[0].Gain);
        player.Raise(GameSounds.Click, null, default, Matrix4.Identity, 1);
        Assert.Null(output.Played[^1].At);
        player.Raise(GameSounds.TrainDeparts, null, default, Matrix4.Identity, 1);   // shipped without a file
        Assert.Equal(3, output.Played.Count);
    }

    [Fact]
    public void AProjectStoresOnlyTheSoundsItChangesAndAnOldOneGetsTheNew()
    {
        var data = new PresentationBindings(); data.Validate();
        var profile = new PresentationProfile(data);
        Assert.Equal(GameSounds.Events.Count, profile.EventSounds.Count);
        Assert.Contains("train.driving", profile.MachineSounds.Keys);
        Assert.DoesNotContain("train.driving", data.MachineSounds.Keys);
        Assert.DoesNotContain("train.driving", profile.Capture().MachineSounds.Keys);

        data.EventSounds[GameSounds.Click] = new() { Files = new[] { "Library/sound_fx/own.wav" } };
        data.Music.Moods["rain"] = new() { Tracks = new[] { "Library/sound_fx/Music/own.wav" } };
        var read = JsonSerializer.Deserialize<PresentationBindings>(JsonSerializer.Serialize(data))!; read.Validate();
        var changed = new PresentationProfile(read);
        Assert.Equal("Library/sound_fx/own.wav", changed.EventSounds[GameSounds.Click].Files.Single());
        Assert.Equal("Library/sound_fx/Music/own.wav", changed.Music.Mood("rain").Tracks.Single());
        Assert.NotEqual(profile.EventRevision, changed.EventRevision);
        Assert.NotEqual(profile.MusicRevision, changed.MusicRevision);
        var copy = read.Clone(); copy.Music.Moods.Clear();
        Assert.Single(read.Music.Moods);
    }

    [Fact]
    public void WrongKeysPathsAndNumbersAreRefused()
    {
        static void Refused(Action<PresentationBindings> change) { var d = new PresentationBindings(); change(d); Assert.Throws<InvalidDataException>(d.Validate); }
        Refused(d => d.EventSounds["no.such"] = new());
        Refused(d => d.EventSounds[GameSounds.Click] = new() { Files = new[] { "../a.wav" } });
        Refused(d => d.EventSounds[GameSounds.Click] = new() { Gain = double.NaN });
        Refused(d => d.Music.Moods["jazz"] = new());
        Refused(d => d.Music.Moods["rain"] = new() { Tracks = new[] { "a.mp3" } });
        Refused(d => d.Music = new() { Gap = -1 });
        Refused(d => d.MachineSounds.Remove("truck.driving"));
    }

    [Fact]
    public void OnlyWhatHappensAfterTheFirstLookSounds()
    {
        using var world = new GameWorld(TerrainSettings.Default.WithNodeSize(9, 42), enableRendering: false);
        world.PresentedEffects.Spawn(WorldEffectKind.RoadChanged, default);
        var heard = new List<string>(); var watcher = new WorldEventWatcher();
        void Look() => watcher.Watch(world, (key, _) => heard.Add(key));
        Look(); Assert.Empty(heard);
        world.PresentedEffects.Spawn(WorldEffectKind.StructurePlaced, default); world.PresentedEffects.Spawn(WorldEffectKind.ForestryRejected, default);
        Look(); Look();
        Assert.Equal(new[] { GameSounds.Build, GameSounds.Refused }, heard);
        Assert.False(watcher.Drama);
    }

    [Fact]
    public void AFireSoundsOnceBurnsAsOneSourceAndMakesDrama()
    {
        using var world = NaturalDisasterTests.ForestWorld(ForestSpecies.Pine);
        var heard = new List<string>(); var watcher = new WorldEventWatcher(); var sources = new List<ActorSoundSample>();
        void Look() => watcher.Watch(world, (key, _) => heard.Add(key));
        Look(); Assert.False(watcher.Drama);
        Assert.True(world.Disasters.Ignite(165, 1)); world.Disasters.Ignite(20, 1);
        Look(); Look();
        Assert.Equal(new[] { GameSounds.FireStarts }, heard);
        Assert.True(watcher.Drama);
        WorldEventWatcher.Collect(world, default, sources);
        Assert.Single(sources, s => s.Event == "fire.burning");
        heard.Clear(); watcher = new(); Look();   // a loaded game that already burns
        Assert.Empty(heard); Assert.True(watcher.Drama);
    }

    [Fact]
    public void TracksAreLevelledWithoutBoost()
    {
        static short[] Tone(int peak) => Enumerable.Range(0, 1000).Select(i => (short)(i % 2 == 0 ? peak : -peak)).ToArray();
        Assert.True(OpenAlMusicOutput.Level(Tone(16000)) < .3f);
        Assert.Equal(1, OpenAlMusicOutput.Level(Tone(1000)));
        Assert.Equal(1, OpenAlMusicOutput.Level(new short[10]));
    }
}
