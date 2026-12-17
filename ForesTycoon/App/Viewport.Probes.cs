using System;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    /// <summary>A command-line check run in the game window (ForesTycoon.Diagnostics). Check returns true when it is done.</summary>
    internal interface IViewProbe
    {
        /// <summary>Pixels per world unit when the probe focuses the camera on a point.</summary>
        float FocusScale { get; }
        bool PausesOnLoad => false;
        bool HidesTileHighlight => PausesOnLoad;
        void SetCamera(IsometricCamera camera) { }
        bool Check(GameWorld world, WorldPresentationFrame frame, int width, int height, FixedStepClock clock, Action<Vector3> focus);
    }

    partial class Viewport
    {
        internal IViewProbe Probe { get; set; }

        private void CheckProbes()
        {
            if (Probe?.Check(world, presenter.Frame, FramebufferWidth, FramebufferHeight, simulationClock, p => {
                Probe.SetCamera(camera);
                FocusOn(p, Probe.FocusScale / DpiScale);
                SetupViewport();
            }) == true) Close();
        }
    }
}
