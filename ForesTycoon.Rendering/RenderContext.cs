namespace ForesTycoon.Rendering
{
    public readonly struct RenderContext
    {
        public RenderContext(double totalTimeSeconds, float deltaTimeSeconds, ulong frameIndex,
            double simulationTimeSeconds, ulong simulationTick, float interpolationAlpha,
            bool showNodeMarker, bool showTileHighlight, float nodeMarkerRadius,
            float cameraTilt, float cameraYaw, double viewMinX, double viewMinY, double viewMaxX, double viewMaxY,
            float pixelsPerWorldUnit = 8f, float motionInterpolationAlpha = -1)
        {
            TotalTimeSeconds = totalTimeSeconds;
            DeltaTimeSeconds = deltaTimeSeconds;
            FrameIndex = frameIndex;
            SimulationTimeSeconds = simulationTimeSeconds;
            SimulationTick = simulationTick;
            InterpolationAlpha = interpolationAlpha;
            MotionInterpolationAlpha = motionInterpolationAlpha < 0 ? interpolationAlpha : motionInterpolationAlpha;
            ShowNodeMarker = showNodeMarker;
            ShowTileHighlight = showTileHighlight;
            NodeMarkerRadius = nodeMarkerRadius;
            CameraTilt = cameraTilt;
            CameraYaw = cameraYaw;
            ViewMinX = viewMinX;
            ViewMinY = viewMinY;
            ViewMaxX = viewMaxX;
            ViewMaxY = viewMaxY;
            PixelsPerWorldUnit = pixelsPerWorldUnit;
        }

        public double TotalTimeSeconds { get; }
        public float DeltaTimeSeconds { get; }
        public ulong FrameIndex { get; }
        public double SimulationTimeSeconds { get; }
        public ulong SimulationTick { get; }
        public float InterpolationAlpha { get; }
        public float MotionInterpolationAlpha { get; }
        public bool ShowNodeMarker { get; }
        public bool ShowTileHighlight { get; }
        public float NodeMarkerRadius { get; }
        public float CameraTilt { get; }
        public float CameraYaw { get; }
        public double ViewMinX { get; }
        public double ViewMinY { get; }
        public double ViewMaxX { get; }
        public double ViewMaxY { get; }
        public float PixelsPerWorldUnit { get; }
        /// <summary>Real seconds of unpaused play, from the frame clock: smooth however late the simulation ticks run.</summary>
        public double AnimationSeconds { get; init; }
        internal ISceneDepthSource SceneDepth { get; init; }
    }
}
