namespace ForesTycoon.Ecology;

internal readonly record struct EnvironmentSample(double Time, double YearFraction, WeatherPreset Preset,
    double Cloud, double WindSpeed, double RainRate, double LiquidRainRate, double SnowfallRate,
    double MeanWetness, double MeanSnowCover)
{
    internal static EnvironmentSample From(EnvironmentSystem env) => new(env.Time, env.Time / env.ForestYearSeconds,
        env.Preset, env.Cloud, env.WindSpeed, env.RainRate, env.LiquidRainRate, env.SnowfallRate, env.MeanWetness, env.MeanSnowCover);
}
