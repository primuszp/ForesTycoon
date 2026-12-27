using OpenTK.Mathematics;

namespace ForesTycoon.Rendering
{
    /// <summary>Material family a draw call belongs to; the surface shader picks its look from it.</summary>
    public enum SurfaceKind { Plain = 0, Ground = 1, Skirt = 2, Road = 3, Vehicle = 4, Wood = 5, Foliage = 6, Water = 7, ForestFloor = 8, Rubber = 9, Cargo = 10, Macadam = 11, Track = 12, RoadShoulder = 13, Rock = 14, CurvedGround = 15, Structure = 16 }

    /// <summary>The scene-wide surface shading state that geometry code reads and sets while drawing.</summary>
    public interface ISurfaceVisuals
    {
        /// <summary>True while the shadow depth pass is being drawn.</summary>
        bool ShadowPass { get; }
        // Backends without light and receiver bounds retain all casters.
        bool ShadowCasterVisible(Vector3 center, float radius) => true;
        SurfaceKind Kind { get; set; }
        /// <summary>Light-space view-projection of the shadow map.</summary>
        Matrix4 ShadowCamera { get; }
        /// <summary>The shadow map holds this frame's depth and may be sampled.</summary>
        bool ShadowsReady { get; }
        /// <summary>Cloud, storm, lightning flash and wetness, as the surface shader's climate input.</summary>
        Vector4 Atmosphere { get; }
        /// <summary>Blizzard strength, the cloud field's drift (x, y) and whether clouds cast shadows: the shared weather shading's input.</summary>
        Vector4 WeatherMotion => Vector4.Zero;
        /// <summary>True when the enhanced surface shader replaces the plain geometry shader.</summary>
        bool Active { get; }
        /// <summary>Binds the surface shader and its camera and model uniforms.</summary>
        void Use(float outlineWidth = 0);
    }

    public enum GraphicsQuality { Low, Medium, High }

    /// <summary>Lighting options shared by every renderer that shades its own geometry.</summary>
    public interface IShadingSettings
    {
        bool Enhanced { get; }
        bool Lighting { get; }
        bool Textures { get; }
        /// <summary>Whether imported models draw their silhouette outline.</summary>
        bool ModelOutlines { get; }
        float SunAzimuth { get; }
        float SunElevation { get; }
    }

    /// <summary>Options of the diorama post-processing pass, read by <see cref="DioramaPostProcess"/>.</summary>
    public interface IPostProcessSettings
    {
        int SceneSamples => 4;
        bool Enhanced { get; }
        bool Diorama { get; }
        bool StudioBackdrop { get; }
        OpenTK.Mathematics.Vector2 FocusUv => new(.5f, .46f);
        bool AmbientOcclusion { get; }
        float AmbientOcclusionStrength { get; }
        int OcclusionPairs { get; }
        bool ColorGrading { get; }
        bool TiltShift { get; }
        float TiltShiftStrength { get; }
        int TiltShiftTaps { get; }
        bool Vignette { get; }
    }
}
