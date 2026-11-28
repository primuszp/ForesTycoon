using System;
using OpenTK.Audio.OpenAL;

namespace ForesTycoon.Audio;

/// <summary>A window's native mixer. Its ambient and spatial outputs own their respective sources.</summary>
internal sealed class OpenAlPlayback(bool keepCurrent = false) : IDisposable
{
    private readonly int thread = Environment.CurrentManagedThreadId;
    internal ALDevice Device { get; private set; }
    internal ALContext Context { get; private set; }
    private bool disposed;

    internal void Open()
    {
        CheckThread();
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Context != ALContext.Null) return;
        Device = ALC.OpenDevice(null);
        if (Device == ALDevice.Null) throw new InvalidOperationException("No OpenAL playback device.");
        try {
            Context = ALC.CreateContext(Device, new int[] { 0 });
            if (Context == ALContext.Null) throw new InvalidOperationException("Cannot create OpenAL context.");
            // Borrowed editor contexts still use per-call restoration. A game window can
            // keep an otherwise unoccupied mixer bound between frames.
            if (keepCurrent && ALC.GetCurrentContext() == ALContext.Null && !ALC.MakeContextCurrent(Context))
                throw new InvalidOperationException("Cannot activate the game audio context.");
        }
        catch { Close(); throw; }
    }

    private void CheckThread()
    {
        if (Environment.CurrentManagedThreadId != thread) throw new InvalidOperationException("Audio belongs to the window thread.");
    }

    private void Close()
    {
        if (Context != ALContext.Null) {
            if (ALC.GetCurrentContext() == Context) ALC.MakeContextCurrent(ALContext.Null);
            ALC.DestroyContext(Context);
            Context = ALContext.Null;
        }
        if (Device != ALDevice.Null) { ALC.CloseDevice(Device); Device = ALDevice.Null; }
    }

    public void Dispose()
    {
        CheckThread();
        if (disposed) return;
        disposed = true;
        Close();
    }
}
