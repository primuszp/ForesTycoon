// Shared GLSL/MSL arithmetic. No backend-specific API or coordinate conversion.
struct StrokeUniforms {
    vec4 color;
    vec4 directions;
    vec4 dashData;
    vec4 dashEnds[4];
    int capType; int startCap; int endCap; int primitive;
    int maskPass; int dashCount; int dashCap; int clipMask;
    vec4 depthData;
    vec4 hiddenColor;
};
#ifdef __METAL_VERSION__
#define STROKE_READ thread const StrokeUniforms&
#else
#define STROKE_READ StrokeUniforms
#endif
float boundary(STROKE_READ u, vec2 uv,int i){
    if(i<0)return 0.0;
    vec4 ends=i<4?u.dashEnds[0]:(i<8?u.dashEnds[1]:(i<12?u.dashEnds[2]:u.dashEnds[3]));
    int lane=i%4;return lane==0?ends.x:(lane==1?ends.y:(lane==2?ends.z:ends.w));
}
bool nodeOn(STROKE_READ u, vec2 uv,float phase){
    float q=fract(phase);
    for(int i=0;i<u.dashCount;i+=2)if(q>boundary(u,uv,i-1)&&q<boundary(u,uv,i))return true;
    return false;
}
float projected(STROKE_READ u, vec2 uv,float t,float len){return len*t*u.dashData.w/((1.0-t)*u.dashData.z+t*u.dashData.w);}
float intervalDistance(STROKE_READ u, vec2 uv,float lo,float hi,int sc,int ec,float h){
    if((sc==-1&&uv.x<lo)||(ec==-1&&uv.x>hi))return 1e20;
    if(uv.x<lo&&sc==2)return length(vec2(uv.x-lo,uv.y))-h;
    if(uv.x>hi&&ec==2)return length(vec2(uv.x-hi,uv.y))-h;
    if(sc==1)lo-=h;if(ec==1)hi+=h;
    vec2 q=vec2(max(lo-uv.x,uv.x-hi),abs(uv.y)-h);
    return length(max(q,0.0))+min(max(q.x,q.y),0.0);
}
float dashedDistance(STROKE_READ u, vec2 uv,float len,float h){
    if(((u.clipMask&1)!=0&&uv.x<0.0)||((u.clipMask&2)!=0&&uv.x>len))return 1e20;
    // For an affine interior mask sample the nearest on-stroke is either
    // under the sample or at one of the enclosing gap's two endpoints.
    // Use the general distance code near float ties or clipped path ends.
    if(u.maskPass==1&&u.dashData.z==u.dashData.w&&uv.x>h&&uv.x<len-h){
        float phase=u.dashData.x+uv.x/len*u.dashData.y,q=fract(phase);
        float v=abs(uv.y);
        float ext=u.dashCap==0?0.0:(u.dashCap==1?h:sqrt(max(0.0,(h-v)*(h+v))));
        float reach=ext/len*u.dashData.y;
        float tolerance=(abs(phase)+reach+1.0)*0.000001;
        bool ambiguous=q<=tolerance||q>=1.0-tolerance;
        for(int i=0;i<u.dashCount;i+=2){
            float a=boundary(u,uv,i),b=boundary(u,uv,i+1);
            if(q>=a&&q<=b){
                float gap=min(q-a,b-q);
                if(abs(gap-reach)>tolerance)return gap<reach?-1.0:1.0;
                ambiguous=true;
            }else if(q>=a-tolerance&&q<=b+tolerance)ambiguous=true;
        }
        if(!ambiguous)return -1.0;
    }
    float lambda=clamp(uv.x/len,0.0,1.0);
    float t=lambda*u.dashData.z/((1.0-lambda)*u.dashData.w+lambda*u.dashData.z);
    float cycle=floor(u.dashData.x+t*u.dashData.y),result=1e20;
    for(int i=0;i<u.dashCount;i+=2)for(int offset=-1;offset<=1;++offset){
        float a=(cycle+float(offset)+boundary(u,uv,i-1)-u.dashData.x)/u.dashData.y;
        float b=(cycle+float(offset)+boundary(u,uv,i)-u.dashData.x)/u.dashData.y;
        if(b<=0.0||a>=1.0)continue;
        int sc=a<=0.0?(u.startCap>=0?u.startCap:(a<0.0?-1:u.dashCap)):u.dashCap;
        int ec=b>=1.0?(u.endCap>=0?u.endCap:(b>1.0?-1:u.dashCap)):u.dashCap;
        result=min(result,intervalDistance(u,uv,projected(u,uv,clamp(a,0.0,1.0),len),projected(u,uv,clamp(b,0.0,1.0),len),sc,ec,h));
        // The binary mask needs membership in any dash, not the minimum distance.
        if(u.maskPass!=0&&result<=0.0)return result;
    }
    return result;
}
// CDF of a unit pixel projected onto a unit line normal: the sum of two
// independent uniforms of widths a and b (a >= b). Its density is trapezoidal.
float boxCdf(float x,float a,float b,float radius){
    float t=max(radius-abs(x),0.0);
    float tail=t>=b?(t-0.5*b)/a:0.5*(t/a)*(t/b);
    return x<0.0?tail:1.0-tail;
}
// Length of intersection with one periodic gap, in units of the period.
// lo and hi are the endpoint phases; cycles is the number of wraps.
float gapIntegral(float lo,float hi,float cycles,float start,float stop){
    float width=max(0.0,stop-start);
    return cycles*width+clamp(hi-start,0.0,width)-clamp(lo-start,0.0,width);
}
float directDashCoverage(StrokeUniforms u,vec2 uv,float len,float h,int count){
    vec2 tangent=u.directions.xy,t=abs(tangent);
    float radius=0.5*(t.x+t.y);
    float cap=u.capType==2?h:0.0;
    if(abs(uv.y)>=h+radius||uv.x < -cap-radius||uv.x>len+cap+radius)return 0.0;
    float y0=max(-h,uv.y-radius),y1=min(h,uv.y+radius);
    float period=1.0,q=0.0,first=0.0,last=len;
    if(count>0){
        period=len/u.dashData.y;
        // Keep the float normalization well conditioned for extreme affine
        // inputs. Use the original 4x4 membership samples in those cases.
        if(period<0.0001||period>1000000.0||len>131072.0){
            float sum=0.0;
            u.maskPass=1;
            for(int j=0;j<4;++j)for(int i=0;i<4;++i){
                vec2 off=(vec2(float(i),float(j))-1.5)*0.25;
                vec2 sampleUV=uv+vec2(dot(off,tangent),dot(off,vec2(-tangent.y,tangent.x)));
                sampleUV=floor(sampleUV*4096.0+0.5)/4096.0;
                if(abs(sampleUV.y)<=h&&dashedDistance(u,sampleUV,len,h)<=0.0)sum+=1.0;
            }
            return sum/16.0;
        }
        q=fract(u.dashData.x+uv.x/len*u.dashData.y);
        // Usually the pixel is well inside the path. Find the first/last
        // actual ink only when the path endpoint could affect this pixel.
        float beginPhase=u.dashData.x,endPhase=beginPhase+u.dashData.y;
        if(uv.x < cap+radius){
            float edge=1.0;
            for(int i=0;i<count;i+=2){
                float a=boundary(u,uv,i-1),b=boundary(u,uv,i);
                float k=floor(beginPhase-b)+1.0;
                edge=min(edge,max(0.0,k+a-beginPhase));
            }
            first=edge*period;
        }
        if(uv.x>len-cap-radius){
            float edge=1.0;
            for(int i=0;i<count;i+=2){
                float a=boundary(u,uv,i-1),b=boundary(u,uv,i);
                float k=ceil(endPhase-a)-1.0;
                edge=min(edge,max(0.0,endPhase-k-b));
            }
            last=len-edge*period;
        }
        if(first>=last)return 0.0;
    }
    // Longitudinally uniform pixels need only the exact strip filter or
    // can be rejected altogether, with no slice integration.
    float inversePeriod=1.0/period;
    float reach=radius*inversePeriod,gapReach=(radius+cap)*inversePeriod;
    bool allOn=count==0, singleGap=true;
    vec2 localGap=vec2(0.0);
    for(int i=0;i<count;i+=2){
        float begin=boundary(u,uv,i-1),end=boundary(u,uv,i),next=boundary(u,uv,i+1);
        // A pixel cannot span two gaps when every intervening dash is
        // wider than its entire projection along the segment.
        singleGap=singleGap&&(end-begin>2.0*reach+0.000002);
        if(q-reach>=begin&&q+reach<=end)allOn=true;
        float offset=floor(q+reach-end)-q;
        vec2 gap=vec2(end,next)+offset;
        if(gap.y>=-reach)localGap=gap*period;
        if(gap.x<=-gapReach&&gap.y>=gapReach)return 0.0;
    }
    if(singleGap&&localGap.x==localGap.y)allOn=true;
    if(allOn&&uv.x-radius>=first&&uv.x+radius<=last){
        float a=max(t.x,t.y),b=min(t.x,t.y),v=abs(uv.y);
        return clamp(boxCdf(h-v,a,b,radius)-boxCdf(-h-v,a,b,radius),0.0,1.0);
    }
    // Integrate the longitudinal cross section exactly on each slice.
    // Sample only the transverse band containing ink, including hairlines.
    vec2 inv=1.0/max(t,vec2(0.000001));
    vec2 axisRadius=0.5*inv;
    vec2 slope=vec2(tangent.y,-tangent.x)*sign(tangent)*inv;
    float step=(y1-y0)*0.25,sum=0.0;
    for(int j=0;j<4;++j){
        float y=y0+(float(j)+0.5)*step,dy=y-uv.y;
        float ext=cap>0.0?sqrt(max(0.0,(h-y)*(h+y))):0.0;
        float lo=first-uv.x-ext,hi=last-uv.x+ext;
        if(t.x>0.000001){
            float center=slope.x*dy,r=axisRadius.x;
            lo=max(lo,center-r);hi=min(hi,center+r);
        }
        if(t.y>0.000001){
            float center=slope.y*dy,r=axisRadius.y;
            lo=max(lo,center-r);hi=min(hi,center+r);
        }
        if(hi<=lo)continue;
        float ink=hi-lo;
        if(singleGap){
            ink-=max(0.0,min(hi,localGap.y-ext)-max(lo,localGap.x+ext));
        }else{
            float a=q+lo*inversePeriod,b=q+hi*inversePeriod,expand=ext*inversePeriod;
            float ca=floor(a),cb=floor(b),gaps=0.0;
            for(int i=0;i<count;i+=2){
                float start=boundary(u,uv,i)+expand,stop=boundary(u,uv,i+1)-expand;
                gaps+=gapIntegral(a-ca,b-cb,cb-ca,start,stop);
            }
            // Dilation can merge round dash caps. Subtracting the remaining
            // gaps integrates their union without counting an overlap twice.
            ink-=period*gaps;
        }
        sum+=max(0.0,ink);
    }
    return clamp(sum*step,0.0,1.0);
}
vec4 directDashFragment(StrokeUniforms u,vec2 uv,vec2 shape){
    int count=u.dashCount;
    // One shared dynamic variant avoids duplicating the large integration body.
    float coverage=directDashCoverage(u,uv,shape.x,shape.y,count);
    float alpha=u.color.a*coverage;
    return vec4(u.color.rgb*alpha,alpha);
}
vec4 strokeFragment(StrokeUniforms u,vec2 uv,vec2 shape,float strokeDepth,float sceneDepth) {
    // Integer viewport translations can change the interpolator's last bits.
    // Stabilize binary mask decisions at exact sample/edge coincidences. This
    // grid is 1024 times finer than the 4x coverage sampling grid.
    if(u.maskPass!=0)uv=floor(uv*4096.0+0.5)/4096.0;
    float len=shape.x, h=shape.y;
    bool visible=u.depthData.x==0.0||strokeDepth<=sceneDepth+u.depthData.y;
    bool hidden=!visible&&u.depthData.x==2.0;
    if(u.maskPass==0&&u.primitive==0&&u.dashCount==0){
        vec2 t=abs(u.directions.xy);
        float a=max(t.x,t.y),b=min(t.x,t.y),radius=0.5*(a+b);
        // Use the exact pixel-box integral wherever the footprint is entirely
        // along the segment body. The existing distance path handles caps.
        if(a>0.0&&uv.x>=radius&&uv.x<=len-radius){
            float v=abs(uv.y);
            float coverage=clamp(boxCdf(h-v,a,b,radius)-boxCdf(-h-v,a,b,radius),0.0,1.0);
            vec4 tint=visible?u.color:(hidden?u.hiddenColor:vec4(0.0));
            float alpha=tint.a*coverage;
            return vec4(tint.rgb*alpha,alpha);
        }
    }
    // A one-pixel filter footprint. Clamp the geometric width for hairlines
    // and scale opacity to preserve their integrated intensity.
    float r=u.maskPass!=0?h:max(h,0.5);
    float d;
    if(u.primitive!=0) {
        vec2 a=u.directions.xy,b=u.directions.zw;
        // Hard radial boundaries meet segment ends; never antialias these seams.
        if(dot(uv,a)<0.0 || dot(uv,b)>0.0) return vec4(0.0);
        float turn=sign(a.x*b.y-a.y*b.x);
        vec2 n0=turn*vec2(a.y,-a.x),n1=turn*vec2(b.y,-b.x);
        if(u.primitive==2) d=length(uv)-r;
        else if(u.primitive==1) {
            vec2 bisector=normalize(n0+n1);
            d=dot(uv,bisector)-r*sqrt(max(0.0,(1.0+dot(a,b))*0.5));
        } else d=max(dot(uv,n0),dot(uv,n1))-r;
        if(u.dashCount>0&&(!nodeOn(u,uv,u.dashData.x)||!nodeOn(u,uv,u.dashData.y)))return vec4(0.0);
    } else if(u.dashCount>0) {
        if(u.maskPass!=0&&abs(uv.y)>h)return vec4(0.0);
        d=dashedDistance(u,uv,len,h);
    } else {
        int sc=u.startCap==-2?u.capType:u.startCap,ec=u.endCap==-2?u.capType:u.endCap;
        if((sc==-1 && uv.x<0.0)||(ec==-1 && uv.x>len)) return vec4(0.0);
        float x=uv.x-clamp(uv.x,0.0,len);
        int activeCap=uv.x<len*0.5?sc:ec;
        if(activeCap==2 && x!=0.0) d=length(vec2(x,uv.y))-r;
        else {
            float lo=sc==-1?-1e20:(sc==1?-h:0.0);
            float hi=ec==-1?1e20:(ec==1?len+h:len);
            // Round caps have no longitudinal boundary inside the segment.
            if(sc==2)lo=-1e20;if(ec==2)hi=1e20;
            vec2 q=vec2(max(lo-uv.x,uv.x-hi),abs(uv.y)-r);
            d=length(max(q,0.0))+min(max(q.x,q.y),0.0);
        }
    }
    float coverage=clamp(0.5-d,0.0,1.0)*min(1.0,2.0*h);
    if(u.maskPass!=0){float c=d<=0.0?1.0:0.0;return vec4(visible?c:0.0,hidden?c:0.0,0,0);}
    vec4 tint=visible?u.color:(hidden?u.hiddenColor:vec4(0.0));
    float a=tint.a*coverage;
    return vec4(tint.rgb*a,a);
}
