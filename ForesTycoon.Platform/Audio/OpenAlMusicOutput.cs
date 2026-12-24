using System;
using System.IO;
using System.Threading.Tasks;
using OpenTK.Audio.OpenAL;

namespace ForesTycoon.Platform.Audio;

internal interface IMusicOutput : IDisposable
{
    /// <summary>A track is loading or sounding (one that fades out does not count).</summary>
    bool Playing { get; }
    /// <summary>The track the last <see cref="Play"/> could not read; null when it was fine.</summary>
    string Failed { get; }
    void Play(string file, float gain, double fade);
    void Stop(double fade);
    void Update(double seconds, float volume, bool active);
}

/// <summary>Two decks that crossfade. Files are read off the window thread and reach the device in short pieces.</summary>
internal sealed class OpenAlMusicOutput : IMusicOutput
{
    private const int Pieces = 6;
    private const double PieceSeconds = .5;
    private const double Loudness = .11;   // every track is levelled to this RMS

    private sealed class Deck
    {
        internal int Source;
        internal readonly int[] Buffers = new int[Pieces];
        internal Task<(PcmWave Wave, float Level)> Loading;
        internal PcmWave Wave;
        internal string File;
        internal int Position;
        internal float Gain, Fade, Target;
        internal double FadeSeconds;
        internal bool Busy => Loading != null || Wave != null;
    }

    private readonly OpenAlPlayback playback;
    private readonly Func<string, PcmWave> read;
    private readonly Action<string> log;
    private readonly Deck[] decks = { new(), new() };
    private int current;
    private bool paused, disposed;

    internal OpenAlMusicOutput(OpenAlPlayback playback, Func<string, PcmWave> read, Action<string> log)
    {
        this.playback = playback; this.read = read; this.log = log;
        playback.Open();
        using var lease = playback.Activate();
        foreach (var deck in decks) {
            deck.Source = AL.GenSource();
            AL.GenBuffers(deck.Buffers);
            AL.Source(deck.Source, ALSourceb.SourceRelative, true);
            AL.Source(deck.Source, ALSourcef.RolloffFactor, 0);
        }
        OpenAlPlayback.CheckError();
    }

    public bool Playing => decks[current].Busy && decks[current].Target > 0;
    public string Failed { get; private set; }

    public void Play(string file, float gain, double fade)
    {
        if (disposed) return;
        Stop(fade);
        current = 1 - current;
        var deck = decks[current];
        using (playback.Activate()) End(deck);
        Failed = null;
        deck.File = file; deck.Gain = gain; deck.Fade = 0; deck.Target = 1; deck.FadeSeconds = fade;
        deck.Loading = Task.Run(() => { var wave = read(file); return (wave, Level(wave.Samples)); });
    }

    public void Stop(double fade) { decks[current].Target = 0; decks[current].FadeSeconds = fade; }

    /// <summary>The gain that brings a track to the common loudness without clipping.</summary>
    internal static float Level(short[] samples)
    {
        double sum = 0;
        foreach (short s in samples) sum += (double)s * s;
        double rms = Math.Sqrt(sum / Math.Max(1, samples.Length)) / 32768;
        return rms < 1e-4 ? 1 : (float)Math.Min(1, Loudness / rms);
    }

    public void Update(double seconds, float volume, bool active)
    {
        if (disposed) return;
        using var lease = playback.Activate();
        foreach (var deck in decks) {
            if (deck.Loading is { IsCompleted: true } loaded) {
                deck.Loading = null;
                if (loaded.IsCompletedSuccessfully) { deck.Wave = loaded.Result.Wave; deck.Gain *= loaded.Result.Level; deck.Position = 0; }
                else {
                    log($"Music track {deck.File} skipped: {loaded.Exception.InnerException?.Message}");
                    if (deck == decks[current]) Failed = deck.File;
                }
            }
            if (deck.Wave == null) continue;
            if (!active) { if (!paused) AL.SourcePause(deck.Source); continue; }
            float step = deck.FadeSeconds <= 0 ? 1 : (float)(seconds / deck.FadeSeconds);
            deck.Fade = deck.Fade < deck.Target ? Math.Min(deck.Target, deck.Fade + step) : Math.Max(deck.Target, deck.Fade - step);
            if (deck.Target == 0 && deck.Fade == 0) { End(deck); continue; }
            AL.Source(deck.Source, ALSourcef.Gain, volume * deck.Gain * deck.Fade);
            Feed(deck);
        }
        paused = !active;
        OpenAlPlayback.CheckError();
    }

    private static void Feed(Deck deck)
    {
        AL.GetSource(deck.Source, ALGetSourcei.BuffersProcessed, out int processed);
        AL.GetSource(deck.Source, ALGetSourcei.BuffersQueued, out int queued);
        if (queued == 0) {
            if (deck.Position >= deck.Wave.Samples.Length) { End(deck); return; }
            foreach (int buffer in deck.Buffers) if (!Queue(deck, buffer)) break;
        }
        else while (processed-- > 0) {
            int buffer = AL.SourceUnqueueBuffer(deck.Source);
            Queue(deck, buffer);
        }
        AL.GetSource(deck.Source, ALGetSourcei.SourceState, out int state);
        AL.GetSource(deck.Source, ALGetSourcei.BuffersQueued, out queued);
        // Paused, or run dry behind a long frame.
        if (queued > 0 && (ALSourceState)state != ALSourceState.Playing) AL.SourcePlay(deck.Source);
    }

    private static bool Queue(Deck deck, int buffer)
    {
        var wave = deck.Wave;
        int count = Math.Min((int)(wave.SampleRate * PieceSeconds) * wave.Channels, wave.Samples.Length - deck.Position);
        if (count <= 0) return false;
        AL.BufferData<short>(buffer, wave.Channels == 1 ? ALFormat.Mono16 : ALFormat.Stereo16, wave.Samples.AsSpan(deck.Position, count), wave.SampleRate);
        AL.SourceQueueBuffer(deck.Source, buffer);
        deck.Position += count;
        return true;
    }

    private static void End(Deck deck)
    {
        AL.SourceStop(deck.Source);
        AL.Source(deck.Source, ALSourcei.Buffer, 0);   // releases the queue
        deck.Loading = null; deck.Wave = null;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (playback.Context == ALContext.Null) return;
        using var lease = playback.Activate();
        foreach (var deck in decks) { End(deck); AL.DeleteSource(deck.Source); AL.DeleteBuffers(deck.Buffers); }
    }
}
