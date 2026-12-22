using System;

namespace ForesTycoon.Effects
{
    // Gameplay follows the seasonal environment; standalone previews have their own timeline.
    // Driven by simulation time so pause and quickload have predictable behaviour.
    internal sealed class WeatherVisualState
    {
        internal float Cloud { get; private set; }
        internal float Storm { get; private set; }
        internal float Flash { get; private set; }
        internal OpenTK.Mathematics.Vector2 Wind { get; private set; }
        /// <summary>
        /// How far the cloud field has drifted, in world units: a calm base drift plus the wind, accumulated over visual
        /// time. The backdrop clouds, the clouds over the diorama and their ground shadows all read this one offset.
        /// </summary>
        internal OpenTK.Mathematics.Vector2 CloudOffset { get; private set; }
        private static readonly OpenTK.Mathematics.Vector2 PrevailingWind = new OpenTK.Mathematics.Vector2(1, 0.35f).Normalized();
        internal float Rain { get; private set; }
        internal float Snowfall { get; private set; }
        /// <summary>
        /// Blowing snow, 0-1: falling snow in strong wind. The NWS blizzard criterion is gusts of 35 mph (about 15.6 m/s) with
        /// visibility under a quarter mile; here the whiteout starts near 9 m/s of wind and is full by blizzard strength.
        /// </summary>
        internal float Blizzard { get; private set; }
        private void UpdateBlizzard(IWeatherSettings settings)
        {
            float t = Math.Clamp((Wind.Length - 3.2f) / 4f, 0, 1);
            Blizzard = settings.Weather ? Snowfall * t * t * (3 - 2 * t) : 0;
        }
        internal float Wetness { get; private set; }
        internal float SnowCover { get; private set; }
        private int seenLightningRequest;
        private double requestedLightningTime = double.NegativeInfinity;
        private bool manualLightning;
        internal long LightningEvent => manualLightning ? -1L-seenLightningRequest : (long)(Time / 14);
        internal static double LightningOnset(long slot)
        {
            double hash = Math.Sin(slot * 127.1 + 311.7) * 43758.5453;
            return slot * 14 + 3 + 7 * (hash - Math.Floor(hash));
        }
        internal double Time { get; private set; }
        private double previousTime;
        private bool started;

        internal void Update(EnvironmentSystem environment,IWeatherSettings settings,double? visualTime=null)
            => Update(EnvironmentSample.From(environment), settings, visualTime ?? environment.Time);

        internal void Update(EnvironmentSample environment, IWeatherSettings settings, double visualTime)
        {
            // Existing lightning/particle clocks remain driven by simulation time.
            Update(visualTime,settings);
            Cloud=(float)environment.Cloud;
            Rain=(float)Math.Clamp(environment.LiquidRainRate/25,0,1);
            Storm=environment.Preset==WeatherPreset.Storm?(float)Math.Clamp(environment.RainRate/25,0,1):0;
            // Gusts: two slow beats make the storm surge and lull instead of blowing at one steady speed.
            float gust = 1 + 0.3f * (float)(Math.Sin(visualTime * 0.9) * Math.Sin(visualTime * 0.37 + 1.3));
            Wind=new OpenTK.Mathematics.Vector2(1,0.35f)*(float)(environment.WindSpeed*0.6)*gust;
            Wetness=(float)environment.MeanWetness;
            Snowfall=settings.Weather?(float)Math.Clamp(environment.SnowfallRate/10,0,1):0;
            SnowCover=settings.Weather?(float)environment.MeanSnowCover:0;
            double age=manualLightning?Time-requestedLightningTime:Time-LightningOnset((long)Math.Floor(Time/14));
            Flash=settings.Weather&&settings.Lightning ? (manualLightning?1:Storm)*StrokeFlash(age,LightningEvent) : 0;
            UpdateBlizzard(settings);
        }

        internal void Update(double simulationTime, IWeatherSettings settings)
        {
            if (!double.IsFinite(simulationTime) || simulationTime < 0) throw new ArgumentOutOfRangeException(nameof(simulationTime));
            double elapsed = started ? Math.Clamp(simulationTime - previousTime, 0, 1) : 0;
            if (started && simulationTime < previousTime) Reset();
            started = true;
            previousTime = Time = simulationTime;
            CloudOffset += (PrevailingWind * 0.5f + Wind * 0.65f) * (float)elapsed;
            // Keep the offset small enough for float noise lookups; the field repeats far beyond any view.
            if (CloudOffset.X > 4096 || CloudOffset.Y > 4096) CloudOffset -= new OpenTK.Mathematics.Vector2(MathF.Floor(CloudOffset.X / 4096) * 4096, MathF.Floor(CloudOffset.Y / 4096) * 4096);
            WeatherPreset preset = settings.AutomaticWeather ? AutomaticPreset(simulationTime) : settings.Preset;
            if (preset == WeatherPreset.Snow && !settings.ExperimentalSnow) preset = WeatherPreset.Cloudy;
            float cloud = settings.Weather && preset is not (WeatherPreset.Sunny or WeatherPreset.Drought) ? 1 : 0;
            float rain = settings.Weather && (preset == WeatherPreset.Rain || preset == WeatherPreset.Storm) ? 1 : 0;
            float snow = settings.Weather && preset == WeatherPreset.Snow ? 1 : 0;
            float blend = 1 - MathF.Exp(-(float)elapsed * 0.7f);
            Cloud += (cloud - Cloud) * blend;
            Rain += (rain - Rain) * blend;
            Snowfall += (snow - Snowfall) * blend;
            Storm += ((settings.Weather && preset == WeatherPreset.Storm ? 1 : 0) - Storm) * blend;
            float gust = 0.8f + 0.2f * MathF.Sin((float)(simulationTime * 0.43));
            // Snowfall rides a steady breeze; a storm turns it into blowing snow (a blizzard) with the same strong wind.
            Wind = settings.Weather ? new OpenTK.Mathematics.Vector2(1, 0.35f) * (Rain * 1.4f + Snowfall * 1.1f + Storm * 4) * gust : OpenTK.Mathematics.Vector2.Zero;
            double slot = Math.Floor(simulationTime / 14);
            if(settings.LightningRequest != seenLightningRequest)
            {
                seenLightningRequest = settings.LightningRequest;
                requestedLightningTime = simulationTime;
            }
            double requestedAge = simulationTime-requestedLightningTime;
            manualLightning = requestedAge >= 0 && requestedAge < 0.65;
            double age = manualLightning ? requestedAge : simulationTime - LightningOnset((long)slot);
            Flash = settings.Weather && settings.Lightning ? (manualLightning ? 1 : Storm) * StrokeFlash(age, LightningEvent) : 0;
            Wetness = Math.Clamp(Wetness + (float)elapsed * (Rain * 0.14f + (snow == 0 ? SnowCover * 0.018f : 0) - (1 - Rain) * 0.025f * (1 - SnowCover * 0.8f)), 0, 1);
            SnowCover = Math.Clamp(SnowCover + (float)elapsed * (Snowfall * 0.055f - (snow == 0 ? 0.014f : 0)), 0, 1);
            if (!settings.ExperimentalSnow) Snowfall = SnowCover = 0;
            UpdateBlizzard(settings);
        }

        /// <summary>
        /// Brightness of one cloud-to-ground flash, <paramref name="age"/> seconds after onset. A negative flash carries 2-4
        /// return strokes a few tens of milliseconds apart (Rakov &amp; Uman; NWS), each a sharp pulse of some 30 ms, the later
        /// ones weaker, over a faint continuing-current glow: the flicker the eye sees. Deterministic per strike slot; the
        /// whole flash lasts under 0.65 s and never exceeds 0.35.
        /// </summary>
        internal static float StrokeFlash(double age, long slot)
        {
            if (age < 0 || age >= 0.65) return 0;
            static double Hash(long s, int k) { double h = Math.Sin(s * 12.9898 + k * 78.233) * 43758.5453; return h - Math.Floor(h); }
            int strokes = 2 + (int)(Hash(slot, 1) * 3);
            double start = 0, sum = 0.18 * Math.Exp(-age * 5);
            for (int k = 0; k < strokes; k++)
            {
                if (k > 0) start += 0.04 + 0.05 * Hash(slot, 10 + k);
                if (age < start) break;
                double amplitude = k == 0 ? 1 : 0.5 + 0.3 * Hash(slot, 20 + k);
                sum += amplitude * Math.Exp(-(age - start) * 30);
            }
            return (float)(0.22 * Math.Min(1.5, sum));
        }

        internal static WeatherPreset AutomaticPreset(double time) => ((int)(time / 45) % 6) switch
        {
            0 or 5 => WeatherPreset.Sunny,
            1 or 3 => WeatherPreset.Cloudy,
            2 => WeatherPreset.Rain,
            _ => WeatherPreset.Storm
        };

        internal void Reset()
        {
            Cloud = Rain = Snowfall = Wetness = SnowCover = Storm = Flash = Blizzard = 0;
            Wind = CloudOffset = OpenTK.Mathematics.Vector2.Zero;
            requestedLightningTime = double.NegativeInfinity; manualLightning = false;
            Time = previousTime = 0;
            started = false;
        }
    }
}
