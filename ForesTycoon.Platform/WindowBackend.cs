using System;
using OpenTK.Mathematics;
using OpenTK.Windowing.Desktop;

namespace ForesTycoon.Platform
{
    internal interface IRenderWindowPlatform
    {
        NativeWindowSettings CreateSettings(string title, Vector2i size, bool visible, int drawableSamples = 4);
        void MakeCurrent(GameWindow window);
        void SetSwapInterval(GameWindow window, int interval);
        void Present(GameWindow window);
        IDisposable Activate(GameWindow window);
        void VerifyCurrent(GameWindow window);
        IDisposable PreserveCurrentContext();
    }

    /// <summary>What one window draws with. <paramref name="Install"/> runs once, inside the window's own context, before its scene loads.</summary>
    internal sealed record WindowBackend(IGraphicsBackend Graphics, IRenderWindowPlatform Window, Action Install);
}
