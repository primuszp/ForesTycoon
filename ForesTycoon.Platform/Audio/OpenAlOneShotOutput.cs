using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using OpenTK.Audio.OpenAL;
using OpenTK.Mathematics;

namespace ForesTycoon.Platform.Audio;

internal interface IOneShotOutput : IDisposable
{
    void Prepare(IEnumerable<string> files);
    /// <param name="at">Listener space, metres; null plays the recording as it is.</param>
    void Play(string file, float gain, Vector3? at);
    void Update();
    /// <summary>Ends everything that sounds or waits.</summary>
    void Silence();
}

/// <summary>A small pool of voices. A sound that is still being read starts as soon as it is ready.</summary>
internal sealed class OpenAlOneShotOutput : IOneShotOutput
{
    private const int Voices = 12;
    private readonly OpenAlPlayback playback;
    private readonly Func<string, PcmWave> read;
    private readonly Action<string> log;
    private readonly int[] sources = new int[Voices];
    private readonly Dictionary<string, Task<PcmWave>> loading = new();
    private readonly Dictionary<(string File, bool Mono), int> buffers = new();
    private readonly Dictionary<string, PcmWave> waves = new();
    private readonly List<(string File, float Gain, Vector3? At)> waiting = new();
    private int oldest;
    private bool disposed;

    internal OpenAlOneShotOutput(OpenAlPlayback playback, Func<string, PcmWave> read, Action<string> log)
    {
        this.playback = playback; this.read = read; this.log = log;
        playback.Open();
        using var lease = playback.Activate();
        for (int i = 0; i < sources.Length; i++) {
            sources[i] = AL.GenSource();
            AL.Source(sources[i], ALSourceb.SourceRelative, true); AL.Source(sources[i], ALSourcef.RolloffFactor, 0);
        }
        OpenAlPlayback.CheckError();
    }

    private static ALSourceState State(int source) { AL.GetSource(source, ALGetSourcei.SourceState, out int state); return (ALSourceState)state; }
    internal string Problem { get; private set; }
    /// <summary>Something sounds or is about to.</summary>
    internal bool Busy {
        get {
            if (disposed) return false;
            if (waiting.Count > 0) return true;
            using var lease = playback.Activate();
            return sources.Any(s => State(s) == ALSourceState.Playing);
        }
    }

    public void Prepare(IEnumerable<string> files)
    {
        foreach (string file in files) if (!loading.ContainsKey(file)) loading[file] = Task.Run(() => read(file));
    }

    public void Play(string file, float gain, Vector3? at)
    {
        if (disposed) return;
        Prepare(new[] { file });
        if (waves.ContainsKey(file)) Start(file, gain, at);
        else if (loading[file] != null && waiting.Count < Voices) waiting.Add((file, gain, at));
    }

    public void Update()
    {
        if (disposed) return;
        List<string> ready = null;
        foreach (var (file, task) in loading) if (task is { IsCompleted: true }) (ready ??= new()).Add(file);
        if (ready == null) return;
        foreach (string file in ready) {
            var task = loading[file]; loading[file] = null;   // keeps the name, so a broken file is not read again
            if (task.IsCompletedSuccessfully) waves[file] = task.Result;
            else log($"Sound {file} skipped: {Problem = task.Exception.InnerException?.Message}");
            foreach (var (_, gain, at) in waiting.Where(w => w.File == file && task.IsCompletedSuccessfully).ToArray()) Start(file, gain, at);
            waiting.RemoveAll(w => w.File == file);
        }
    }

    private void Start(string file, float gain, Vector3? at)
    {
        using var lease = playback.Activate();
        bool mono = at != null;   // OpenAL only places mono sounds
        if (!buffers.TryGetValue((file, mono), out int buffer)) {
            var wave = waves[file];
            buffers[(file, mono)] = buffer = AL.GenBuffer();
            AL.BufferData(buffer, mono || wave.Channels == 1 ? ALFormat.Mono16 : ALFormat.Stereo16, mono ? wave.Mono() : wave.Samples, wave.SampleRate);
        }
        int source = Array.Find(sources, s => State(s) != ALSourceState.Playing);
        if (source == 0) source = sources[oldest++ % Voices];
        AL.SourceStop(source);
        AL.Source(source, ALSourcei.Buffer, buffer);
        AL.Source(source, ALSourcef.Gain, gain);
        var place = at ?? Vector3.Zero;
        AL.Source(source, ALSource3f.Position, place.X, place.Y, place.Z);
        AL.SourcePlay(source);
        OpenAlPlayback.CheckError();
    }

    public void Silence()
    {
        if (disposed) return;
        waiting.Clear();
        using var lease = playback.Activate();
        foreach (int source in sources) AL.SourceStop(source);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (playback.Context == ALContext.Null) return;
        using var lease = playback.Activate();
        foreach (int source in sources) { AL.SourceStop(source); AL.DeleteSource(source); }
        foreach (int buffer in buffers.Values) AL.DeleteBuffer(buffer);
    }
}
