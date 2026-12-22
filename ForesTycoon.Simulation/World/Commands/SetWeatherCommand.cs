using System;
namespace ForesTycoon
{
    /// <summary>Duration in seconds, or -1 for the length the weather.forcedDuration rule gives.</summary>
    internal sealed class SetWeatherCommand : IWorldCommand
    {
        private readonly WeatherPreset preset;
        private readonly int intensity,duration;
        internal SetWeatherCommand(WeatherPreset preset,int intensity,int duration)
        {
            if(!Enum.IsDefined(preset)||intensity<0||intensity>100||duration!=-1&&duration is <20 or >600)
                throw new ArgumentOutOfRangeException(nameof(preset));
            this.preset=preset;this.intensity=intensity;this.duration=duration;
        }
        public WorldCommandRecord ToRecord(ulong tick)=>new(tick,WorldCommandKind.SetWeather,(int)preset,intensity,duration,0,false);
    }
}
