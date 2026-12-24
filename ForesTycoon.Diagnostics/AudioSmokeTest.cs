using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ForesTycoon.Audio;

namespace ForesTycoon;

// Generates its own test tone. No purchased assets, graphics window or external content needed.
internal static class AudioSmokeTest
{
    internal static void Run()
    {
        string root = Path.Combine(Path.GetTempPath(), "forestycoon-audio-" + Guid.NewGuid());
        Directory.CreateDirectory(root);
        try {
            using (var w = new BinaryWriter(File.Create(Path.Combine(root, "tone.wav")), Encoding.ASCII)) {
                const int frames = 4800;
                void Tag(string text) => w.Write(Encoding.ASCII.GetBytes(text));
                Tag("RIFF"); w.Write(36 + frames * 2); Tag("WAVE"); Tag("fmt "); w.Write(16);
                w.Write((ushort)1); w.Write((ushort)1); w.Write(48000); w.Write(96000); w.Write((ushort)2); w.Write((ushort)16);
                Tag("data"); w.Write(frames * 2);
                for (int i = 0; i < frames; i++) w.Write((short)(800 * Math.Sin(i * 2 * Math.PI * 440 / 48000)));
            }
            var entries = new Dictionary<string, string>();
            foreach (var cue in Enum.GetValues<AmbientCue>()) entries[cue.ToString()] = "tone.wav";
            File.WriteAllText(Path.Combine(root, "manifest.json"), JsonSerializer.Serialize(entries));
            // Two owners verify that context restoration and disposal do not invalidate the survivor.
            using var first = OpenAlAudioOutput.TryCreate(root, Console.Error.WriteLine)
                ?? throw new InvalidOperationException("Native audio smoke could not open OpenAL.");
            using (var second = OpenAlAudioOutput.TryCreate(root, Console.Error.WriteLine)
                ?? throw new InvalidOperationException("Second audio context failed.")) {
                for (int i = 0; i < 310; i++) {
                    first.Update(new(12, 8, true, .23, false), .1);
                    second.Update(new(2, 0, false, .5, true), .1);
                }
                second.Muted = true; second.Update(new(0, 0, false, .75, true), .1);
            }
            first.Update(new(5, 0, false, .75, true), .1);
            var data = new Rules.PresentationBindings { SpatialVoiceLimit = 2 };
            data.MachineSounds["truck.driving"] = new() { File = "tone.wav", Gain = .1 };
            using (var spatial = OpenAlAudioOutput.TryCreateSpatial(root, Console.Error.WriteLine, new(data))
                ?? throw new InvalidOperationException("Spatial output failed.")) {
                var backend = (OpenAlAudioOutput)spatial.Output;
                ActorSoundSample[] emitters = { new(1, "truck.driving", new(1, 0, 0)), new(2, "truck.driving", new(-2, 0, 0)), new(3, "truck.driving", new(10, 0, 0)) };
                for (int i = 0; i < 20; i++) {
                    spatial.Update(emitters, OpenTK.Mathematics.Vector3.Zero, OpenTK.Mathematics.Matrix4.Identity, .1f, true);
                    first.Update(new(5, 0, false, .75, true), .1);
                }
                spatial.Update(emitters, new(-1, 0, 0), OpenTK.Mathematics.Matrix4.Identity, .1f, true);
                if (backend.ActiveSpatialVoices != 2 || backend.SpatialStarts != 2) throw new InvalidOperationException("Source cap or loop identity failed.");
                spatial.Update(emitters, OpenTK.Mathematics.Vector3.Zero, OpenTK.Mathematics.Matrix4.Identity, .1f, false);
                if (backend.ActiveSpatialVoices != 0) throw new InvalidOperationException("Spatial pause failed.");
                spatial.Update(emitters, OpenTK.Mathematics.Vector3.Zero, OpenTK.Mathematics.Matrix4.Identity, .1f, true);
                var delays = new List<double>();
                for (int i = 0; i < 20; i++) {
                    if (backend.DeviceLatencyMilliseconds() is not double delay) break;
                    delays.Add(delay); Thread.Sleep(5);
                }
                delays.Sort();
                Console.WriteLine(delays.Count == 0 ? "OpenAL output latency unavailable on this device." :
                    $"OpenAL reported output latency ({delays.Count} samples): median {delays[delays.Count / 2]:F2} ms, range {delays[0]:F2}–{delays[^1]:F2} ms.");
                if (backend.SpatialStarts != 4) throw new InvalidOperationException("Spatial resume failed.");
            }
            first.Update(new(5, 0, false, .75, true), .1);
            var previousContext = OpenTK.Audio.OpenAL.ALC.GetCurrentContext();
            using (var playback = new OpenAlPlayback(keepCurrent: true))
            using (var ambient = OpenAlAudioOutput.TryCreate(root, Console.Error.WriteLine, playback: playback)
                ?? throw new InvalidOperationException("Shared ambient output failed.")) {
                using (var vehicles = OpenAlAudioOutput.TryCreateSpatial(root, Console.Error.WriteLine, new(data), playback)
                    ?? throw new InvalidOperationException("Shared machine output failed.")) {
                    vehicles.Update(new[] { new ActorSoundSample(1, "truck.driving", default) }, default, OpenTK.Mathematics.Matrix4.Identity, 1, true);
                    first.Update(new(5, 0, false, .75, true), .1);
                    if (((OpenAlAudioOutput)vehicles.Output).ActiveSpatialVoices != 1)
                        throw new InvalidOperationException("Interleaved audio interrupted the shared mixer.");
                }
                ambient.Update(new(5, 0, false, .75, true), .1);
            }
            if (OpenTK.Audio.OpenAL.ALC.GetCurrentContext() != previousContext)
                throw new InvalidOperationException("Closing the shared mixer changed the previous context.");
            Music(root);
            Thread.Sleep(150);
            Console.WriteLine("Audio smoke passed: eight ambient cues, spatial pool, stable loops, pause/resume, interleaved contexts, music, event sounds and cleanup.");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    /// <summary>Real streaming: a track ends, a missing one is reported, a pause holds it, and an event sounds once read.</summary>
    private static void Music(string root)
    {
        static void Require(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
        static bool Until(Func<bool> done, Action step) { for (int i = 0; i < 200; i++) { step(); if (done()) return true; Thread.Sleep(10); } return false; }
        using var playback = new OpenAlPlayback(keepCurrent: true);
        using (var music = new OpenAlMusicOutput(playback, file => AudioContent.Read(root, file, AudioContent.MaxTrackBytes), _ => { })) {
            void Step() => music.Update(.01, .2f, true);
            music.Play("tone.wav", 1, 0); Require(music.Playing, "Music did not start.");
            for (int i = 0; i < 30; i++) { music.Update(.01, .2f, false); Thread.Sleep(10); }
            Require(music.Playing, "Paused music ran on.");
            Require(Until(() => !music.Playing, Step) && music.Failed == null, "A finished track kept playing.");
            music.Play("missing.wav", 1, 0);
            Require(Until(() => music.Failed == "missing.wav", Step) && !music.Playing, "A missing track was not reported.");
        }
        using (var shots = new OpenAlOneShotOutput(playback, file => AudioContent.Read(root, file), _ => { })) {
            shots.Play("tone.wav", .1f, null); shots.Play("tone.wav", .1f, new(3, 0, 0));
            Require(shots.Busy && Until(() => !shots.Busy, shots.Update), "Event sounds did not finish.");
            shots.Play("tone.wav", .1f, null); shots.Silence();
            Require(!shots.Busy, "Muting left an event sound playing.");
            shots.Play("missing.wav", .1f, null);
            Require(Until(() => shots.Problem != null, shots.Update) && !shots.Busy, "A missing event sound was not skipped.");
        }
        if (ContentFiles.Root == null) { Console.WriteLine("No content library: the shipped sound list was not checked."); return; }
        var profile = Rules.PresentationProfile.Default; var missing = new List<string>();
        foreach (string file in profile.EventSounds.Values.SelectMany(e => e.Files).Concat(Rules.MusicMoods.All.SelectMany(m => m.Default.Tracks))
            .Concat(profile.MachineSounds.Values.Select(m => m.File).Where(f => f.Length > 0)).Distinct())
            try { AudioContent.Read(root, file, AudioContent.MaxTrackBytes); }
            catch (Exception e) when (e is IOException or InvalidDataException) { missing.Add($"{file}: {e.Message}"); }
        Require(missing.Count == 0, "Shipped sounds the library lacks: " + string.Join("; ", missing));
        using var world = new GameWorld(TerrainSettings.Default.WithNodeSize(9, 42), enableRendering: false);
        using var player = new WorldAudioPlayer(playsMusic: true) { Master = .05f };
        var camera = new IsometricCamera(); var frame = new WorldPresentationFrame();
        frame.Capture(world, new RenderContext(0, 1f / 60, 0, 0, 0, 0, false, false, 0, camera.Tilt, camera.Yaw, -20, -20, 20, 20), camera.CreateViewMatrix(), false);
        void Mix() => player.Update(frame, .02, true);
        Mix(); Require(player.NowPlaying is { Mood: not "drama" }, "The game started without music.");
        Console.WriteLine("Calm: " + player.NowPlaying);
        for (int i = 0; i < 40; i++) { Mix(); Thread.Sleep(20); }
        frame.Drama = true; player.Raise(Rules.GameSounds.FireStarts);
        Require(Until(() => player.NowPlaying is { Mood: "drama" }, Mix), "A fire did not change the music.");
        for (int i = 0; i < 40; i++) { Mix(); Thread.Sleep(20); }
        Console.WriteLine("Fire: " + player.NowPlaying);
        Console.WriteLine("Every shipped event sound and music track reads from the content library.");
    }
}
