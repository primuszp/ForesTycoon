using System;
using ImGuiNET;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.GraphicsLibraryFramework;
using OpenTK.Windowing.Desktop;

namespace ForesTycoon.Platform
{
    /// <summary>Each application window owns its backend bundle and runs every callback in its context.</summary>
    public abstract class PlatformWindow : GameWindow
    {
        private readonly WindowBackend bundle;
        private readonly RenderEnvironment environment;
        private bool loaded, released;
        protected virtual ImGuiController UiController => null;
        public RenderEnvironment OwnedEnvironment => environment;
        private sealed class ConstructionState : IDisposable
        {
            public readonly WindowBackend Bundle;
            private readonly IDisposable nativeSnapshot;
            public ConstructionState(WindowBackend backend) {
                Bundle = backend;
                ArgumentNullException.ThrowIfNull(Bundle); ArgumentNullException.ThrowIfNull(Bundle.Graphics);
                ArgumentNullException.ThrowIfNull(Bundle.Window);
                nativeSnapshot = Bundle.Window.PreserveCurrentContext();
            }
            public void Dispose() => nativeSnapshot.Dispose();
        }
        protected PlatformWindow(GameWindowSettings game, NativeWindowSettings native, WindowBackend backend) : this(game, WindowDisplay.Resolve(native), new ConstructionState(backend)) { }
        private PlatformWindow(GameWindowSettings game, NativeWindowSettings native, ConstructionState construction) : base(game, native)
        {
            try {
                bundle = construction.Bundle;
                environment = new RenderEnvironment(bundle.Graphics, () => bundle.Window.VerifyCurrent(this));
            }
            catch { base.Dispose(); throw; }
            finally { construction.Dispose(); }
        }

        private void Dispatch(Action action)
        {
            environment.VerifyThreadAccess();
            using var native = bundle.Window.Activate(this);
            using var managed = environment.Activate();
            var ui = UiController; var previousUi = ImGui.GetCurrentContext();
            try { ui?.MakeCurrent(); action(); }
            finally { ImGui.SetCurrentContext(ui != null && ui.IsDisposed && previousUi == ui.Context ? IntPtr.Zero : previousUi); }
        }
        protected sealed override void OnLoad()
        {
            if (loaded || released) throw new InvalidOperationException("An application window can only load once.");
            Dispatch(() => {
                try {
                    bundle.Install();
                    RenderDevice.Initialize(); RenderDevice.InitializeFrameState();
                    base.OnLoad(); LoadScene(); loaded = true;
                }
                catch {
                    try { UnloadScene(); } finally { environment.Dispose(); released = true; }
                    throw;
                }
            });
        }
        protected sealed override unsafe void OnRenderFrame(FrameEventArgs e)
        {
            if (!loaded || released) return;
            Dispatch(() => {
                // Moving between monitors can change DPI without resizing the framebuffer.
                GLFW.GetWindowContentScale(WindowPtr, out float scale, out _);
                environment.WindowContentScale = float.IsFinite(scale) && scale > 0 ? scale : 1;
                base.OnRenderFrame(e); RenderScene(e);
            });
        }
        protected sealed override void OnUnload()
        {
            if (released || environment == null) return;
            Dispatch(() => {
                try { UnloadScene(); base.OnUnload(); }
                finally { environment.Dispose(); released = true; loaded = false; }
            });
        }
        protected sealed override void OnResize(ResizeEventArgs e) { if (loaded) Dispatch(() => { base.OnResize(e); ResizeScene(e); }); else base.OnResize(e); }
        protected sealed override void OnMouseMove(MouseMoveEventArgs e) { if (loaded && !released) Dispatch(() => { base.OnMouseMove(e); UiController?.MouseMove((int)Math.Round(e.X), (int)Math.Round(e.Y)); MouseMoveScene(e); }); }
        protected sealed override void OnMouseDown(MouseButtonEventArgs e) { if (loaded && !released) Dispatch(() => { base.OnMouseDown(e); if ((uint)e.Button < 5) UiController?.MouseButton((int)e.Button, true); MouseDownScene(e); }); }
        protected sealed override void OnMouseUp(MouseButtonEventArgs e) { if (loaded && !released) Dispatch(() => { base.OnMouseUp(e); if ((uint)e.Button < 5) UiController?.MouseButton((int)e.Button, false); MouseUpScene(e); }); }
        protected sealed override void OnMouseWheel(MouseWheelEventArgs e) { if (loaded && !released) Dispatch(() => { base.OnMouseWheel(e); UiController?.MouseScroll(e.OffsetY); MouseWheelScene(e); }); }
        protected sealed override void OnKeyDown(KeyboardKeyEventArgs e) { if (loaded && !released) Dispatch(() => { base.OnKeyDown(e); ForwardKey(e.Key, true); KeyDownScene(e); }); }
        protected sealed override void OnKeyUp(KeyboardKeyEventArgs e) { if (loaded && !released) Dispatch(() => { base.OnKeyUp(e); ForwardKey(e.Key, false); KeyUpScene(e); }); }
        protected sealed override void OnTextInput(TextInputEventArgs e) { if (loaded && !released) Dispatch(() => { base.OnTextInput(e); if (UiController != null) ImGui.GetIO().AddInputCharacter((uint)e.Unicode); TextInputScene(e); }); }
        protected abstract void LoadScene();
        protected abstract void RenderScene(FrameEventArgs e);
        protected abstract void UnloadScene();
        protected virtual void ResizeScene(ResizeEventArgs e) { }
        protected virtual void MouseMoveScene(MouseMoveEventArgs e) { }
        protected virtual void MouseDownScene(MouseButtonEventArgs e) { }
        protected virtual void MouseUpScene(MouseButtonEventArgs e) { }
        protected virtual void MouseWheelScene(MouseWheelEventArgs e) { }
        protected virtual void KeyDownScene(KeyboardKeyEventArgs e) { }
        protected virtual void KeyUpScene(KeyboardKeyEventArgs e) { }
        protected virtual void TextInputScene(TextInputEventArgs e) { }

        private void ForwardKey(Keys key, bool down)
        {
            if (UiController == null) return;
            var io = ImGui.GetIO();
            var mapped = key switch
            {
                >= Keys.A and <= Keys.Z => (ImGuiKey)((int)ImGuiKey.A + (int)key - (int)Keys.A),
                >= Keys.D0 and <= Keys.D9 => (ImGuiKey)((int)ImGuiKey._0 + (int)key - (int)Keys.D0),
                Keys.Tab => ImGuiKey.Tab,
                Keys.Left => ImGuiKey.LeftArrow,
                Keys.Right => ImGuiKey.RightArrow,
                Keys.Up => ImGuiKey.UpArrow,
                Keys.Down => ImGuiKey.DownArrow,
                Keys.Home => ImGuiKey.Home,
                Keys.End => ImGuiKey.End,
                Keys.PageUp => ImGuiKey.PageUp,
                Keys.PageDown => ImGuiKey.PageDown,
                Keys.Backspace => ImGuiKey.Backspace,
                Keys.Delete => ImGuiKey.Delete,
                Keys.Insert => ImGuiKey.Insert,
                Keys.Enter => ImGuiKey.Enter,
                Keys.KeyPadEnter => ImGuiKey.KeypadEnter,
                Keys.Escape => ImGuiKey.Escape,
                Keys.Space => ImGuiKey.Space,
                _ => ImGuiKey.None
            };
            if (mapped != ImGuiKey.None) io.AddKeyEvent(mapped, down);
            io.AddKeyEvent(ImGuiKey.ModCtrl, KeyboardState.IsKeyDown(Keys.LeftControl) || KeyboardState.IsKeyDown(Keys.RightControl));
            io.AddKeyEvent(ImGuiKey.ModShift, KeyboardState.IsKeyDown(Keys.LeftShift) || KeyboardState.IsKeyDown(Keys.RightShift));
            io.AddKeyEvent(ImGuiKey.ModAlt, KeyboardState.IsKeyDown(Keys.LeftAlt) || KeyboardState.IsKeyDown(Keys.RightAlt));
            io.AddKeyEvent(ImGuiKey.ModSuper, KeyboardState.IsKeyDown(Keys.LeftSuper) || KeyboardState.IsKeyDown(Keys.RightSuper));
        }
        // Diagnostics use the actual callback dispatch without entering three nested event loops.
        public void LoadForSmoke() => OnLoad();
        public void FrameForSmoke() => OnRenderFrame(new FrameEventArgs(1.0 / 60));
        public void UnloadForSmoke() => OnUnload();
        public void InspectForSmoke(Action callback) => Dispatch(callback);
        public void KeyForSmoke(Keys key, bool down)
        {
            var args = new KeyboardKeyEventArgs(key, 0, 0, false);
            if (down) OnKeyDown(args); else OnKeyUp(args);
        }

        public void InputForSmoke() {
            OnMouseMove(new MouseMoveEventArgs(4, 5, 1, 1)); OnMouseWheel(new MouseWheelEventArgs(0, 1));
            OnMouseDown(new MouseButtonEventArgs(MouseButton.Right, InputAction.Press, 0));
            OnMouseUp(new MouseButtonEventArgs(MouseButton.Right, InputAction.Release, 0));
            var arrow = new KeyboardKeyEventArgs(Keys.Right, 0, 0, false);
            OnKeyDown(arrow); OnKeyUp(arrow);
            OnTextInput(new TextInputEventArgs('ő')); OnResize(new ResizeEventArgs(ClientSize));
        }
    }
}
