using OpenTK.Windowing.Desktop;

namespace ForesTycoon
{
    /// <summary>An application window that draws with the game's renderers.</summary>
    internal abstract class RenderGameWindow : PlatformWindow
    {
        protected RenderGameWindow(GameWindowSettings game, NativeWindowSettings native) : base(game, native, RenderBackendSelection.CreateWindowBackend()) { }
    }
}
