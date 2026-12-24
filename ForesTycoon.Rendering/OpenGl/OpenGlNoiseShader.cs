namespace ForesTycoon.Rendering
{
    /// <summary>The value noise every procedural surface builds on.</summary>
    internal static class OpenGlNoiseShader
    {
        internal const string Hash = @"float hash2(vec2 p){return fract(sin(dot(p,vec2(127.1,311.7)))*43758.5453);}
";
        internal const string Noise = Hash + @"float surfaceNoise2(vec2 p){
    vec2 i=floor(p), f=fract(p); f=f*f*(3-2*f);
#ifdef SURFACE_NOISE_LAYER
    ivec2 size = textureSize(materials,0).xy;
    ivec2 index = ivec2(i) + size/2;
    if(all(greaterThanEqual(index,ivec2(0))) && all(lessThan(index,size))) {
        vec4 h = texelFetch(materials,ivec3(index,SURFACE_NOISE_LAYER),0);
        return mix(mix(h.x,h.y,f.x),mix(h.z,h.w,f.x),f.y);
    }
#endif
    return mix(mix(hash2(i),hash2(i+vec2(1,0)),f.x),
        mix(hash2(i+vec2(0,1)),hash2(i+vec2(1)),f.x),f.y);
}
";
    }
}
