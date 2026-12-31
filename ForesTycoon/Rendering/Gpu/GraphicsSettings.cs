namespace ForesTycoon
{

    // Display options never change forestry, transport, or replay state.
    internal sealed class GraphicsSettings : IPostProcessSettings, IShadingSettings, IWeatherSettings
    {
        internal GraphicsQuality Quality = GraphicsQuality.High;
        [System.NonSerialized] internal readonly ForestQualityController ForestQuality = new();
        [System.NonSerialized] internal IForestFrameTiming ForestTiming;
        // Runtime preference paired with ForestQuality, independent of the authored scene.
        [System.NonSerialized] internal bool AdaptiveEffects = true;
        internal bool ReducedEffects => AdaptiveEffects && ForestQuality.ReduceEffects;
        internal double EffectCpuBudgetMilliseconds => Quality == GraphicsQuality.Low ? .5 : Quality == GraphicsQuality.Medium ? 1 : 2;
        double IWeatherSettings.EffectCpuBudgetMilliseconds => EffectCpuBudgetMilliseconds;
        internal int ShadowResolution => Quality == GraphicsQuality.Low ? 512 : Quality == GraphicsQuality.Medium || ReducedEffects ? 1024 : 2048;
        internal int FogSourceBudget => Quality == GraphicsQuality.Low ? 256 : Quality == GraphicsQuality.Medium ? 512 : 768;
        internal int FogLayers => Quality == GraphicsQuality.Low || ReducedEffects ? 2 : 3;
        internal long FogDepthBudgetBytes => (Quality == GraphicsQuality.Low ? 16L : Quality == GraphicsQuality.Medium ? 32L : 64L) * 1024 * 1024;
        internal int MarkerBudget => Quality == GraphicsQuality.Low ? 128 : Quality == GraphicsQuality.Medium ? 256 : 512;
        internal int RainBudget => Quality == GraphicsQuality.Low ? 1500 : Quality == GraphicsQuality.Medium ? 3000 : 6000;
        internal int CloudSteps => Quality == GraphicsQuality.Low ? 6 : Quality == GraphicsQuality.Medium ? 8 : 12;
        internal bool Enhanced = true;
        internal bool Textures = true;
        internal bool ShowPlantations = true;
        internal bool VehicleOutlines = true;
        internal bool Wildlife = true;
        internal bool WildlifeOutlines = true;
        internal bool Lighting = true;
        internal bool Shadows = true;
        [System.NonSerialized] internal TerrainEditTool BuildingPreview;
        [System.NonSerialized] internal int BuildingFront, PlantSide = 2;
        [System.NonSerialized] internal bool SidingPreview;
        [System.NonSerialized] internal ForesTycoon.Rules.GameFixture GameFixture;
        // Transient map view of the management lenses: trees hidden (their floor patch stays), so the tinted tiles show.
        internal bool HideTrees;
        [System.NonSerialized] internal bool ProjectCrownContours;
        internal bool ShowGrid = true;
        // 0 is the estate scene. The two relief views use the estate's camera and editing commands.
        [System.NonSerialized] internal int TerrainReliefView;
        [System.NonSerialized] internal bool CurvedEstate;
        /// <summary>Boulders, bank stones and wildflower patches on the terrain.</summary>
        internal bool GroundDecor = true;
        /// <summary>Thin the canopy over roads, rails and working machines.</summary>
        [System.NonSerialized] internal bool CanopyReveal = true;
        [System.NonSerialized] internal bool InspectGrid;
        [System.NonSerialized] internal bool WorkGrid;
        internal bool Weather = true;
        internal bool AutomaticWeather;
        internal bool Clouds = true;
        internal bool Lightning = true;
        internal bool Fog = true;
        internal int LightningRequest;
        internal float FogDensity = 0.65f;
        // Manual weather preview can enable snowfall; the simulated climate remains rain-based.
        internal bool ExperimentalSnow;
        internal WeatherPreset Preset = WeatherPreset.Sunny;
        internal float SunAzimuth = 135;
        internal float SunElevation = 48;
        /// <summary>Times of day and season colours drive the light from the calendar (the sun sliders then only show it).</summary>
        internal bool TimeOfDay = true;
        // Diorama post-processing: a miniature-photography look over the finished frame.
        internal bool Diorama = true;
        internal bool TiltShift = true;
        internal float TiltShiftStrength = 0.30f;
        internal bool AmbientOcclusion = true;
        internal float AmbientOcclusionStrength = 0.8f;
        internal bool ColorGrading = true;
        internal bool Vignette = true;
        internal bool StudioBackdrop = true;
        [System.NonSerialized] internal OpenTK.Mathematics.Vector2 FocusUv = new(.5f, .46f);
        OpenTK.Mathematics.Vector2 IPostProcessSettings.FocusUv => FocusUv;
        internal int TiltShiftTaps => Quality == GraphicsQuality.Low || ReducedEffects ? 8 : Quality == GraphicsQuality.Medium ? 12 : 20;
        internal int OcclusionPairs => Quality == GraphicsQuality.Low ? 0 : ReducedEffects ? 3 : Quality == GraphicsQuality.Medium ? 4 : 8;
        int IPostProcessSettings.SceneSamples => ReducedEffects ? 2 : 4;

        bool IWeatherSettings.Weather => Weather;
        bool IWeatherSettings.Lightning => Lightning;
        int IWeatherSettings.LightningRequest => LightningRequest;
        bool IWeatherSettings.AutomaticWeather => AutomaticWeather;
        WeatherPreset IWeatherSettings.Preset => Preset;
        bool IWeatherSettings.ExperimentalSnow => ExperimentalSnow;
        int IWeatherSettings.RainBudget => RainBudget;
        int IWeatherSettings.CloudSteps => CloudSteps;
        bool IPostProcessSettings.Enhanced => Enhanced;
        bool IShadingSettings.Enhanced => Enhanced;
        bool IShadingSettings.Lighting => Lighting;
        bool IShadingSettings.Textures => Textures;
        bool IShadingSettings.ModelOutlines => WildlifeOutlines;
        float IShadingSettings.SunAzimuth => SunAzimuth;
        float IShadingSettings.SunElevation => SunElevation;
        bool IPostProcessSettings.Diorama => Diorama;
        bool IPostProcessSettings.StudioBackdrop => StudioBackdrop;
        bool IPostProcessSettings.AmbientOcclusion => AmbientOcclusion;
        float IPostProcessSettings.AmbientOcclusionStrength => AmbientOcclusionStrength;
        int IPostProcessSettings.OcclusionPairs => OcclusionPairs;
        bool IPostProcessSettings.ColorGrading => ColorGrading;
        bool IPostProcessSettings.TiltShift => TiltShift;
        float IPostProcessSettings.TiltShiftStrength => TiltShiftStrength;
        int IPostProcessSettings.TiltShiftTaps => TiltShiftTaps;
        bool IPostProcessSettings.Vignette => Vignette;
    }
}
