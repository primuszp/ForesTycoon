namespace ForesTycoon.Rendering
{
    /// <summary>
    /// Gives plain-coloured buildings and machines a material: the colour tells wood, plaster, sheet metal,
    /// paint and glass apart, and with it how the surface shines. Shared by the scene shader and the model shader; needs surfaceNoise2.
    /// </summary>
    public static class OpenGlModelSurface
    {
        /// <summary>Toward the viewer of an orthographic camera, for the vertex stage.</summary>
        public const string Eye = "-normalize(vec3(camera[0][2],camera[1][2],camera[2][2]))";

        public const string Functions = @"
struct ModelMaterial { float gloss, metal, glass; };
// Buildings and vehicles keep their clean, plain colours: the material only tells how they shine.
ModelMaterial modelMaterial(vec3 base){
    ModelMaterial m;
    vec3 c=pow(max(base,vec3(0)),vec3(1.0/2.2));
    float hi=max(c.r,max(c.g,c.b)), lo=min(c.r,min(c.g,c.b)), s=(hi-lo)/max(hi,0.001);
    float warm=step(c.b,c.g)*step(c.g,c.r), hue=(c.g-c.b)/max(c.r-c.b,0.001);
    float glass=step(c.r,c.g)*step(c.g,c.b)*smoothstep(0.21,0.30,s)*smoothstep(0.72,0.84,c.g/max(c.b,0.001));
    float wood=warm*smoothstep(0.26,0.36,s)*(1.0-smoothstep(0.68,0.76,s))*smoothstep(0.32,0.40,hue)*(1.0-smoothstep(0.62,0.70,hue));
    float neutral=1.0-smoothstep(0.17,0.27,s);
    // A warm grey is stone or gravel, a cold one is sheet metal.
    float metal=neutral*(1.0-smoothstep(0.44,0.62,hi))*(1.0-smoothstep(1.05,1.15,c.r/max(c.b,0.001)));
    float mineral=neutral*(1.0-metal);
    float paint=clamp(1.0-glass-wood-neutral,0.0,1.0);
    m.gloss=clamp(paint*0.70+metal*0.45+glass+wood*0.08+mineral*0.05,0.0,1.0);
    m.metal=metal; m.glass=glass;
    return m;
}
// Light from the sky above and off the ground below.
vec3 modelAmbient(vec3 n){ return mix(vec3(0.40,0.37,0.33),vec3(1.10,1.14,1.20),smoothstep(-0.8,1.0,n.z)); }
// Sun glint, a mirrored sky and a soft rim; light is the sunlight that reaches the point.
vec3 modelShine(vec3 lit_base, ModelMaterial m, vec3 p, vec3 n, vec3 eye, vec3 sun, vec3 light, vec3 sky){
    float facing=clamp(dot(n,eye),0.0,1.0), edge=pow(1.0-facing,4.0);
    vec3 r=reflect(-eye,n);
    // A flat face would mirror a single colour: a slightly uneven surface moves the horizon across it.
    float wave=surfaceNoise2(vec2(p.x+p.y,p.z*1.4)*0.8)-0.5;
    float height=r.z+wave*0.5;
    // Seen from above, a window would only mirror the ground: let it catch the sky, with a band of cloud across the pane.
    height=mix(height,0.55+wave*0.9,m.glass);
    float cloud=m.glass*smoothstep(0.55,0.72,surfaceNoise2(vec2((p.x+p.y+p.z)*1.6,3.0)));
    vec3 above=mix(vec3(0.62,0.70,0.76),vec3(0.24,0.42,0.66),smoothstep(0.1,0.9,height));
    vec3 mirror=mix(vec3(0.12,0.12,0.09),above,smoothstep(-0.25,0.12,height))*sky*(1.0+0.6*cloud);
    // Coloured paint tints what it mirrors, or a green roof would turn blue.
    float strongest=max(lit_base.r,max(lit_base.g,lit_base.b));
    vec3 hue=mix(lit_base/max(strongest,0.001),vec3(1),max(m.glass,0.25));
    mirror*=hue;
    float share=m.gloss*(0.17+0.70*edge)+m.glass*0.42;
    vec3 result=mix(lit_base*(1.0-0.35*m.glass),mirror,clamp(share,0.0,0.85));
    float power=mix(18.0,90.0,m.gloss);
    result+=light*hue*pow(max(dot(n,normalize(sun+eye)),0.0),power)*m.gloss*mix(0.75,1.3,max(m.glass,m.metal*0.6));
    result+=edge*sky*vec3(0.05,0.06,0.075);
    // White paint in full sun keeps its shape instead of burning out.
    return mix(result,0.70+0.26*(1.0-exp(-(result-0.70)/0.26)),step(0.70,result));
}
";
    }
}
