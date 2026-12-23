namespace ForesTycoon.Rendering
{
    /// <summary>
    /// Gives plain-coloured buildings and machines a material: the colour and the face's direction tell wood, brick, plaster,
    /// sheet metal, paint and glass apart. Shared by the scene shader and the model shader; needs surfaceNoise2.
    /// </summary>
    internal static class OpenGlModelSurface
    {
        /// <summary>Toward the viewer of an orthographic camera, for the vertex stage.</summary>
        internal const string Eye = "-normalize(vec3(camera[0][2],camera[1][2],camera[2][2]))";

        internal const string Functions = @"
struct ModelMaterial { float gloss, metal, glass; };
// Detail finer than a pixel fades out instead of shimmering.
float modelFade(vec2 q){ vec2 w=fwidth(q); return clamp(1.6-1.6*max(w.x,w.y),0.0,1.0); }
float modelNoise(vec2 q){ return mix(0.5,surfaceNoise2(q),modelFade(q)); }
// p and up_n: place and normal fixed to the model, Z up. grain 0 leaves the pattern out where the place is not fixed.
vec3 modelDetail(vec3 base, vec3 p, vec3 up_n, float grain, float masonry, out ModelMaterial m){
    vec3 c=pow(max(base,vec3(0)),vec3(1.0/2.2));
    float hi=max(c.r,max(c.g,c.b)), lo=min(c.r,min(c.g,c.b)), s=(hi-lo)/max(hi,0.001);
    float warm=step(c.b,c.g)*step(c.g,c.r), hue=(c.g-c.b)/max(c.r-c.b,0.001);
    float glass=step(c.r,c.g)*step(c.g,c.b)*smoothstep(0.21,0.30,s)*smoothstep(0.72,0.84,c.g/max(c.b,0.001));
    float wood=warm*smoothstep(0.26,0.36,s)*(1.0-smoothstep(0.68,0.76,s))*smoothstep(0.32,0.40,hue)*(1.0-smoothstep(0.62,0.70,hue));
    float brick=masonry*warm*smoothstep(0.42,0.50,s)*(1.0-smoothstep(0.60,0.66,s))*(1.0-smoothstep(0.27,0.32,hue));
    float neutral=1.0-smoothstep(0.17,0.27,s);
    // A warm grey is stone or gravel, a cold one is sheet metal.
    float metal=neutral*(1.0-smoothstep(0.44,0.62,hi))*(1.0-smoothstep(1.05,1.15,c.r/max(c.b,0.001)));
    float mineral=neutral*(1.0-metal);
    float paint=clamp(1.0-glass-wood-brick-neutral,0.0,1.0);
    m.gloss=clamp(paint*0.70+metal*0.45+glass+wood*0.08+mineral*0.05,0.0,1.0);
    m.metal=metal; m.glass=glass;
    if(grain<=0.0) return base;
    float level=smoothstep(0.55,0.9,abs(up_n.z));
    float along=abs(up_n.x)>abs(up_n.y)?p.y:p.x;
    vec2 wall=mix(vec2(along,p.z),p.xy,level);
    float broad=surfaceNoise2(wall*0.9+11.0)*0.6+modelNoise(wall*2.7)*0.4;
    float fine=modelNoise(wall*13.0);
    float k=0.80+0.40*broad;
    // Boards and logs: long fibres, now and then a darker one.
    float fibre=modelNoise(wall*vec2(1.4,19.0));
    k*=1.0+wood*((fibre-0.5)*0.75-0.32*smoothstep(0.66,0.8,modelNoise(wall*vec2(0.7,7.0)+3.0)));
    // Sheet metal: streaks where water runs down.
    k*=1.0+metal*(modelNoise(wall*vec2(9.0,0.8))-0.5)*0.60;
    // Sheet metal is a bluish grey; a neutral dark one is rubber, a black one an open doorway: those do not rust.
    float rust=metal*smoothstep(0.24,0.34,hi)*smoothstep(1.03,1.10,c.b/max(c.r,0.001))*smoothstep(0.60,0.80,modelNoise(wall*vec2(2.6,1.1)+23.0)*0.75+fine*0.25);
    base=mix(base,vec3(0.21,0.085,0.035),rust*0.55);
    m.gloss*=1.0-0.8*rust;
    // Plaster, concrete and gravel: blotches and grit; soot gathers in vertical runs.
    k*=1.0+mineral*((fine-0.5)*mix(0.26,0.60,level)-(1.0-level)*0.34*smoothstep(0.6,0.85,modelNoise(wall*vec2(3.2,0.45)+5.0)));
    // Paint: bleached here, dusty there, with fine scratches.
    float dust=paint*smoothstep(0.52,0.78,modelNoise(wall*1.9+17.0))*(0.55+0.45*fine);
    base=mix(base,base*0.55+vec3(0.11,0.095,0.07),dust*0.55);
    m.gloss*=1.0-0.6*dust;
    k*=1.0+paint*((broad-0.5)*0.30+(fine-0.5)*0.20+0.35*smoothstep(0.80,0.90,modelNoise(wall*vec2(2.2,30.0)+9.0)));
    if(brick>0.0&&level<0.5){
        vec2 q=wall/vec2(0.25,0.11); q.x+=0.5*mod(floor(q.y),2.0);
        vec2 e=abs(fract(q)-0.5);
        float joint=max(smoothstep(0.43,0.48,e.x),smoothstep(0.36,0.45,e.y));
        float show=brick*(1.0-level)*modelFade(q*1.5);
        k*=1.0+show*(hash2(floor(q))-0.5)*0.60;
        base=mix(base,vec3(0.42,0.38,0.33),show*joint*0.6);
    }
    return base*k;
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
