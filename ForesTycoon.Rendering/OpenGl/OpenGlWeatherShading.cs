namespace ForesTycoon.Rendering
{
    /// <summary>
    /// Weather shading shared by every lit shader of the scene (terrain, trees and imported models), so a vehicle or a
    /// building sits in the same cloud shadow, storm light and blizzard veil as the ground beneath it. Needs
    /// <see cref="OpenGlNoiseShader.Noise"/> (surfaceNoise2) earlier in the source. Inputs: <c>weather_motion</c> =
    /// (blizzard 0-1, cloud drift x, cloud drift y, cloud shadows on), see <see cref="ISurfaceVisuals.WeatherMotion"/>.
    /// </summary>
    internal static class OpenGlWeatherShading
    {
        internal const string Functions = @"
uniform vec4 weather_motion;
// The drifting cloud coverage, matching the backdrop clouds (same scale, same drift).
float weatherCloudDensity(vec2 p){
    p=(p-weather_motion.yz)/42.0;
    return smoothstep(0.28,0.72,surfaceNoise2(p)*0.65+surfaceNoise2(p*2.03)*0.25+surfaceNoise2(p*4.1)*0.1);
}
// Share of direct sunlight reaching a point under the clouds (Beer-Lambert through the cloud slab, sampled toward the sun).
float weatherCloudTransmission(vec3 world, vec3 sun, float cloud, float storm){
    return cloud > 0.0 && weather_motion.w > 0.5 ? exp(-weatherCloudDensity(world.xy + sun.xy*18.0)*cloud*(1.2+storm)) : 1.0;
}
// Ambient dims under a storm's thick cloud base.
float weatherStormAmbient(float storm){ return 1.0 - storm*0.3; }
// Blowing snow: a cold whiteout whose gust bands race downwind with the cloud field.
vec3 weatherBlizzardVeil(vec3 base, vec3 world, float cloud){
    float blizzard = weather_motion.x;
    if(blizzard <= 0.001) return base;
    float gusts = 0.7 + 0.6 * surfaceNoise2((world.xy - weather_motion.yz * 3.0) * vec2(0.11, 0.33));
    float veil = clamp(blizzard * 0.62 * gusts, 0.0, 0.8);
    return mix(base, vec3(0.58, 0.63, 0.69) * (1.0 - 0.4 * cloud), veil);
}
";
    }
}
