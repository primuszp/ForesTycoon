using System;
using System.Collections.Generic;
using System.Drawing;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace ForesTycoon.OpenGl
{
    internal sealed class OpenGlForestWeatherRenderer : IForestWeatherBackend
    {
        private readonly RenderResourceOwner owner = new();
        private readonly List<FogSource> mist = new();
        private readonly List<Vector3> crowns = new();
        private readonly List<(Vector3 A, Vector3 B, float Width)> segments = new();
        private float[] upload = Array.Empty<float>();
        private long eventId = long.MinValue;
        private int fogProgram, vao, buffer, depthTexture, depthFramebuffer, depthWidth, depthHeight;
        private readonly List<(Vector4 Position, Vector4 Life)> particles = new();
        private bool disposed, depthFallback, flushAfterFog;
        private int submittedParticles, submittedSegments;
        private long bufferPayload;
        public void BeginFrame(GraphicsSettings settings)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            owner.CheckIfBound();
            if ((long)depthWidth * depthHeight > settings.FogDepthBudgetBytes / 4) ReleaseDepth();
        }
        internal (int Texture, int Framebuffer) DepthHandles => (depthTexture, depthFramebuffer);
        public ForestWeatherMetrics Metrics => new(submittedParticles, submittedSegments,
            (long)upload.Length * 4 + (long)particles.Capacity * 32 + (long)mist.Capacity * System.Runtime.CompilerServices.Unsafe.SizeOf<FogSource>()
                + (long)crowns.Capacity * 12 + (long)segments.Capacity * 28,
            bufferPayload + (long)depthWidth * depthHeight * 4, 0, depthFallback);
        public void Draw(Terrain terrain, ForestSystem forest, WeatherVisualState weather, GraphicsSettings settings, RenderContext context,EnvironmentSystem environment=null)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            owner.Check();
            // Leave the GL state as found: later passes (and the next frame) rely on their program, buffer and texture units.
            GL.GetInteger(GetPName.CurrentProgram, out int program);
            GL.GetInteger(GetPName.ArrayBufferBinding, out int arrayBuffer);
            GL.ActiveTexture(TextureUnit.Texture3); GL.GetInteger(GetPName.TextureBinding2D, out int unit3); GL.ActiveTexture(TextureUnit.Texture0);
            try { DrawWeather(terrain, forest, weather, settings, context, environment); }
            finally {
                GL.ActiveTexture(TextureUnit.Texture3); GL.BindTexture(TextureTarget.Texture2D, unit3); GL.ActiveTexture(TextureUnit.Texture0);
                GL.BindBuffer(BufferTarget.ArrayBuffer, arrayBuffer);
                GL.UseProgram(program);
            }
        }

        private void DrawWeather(Terrain terrain, ForestSystem forest, WeatherVisualState weather, GraphicsSettings settings, RenderContext context, EnvironmentSystem environment)
        {
            submittedParticles = submittedSegments = 0; depthFallback = false;
            if((!settings.Fog || settings.FogDensity <= 0) && weather.Flash < 0.002f) return;
            terrain.CollectForestWeather(mist, forest, crowns, settings.Lightning && weather.Flash >= 0.002f && eventId != weather.LightningEvent,environment,
                settings.Fog && settings.FogDensity > 0 ? settings.FogSourceBudget : 0);
            var basis=FogParticleMotion.CameraBasis(context.CameraYaw,context.CameraTilt);
            Vector3 right=basis.Right, up=basis.Up;
            if(settings.Fog && settings.FogDensity > 0 && mist.Count>0)
            {
                if(fogProgram == 0) InitializeFog();

                particles.Clear();
                int sourceStride = Math.Max(1, (int)Math.Ceiling(mist.Count / (double)settings.FogSourceBudget));
                for(int sourceIndex = 0; sourceIndex < mist.Count; sourceIndex += sourceStride)
                {
                    FogSource source = mist[sourceIndex];
                    float heating=(1-weather.Cloud)*Math.Clamp(settings.SunElevation/80,0,1);
                    float density=FogHabitat.Density(source,weather.Time,weather.Wetness,weather.Wind.Length,heating);
                    if(density<0.015f) continue;
                    Vector4 anchor=source.Position;
                    for(int layer=0;layer<settings.FogLayers;layer++)
                    {
                        var sample=FogParticleMotion.Sample(anchor,layer,weather.Time);
                        Vector4 life=sample.Life; life.X*=density;
                        if (life.X * settings.FogDensity * .38f < .003f) continue;
                        Vector4 position=sample.Position;
                        if(!terrain.TryGetVisualGround(position.X,position.Y,out float ground)) continue;
                        position.Z=Math.Max(ground,source.Water>0?source.Position.Z-1.4f:ground)+2.2f+layer*0.8f;
                        float halfHeight = 3.2f + life.Y;
                        if (RenderDevice.Visibility.SphereVisible(position.Xyz, MathF.Sqrt(position.W * position.W + halfHeight * halfHeight)))
                            particles.Add((position,life));
                    }
                }
                if (particles.Count > 0)
                {
                GL.GetInteger(GetPName.Viewport, viewport);
                int sharedDepth = 0;
                if ((long)viewport[2] * viewport[3] * 4 <= settings.FogDepthBudgetBytes &&
                    context.SceneDepth?.Resolve(viewport[0], viewport[1], viewport[2], viewport[3]) is Rendering.OpenGl.OpenGlPostProcess.SceneDepth resolved)
                    sharedDepth = resolved.Texture;
                if (sharedDepth != 0 && depthTexture != 0) ReleaseDepth();
                depthFallback = sharedDepth == 0 && !CaptureDepth(settings.FogDepthBudgetBytes);
                // Back-to-front ordering avoids view-dependent alpha seams.
                Vector3 forward=Vector3.Cross(right,up);
                particles.Sort((a,b)=>Vector3.Dot(a.Position.Xyz,forward).CompareTo(Vector3.Dot(b.Position.Xyz,forward)));
                GL.UseProgram(fogProgram);
                Matrix4 camera=RenderDevice.ViewProjection;
                Matrix4 inverse=camera.Inverted();
                GL.UniformMatrix4(GlProgram.Uniform(fogProgram,"inverse_camera"),false,ref inverse);
                GL.Uniform4(GlProgram.Uniform(fogProgram,"viewport"),(float)viewport[0],(float)viewport[1],(float)viewport[2],(float)viewport[3]);
                GL.ActiveTexture(TextureUnit.Texture3); GL.BindTexture(TextureTarget.Texture2D, sharedDepth != 0 ? sharedDepth : depthTexture);
                GL.Uniform1(GlProgram.Uniform(fogProgram,"scene_depth"),3);
                GL.Uniform1(GlProgram.Uniform(fogProgram,"soft_depth"), depthFallback ? 0 : 1);
                GL.UniformMatrix4(GlProgram.Uniform(fogProgram,"camera"),false,ref camera);
                GL.Uniform3(GlProgram.Uniform(fogProgram,"right"),right);
                GL.Uniform3(GlProgram.Uniform(fogProgram,"up"),up);
                GL.Uniform3(GlProgram.Uniform(fogProgram,"climate"),(float)(weather.Time%4096),
                    settings.FogDensity,weather.Flash);
                GL.BindVertexArray(vao); GL.BindBuffer(BufferTarget.ArrayBuffer,buffer);
                if (upload.Length < particles.Count * 8) Array.Resize(ref upload, Math.Max(particles.Count * 8, upload.Length * 2));
                float[] data = upload;
                for(int i=0;i<particles.Count;i++){
                    var p=particles[i];
                    data[i*8]=p.Position.X; data[i*8+1]=p.Position.Y; data[i*8+2]=p.Position.Z; data[i*8+3]=p.Position.W;
                    data[i*8+4]=p.Life.X; data[i*8+5]=p.Life.Y; data[i*8+6]=p.Life.Z; data[i*8+7]=p.Life.W;
                }
                GL.BufferData(BufferTarget.ArrayBuffer,particles.Count*8*sizeof(float),data,BufferUsageHint.StreamDraw);
                var uploadError = GL.GetError();
                if (uploadError != ErrorCode.NoError) throw new InvalidOperationException("Fog particle upload failed: " + uploadError);
                bufferPayload = (long)particles.Count * 32;
                using(RenderDevice.CreateStateScope().Enable(RenderCapability.DepthTest).Disable(RenderCapability.CullFace).AlphaBlend().DepthWrite(false))
                {
                    GL.DrawArraysInstanced(PrimitiveType.Triangles,0,6,particles.Count);
                    // Submit the fog now. Without it the NVIDIA driver (threaded optimisation, seen on a Quadro P1000 /
                    // 581.42) rendered every later frame's scene grey and unlit once fog appeared; synchronous debug
                    // output or a flush here both prevent it. One flush per frame, only while fog is drawn.
                    if (flushAfterFog) GL.Flush();
                    RenderMetrics.RecordDraw(particles.Count*6);
                    submittedParticles = particles.Count;
                }
                GL.BindVertexArray(0); GL.ActiveTexture(TextureUnit.Texture0);
                }
            }
            if(weather.Flash < 0.002f || !settings.Lightning) return;
            if(eventId != weather.LightningEvent)
            {
                eventId=weather.LightningEvent; segments.Clear();
                if(crowns.Count == 0) return;
                var random=new Random(unchecked((int)eventId*7919+20261003));
                Vector3 target=crowns[random.Next(crowns.Count)];
                terrain.GetWeatherBounds(out _,out Vector3 max);
                Vector3 start=target+new Vector3((random.NextSingle()-0.5f)*12,(random.NextSingle()-0.5f)*12,
                    Math.Max(24,max.Z+18-target.Z));
                Vector3 previous=start;
                const int steps=24;
                for(int i=1;i<=steps;i++)
                {
                    float t=i/(float)steps;
                    Vector3 point=Vector3.Lerp(start,target,t);
                    // A stepped leader: sharp sideways kinks, wider high up and settling onto the struck crown.
                    if(i<steps) point+=new Vector3((random.NextSingle()-0.5f)*5.5f,(random.NextSingle()-0.5f)*5.5f,0)*(1.15f-t*0.6f);
                    segments.Add((previous,point,1));
                    if(i%5==0 && i<steps-3)
                    {
                        Vector3 branch=point;
                        for(int j=0;j<6;j++){
                            Vector3 end=branch+new Vector3((random.NextSingle()-0.5f)*5,(random.NextSingle()-0.5f)*5,-2.2f);
                            segments.Add((branch,end,0.45f)); branch=end;
                        }
                    }
                    previous=point;
                }
            }
            if(segments.Count == 0) return;
            RenderDevice.Visuals.Kind=SurfaceKind.Plain;
            using(RenderDevice.CreateStateScope().Enable(RenderCapability.DepthTest).Disable(RenderCapability.CullFace).AlphaBlend().DepthWrite(false))
            {
                DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads,()=>{
                    float power=Math.Clamp(weather.Flash/0.22f,0,1);
                    foreach(var segment in segments)
                    {
                        // Wide violet-blue corona, a bright halo and a white-hot core: legible at diorama scale.
                        Ribbon(segment.A,segment.B,right,0.7f*segment.Width,Color.FromArgb((int)(55*power),150,170,255));
                        Ribbon(segment.A,segment.B,right,0.26f*segment.Width,Color.FromArgb((int)(150*power),190,215,255));
                        Ribbon(segment.A,segment.B,right,0.11f*segment.Width,Color.FromArgb((int)(255*power),250,252,255));
                    }
                });
                submittedSegments = segments.Count;
            }
        }
        private static void Ribbon(Vector3 a,Vector3 b,Vector3 right,float width,Color color)
        {
            Vector3 offset=right*width;
            DynamicPrimitiveBatch.Color4(color);
            DynamicPrimitiveBatch.Vertex3(a-offset); DynamicPrimitiveBatch.Vertex3(a+offset);
            DynamicPrimitiveBatch.Vertex3(b+offset); DynamicPrimitiveBatch.Vertex3(b-offset);
        }
        private void InitializeFog()
        {
            try { InitializeFogCore(); }
            catch { ReleaseResources(); throw; }
        }
        private void InitializeFogCore()
        {
            flushAfterFog = GL.GetString(StringName.Vendor)?.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) == true;
            fogProgram=GlProgram.Create(@"#version 330 core
layout(location=0) in vec4 anchor;
layout(location=1) in vec4 life;
uniform mat4 camera;
uniform vec3 right,up;
out vec2 uv;
out vec3 world;
out vec4 particle;
const vec2 corners[6]=vec2[6](vec2(-1,-1),vec2(1,-1),vec2(1,1),vec2(-1,-1),vec2(1,1),vec2(-1,1));
void main(){
    uv=corners[gl_VertexID]; particle=life;
    world=anchor.xyz+right*uv.x*anchor.w+up*uv.y*(3.2+life.y);
    gl_Position=camera*vec4(world,1);
}",@"#version 330 core
in vec2 uv;
in vec3 world;
in vec4 particle;
uniform vec3 climate;
uniform mat4 inverse_camera;
uniform vec4 viewport;
uniform sampler2D scene_depth;
uniform bool soft_depth;
out vec4 output_color;
float hash(vec2 p){return fract(sin(dot(p,vec2(127.1,311.7)))*43758.5453);}
float noise(vec2 p){
    vec2 i=floor(p),f=fract(p); f=f*f*(3-2*f);
    return mix(mix(hash(i),hash(i+vec2(1,0)),f.x),mix(hash(i+vec2(0,1)),hash(i+vec2(1)),f.x),f.y);
}
void main(){
    float edge=(1-smoothstep(0.5,1,length(uv)));
    if (edge*particle.x*climate.y*0.38 < 0.003) { output_color=vec4(0); return; }
    vec2 screen=(gl_FragCoord.xy-viewport.xy)/viewport.zw;
    float intersection=1;
    if(soft_depth){
        float depth=texture(scene_depth,screen).r;
        vec4 scene=inverse_camera*vec4(screen*2-1,depth*2-1,1);
        intersection=clamp(length(scene.xyz/scene.w-world)/1.8,0,1);
    }
    vec2 q=uv*3.2+vec2(particle.z,particle.w)+vec2(climate.x*0.018,-climate.x*0.012);
    float density=noise(q)*0.65+noise(q*2.03)*0.25+noise(q*4.1)*0.1;
    float alpha=edge*smoothstep(0.1,0.6,density)*particle.x*climate.y*0.38*intersection;
    if(alpha<0.003) alpha=0.0;
    output_color=vec4(vec3(0.74,0.79,0.81)+vec3(0.5,0.6,0.8)*climate.z,alpha);
}");
            vao=GL.GenVertexArray(); buffer=GL.GenBuffer();
            GL.BindVertexArray(vao); GL.BindBuffer(BufferTarget.ArrayBuffer,buffer);
            GL.EnableVertexAttribArray(0);
            GL.VertexAttribPointer(0,4,VertexAttribPointerType.Float,false,32,0);
            GL.VertexAttribDivisor(0,1);
            GL.EnableVertexAttribArray(1);
            GL.VertexAttribPointer(1,4,VertexAttribPointerType.Float,false,32,16);
            GL.VertexAttribDivisor(1,1); GL.BindVertexArray(0);
            var error = GL.GetError();
            if (error != ErrorCode.NoError) throw new InvalidOperationException("Fog allocation failed: " + error);
        }
        private readonly int[] viewport=new int[4];
        internal bool CaptureDepth(long budgetBytes)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            owner.Check();
            GL.GetInteger(GetPName.Viewport,viewport);
            GL.GetInteger(GetPName.MaxTextureSize, out int deviceLimit);
            var plan = FogDepthPlan.Create(viewport[2], viewport[3], budgetBytes, deviceLimit);
            if (plan.PayloadBytes == 0) { ReleaseDepth(); return false; }
            GL.GetInteger(GetPName.DrawFramebufferBinding,out int draw);
            GL.GetInteger(GetPName.ReadFramebufferBinding,out int read);
            try
            {
                if(depthTexture==0){depthTexture=GL.GenTexture(); depthFramebuffer=GL.GenFramebuffer();}
                GL.ActiveTexture(TextureUnit.Texture3); GL.BindTexture(TextureTarget.Texture2D,depthTexture);
                if(depthWidth!=viewport[2] || depthHeight!=viewport[3]){
                    GL.TexImage2D(TextureTarget.Texture2D,0,PixelInternalFormat.DepthComponent24,plan.Width,plan.Height,0,PixelFormat.DepthComponent,PixelType.Float,IntPtr.Zero);
                    GL.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureMinFilter,(int)TextureMinFilter.Nearest);
                    GL.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureMagFilter,(int)TextureMagFilter.Nearest);
                    GL.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureWrapS,(int)TextureWrapMode.ClampToEdge);
                    GL.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureWrapT,(int)TextureWrapMode.ClampToEdge);
                }
                GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer,depthFramebuffer);
                GL.FramebufferTexture2D(FramebufferTarget.DrawFramebuffer,FramebufferAttachment.DepthAttachment,TextureTarget.Texture2D,depthTexture,0);
                GL.DrawBuffer(DrawBufferMode.None);
                GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer,depthFramebuffer);
                GL.ReadBuffer(ReadBufferMode.None);
                if(GL.CheckFramebufferStatus(FramebufferTarget.DrawFramebuffer)!=FramebufferErrorCode.FramebufferComplete)
                    throw new InvalidOperationException("Fog depth framebuffer is incomplete.");
                GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer,draw);
                GL.BlitFramebuffer(viewport[0],viewport[1],viewport[0]+plan.Width,viewport[1]+plan.Height,0,0,plan.Width,plan.Height,ClearBufferMask.DepthBufferBit,BlitFramebufferFilter.Nearest);
                var error = GL.GetError();
                if (error != ErrorCode.NoError) throw new InvalidOperationException("Fog depth allocation/copy failed: " + error);
                depthWidth = plan.Width; depthHeight = plan.Height;
                return true;
            }
            catch { ReleaseDepth(); throw; }
            finally{
                GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer,draw);
                GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer,read);
                GL.ActiveTexture(TextureUnit.Texture0);
            }
        }
        public void Dispose()
        {
            if (disposed) return; owner.CheckIfBound(); disposed = true; ReleaseResources();
        }
        private void ReleaseDepth()
        {
            if(depthTexture!=0) GL.DeleteTexture(depthTexture);
            if(depthFramebuffer!=0) GL.DeleteFramebuffer(depthFramebuffer);
            depthTexture=depthFramebuffer=depthWidth=depthHeight=0;
        }
        private void ReleaseResources()
        {
            if(fogProgram!=0) GlProgram.Delete(fogProgram);
            if(vao!=0) GL.DeleteVertexArray(vao);
            if(buffer!=0) GL.DeleteBuffer(buffer);
            ReleaseDepth(); fogProgram=vao=buffer=0; bufferPayload=0;
            upload=Array.Empty<float>(); mist.Clear(); mist.TrimExcess(); crowns.Clear(); crowns.TrimExcess(); segments.Clear(); segments.TrimExcess(); particles.Clear(); particles.TrimExcess();
            submittedParticles=submittedSegments=0; depthFallback=false;
        }
    }
}
