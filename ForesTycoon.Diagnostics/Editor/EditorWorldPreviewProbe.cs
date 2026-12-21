using System;
using ForesTycoon.Editor.Core;
using System.Diagnostics;
using System.IO;
using System.Linq;
using OpenTK.Mathematics;

namespace ForesTycoon.Editor;

/// <summary>Windowed regression test against the real editor sandbox and scene framebuffer.</summary>
internal sealed class EditorWorldPreviewProbe
{
    private int frames;
    private ulong initialTick;
    private double pausedTime;
    private bool pauseRequested, resumed;
    private readonly Stopwatch timer = new();

    internal bool Check(EditorWorldPreview preview, GameWorld world, SandboxSession sandbox, Vector2i size, bool verifyForestYear)
    {
        var frame = preview.Frame;
        if (!ReferenceEquals(frame.Map, world.Map) || frame.View.SimulationTick != world.SimulationTick ||
            frame.Ambience.Paused != sandbox.IsPaused || frame.Ambience.YearFraction != world.PresentationEnvironment.YearFraction)
            throw new InvalidOperationException("Editor scene and sound disagree with the sandbox.");
        if (++frames == 1) {
            if (verifyForestYear && !frame.Profile.MachineSounds.Values.Any(b => b.Enabled && b.File.Length > 0))
                throw new InvalidOperationException("The forest year sound test requires a vehicle WAV binding.");
            if (verifyForestYear && !preview.MachineAudioAvailable)
                throw new InvalidOperationException("Vehicle audio unavailable. Check OpenAL and the assigned WAV files.");
            initialTick = frame.View.SimulationTick;
            pausedTime = frame.View.SimulationTimeSeconds;
            timer.Start();
        }
        if (timer.Elapsed.TotalSeconds > 60) throw new TimeoutException(verifyForestYear
            ? "No active vehicle sound in the running editor preview." : "Editor preview did not advance.");
        if (frames <= 3) {
            if (!frame.Ambience.Paused || frame.View.SimulationTimeSeconds != pausedTime || initialTick != world.SimulationTick)
                throw new InvalidOperationException("The paused editor scene advanced.");
            if (frames == 3) {
                if (verifyForestYear) ForestYearScenario.StartPreviewHaul(world);
                sandbox.Speed = 8; sandbox.TogglePause();
            }
            return false;
        }
        if (pauseRequested && !resumed) {
            if (!frame.Ambience.Paused || preview.ActiveVoices != 0)
                throw new InvalidOperationException("A paused vehicle still owns an active sound source.");
            sandbox.TogglePause();
            resumed = true;
            return false;
        }
        if (frame.View.SimulationTick <= initialTick || verifyForestYear && (frame.Emitters.Count == 0 || preview.ActiveVoices == 0)) return false;
        if (!pauseRequested) {
            sandbox.TogglePause();
            pauseRequested = true;
            return false;
        }
        byte[] pixels = new byte[64 * 64 * 4];
        RenderDevice.ReadPixels(size.X / 2 - 32, size.Y / 2 - 32, 64, 64, pixels);
        int min = 255, max = 0;
        for (int i = 0; i < pixels.Length; i += 4) { min = Math.Min(min, pixels[i]); max = Math.Max(max, pixels[i]); }
        if (max - min < 8) throw new InvalidOperationException("The live diorama framebuffer is empty.");
        string path = Path.GetFullPath("artifacts/rule-editor/live-diorama.png");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        FramebufferCapture.SavePng(path, size.X, size.Y);
        Console.WriteLine($"Live editor diorama: paused tick {initialTick}, 8× tick {frame.View.SimulationTick}, {frame.Emitters.Count} emitter(s), {preview.ActiveVoices} OpenAL voice(s) after pause/resume, {size.X}×{size.Y}. {path}");
        return true;
    }
}
