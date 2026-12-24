using System;
using ImGuiNET;

namespace ForesTycoon.Platform
{
    // DrawData and font texture IDs are ImGui's opaque API types; the controller does not interpret them.
    internal interface IUiRenderBackend : IDisposable
    {
        void Initialize(ImGuiIOPtr io);
        void Draw(ImDrawDataPtr data);
    }
    /// <summary>One picture the interface draws from besides its fonts; the host learns its texture per ImGui context.</summary>
    internal sealed record UiImageSheet(Func<PngImage> Load, Action<IntPtr, IntPtr> Attach, Action<IntPtr> Detach);
}
