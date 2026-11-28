// Shared GLSL / MSL geometry expansion from clipped screen-space nodes.
struct GeneratedStroke {vec4 clip;vec4 data;int primitive;bool compact;};
GeneratedStroke generateStroke(vec4 a,vec4 b,vec4 tangents,vec4 settings,vec4 flags,int corner,vec2 viewport,bool mask){
    // A binary 4x mask needs no full-pixel AA fringe. Keep one mask-texel
    // guard, but retain the original expansion at large float coordinates.
    bool compact=mask&&max(max(abs(a.x),abs(a.y)),max(abs(b.x),abs(b.y)))<=4096.0&&settings.x<=4096.0&&settings.y*max(settings.z,1.0)<=4096.0&&max(viewport.x,viewport.y)<=4096.0;
    GeneratedStroke v;v.compact=compact;float h=settings.y,r=compact?h:max(h,0.5),pad=compact?0.25:1.0,support=r+pad;
    bool right=corner==1||corner==2,top=corner>=2;
    vec2 uv,xy;vec4 node=a;v.primitive=0;
    if(flags.x==0.0){
        if(flags.w<0.0)support=h+1.0;
        float lo=flags.w<0.0?-(flags.y==0.0?1.0:h+1.0):(flags.y==-1.0&&flags.w==0.0?0.0:-support);
        float hi=settings.x+(flags.w<0.0?(flags.z==0.0?1.0:h+1.0):(flags.z==-1.0&&flags.w==0.0?0.0:support));
        uv=vec2(right?hi:lo,top?support:-support);
        // Compute the expansion around the corresponding node to retain precision.
        node=right?b:a;float along=right?uv.x-settings.x:uv.x;
        vec2 t=tangents.xy;xy=node.xy+t*along+vec2(-t.y,t.x)*uv.y;
    }else{
        float cosine=clamp(dot(tangents.xy,tangents.zw),-1.0,1.0);
        float ratio=1.0/sqrt(max(1e-20,(1.0+cosine)*0.5));
        int join=int(settings.w);if(join==2&&ratio>settings.z)join=0;
        v.primitive=join==0?1:(join==1?2:3);
        float radius=(join==2?r*ratio:r)+pad;
        uv=vec2(right?radius:-radius,top?radius:-radius);xy=a.xy+uv;
    }
    v.clip=vec4((xy/viewport*2.0-1.0)*node.w,node.z*node.w,node.w);
    v.data=vec4(uv,settings.x,h);return v;
}
