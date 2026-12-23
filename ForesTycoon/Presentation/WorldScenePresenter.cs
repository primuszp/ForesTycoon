using System;
using System.Diagnostics;
using ForesTycoon.Audio;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>The game and editor present a world synchronously on their own window thread.
/// UI commands and cooperative simulation work run outside this read of the scene.</summary>
internal sealed class WorldScenePresenter(bool keepAudioCurrent = false, bool playsMusic = false) : IDisposable
{
    internal WorldPresentationFrame Frame { get; } = new();
    internal WorldAudioPlayer Audio { get; } = new(keepAudioCurrent, playsMusic);
    private readonly WorldEventWatcher events = new();
    internal long AudioTicks { get; private set; }

    internal void Present(GameWorld world, RenderContext view, Matrix4 orientation, SceneFrameOutput output,
        bool paused, bool focused, double elapsed)
    {
        Frame.Capture(world, view, orientation, paused);
        world.Draw(Frame.View, output, Frame);
        long started = Stopwatch.GetTimestamp();
        events.Watch(world, Audio.Raise);
        Frame.Drama = events.Drama;
        Audio.Update(Frame, elapsed, focused);
        AudioTicks = Stopwatch.GetTimestamp() - started;
    }

    public void Dispose() => Audio.Dispose();
}
