using System;
using System.Collections.Generic;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace ForesTycoon.OpenGl
{
    /// <summary>
    /// Instanced disturbance particles. Each source is uploaded once; its particles are instances that share the
    /// source's attributes (divisor = particles per source) and derive their motion in the shader from time and seed,
    /// so the CPU cost follows the number of burning tiles, not the number of particles.
    /// </summary>
    internal sealed class OpenGlParticleRenderer : IParticleBackend
    {
        // Particles per source by kind: Flame, Smoke, Ember, Dust, Fume, Steam.
        private static readonly int[] perSource = { 16, 10, 8, 10, 30, 20 };
        private static readonly bool[] additive = { false, false, true, false, false, false };
        private readonly RenderResourceOwner owner = new();
        private readonly List<ParticleSource>[] byKind = { new(), new(), new(), new(), new(), new() };
        private float[] upload = Array.Empty<float>();
        private int program, vao, buffer;
        private bool disposed;
        public int SubmittedParticles { get; private set; }

        public void Draw(IReadOnlyList<ParticleSource> sources, Vector3 right, Vector3 up, Vector2 wind, float seconds)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            owner.Check();
            SubmittedParticles = 0;
            foreach (var list in byKind) list.Clear();
            foreach (var source in sources) if (source.Kind < byKind.Length) byKind[(int)source.Kind].Add(source);
            if (sources.Count == 0) return;
            if (program == 0) Initialize();
            GL.GetInteger(GetPName.CurrentProgram, out int previousProgram);
            GL.GetInteger(GetPName.ArrayBufferBinding, out int previousBuffer);
            try {
                int floats = sources.Count * 8, at = 0;
                if (upload.Length < floats) Array.Resize(ref upload, Math.Max(floats, upload.Length * 2));
                foreach (var list in byKind)
                    foreach (var s in list) {
                        upload[at++] = s.Position.X; upload[at++] = s.Position.Y; upload[at++] = s.Position.Z; upload[at++] = s.Radius;
                        upload[at++] = s.Intensity; upload[at++] = s.Seed; upload[at++] = s.Age; upload[at++] = s.Kind;
                    }
                GL.UseProgram(program);
                var camera = RenderDevice.ViewProjection;
                GL.UniformMatrix4(GlProgram.Uniform(program, "camera"), false, ref camera);
                GL.Uniform3(GlProgram.Uniform(program, "right"), right);
                GL.Uniform3(GlProgram.Uniform(program, "up"), up);
                GL.Uniform4(GlProgram.Uniform(program, "wind_time_metre"), wind.X, wind.Y, seconds % 4096, WorldScale.MetresToWorld);
                GL.Uniform3(GlProgram.Uniform(program, "daylight"), Daylight.Current.SkyTint);
                GL.BindVertexArray(vao); GL.BindBuffer(BufferTarget.ArrayBuffer, buffer);
                GL.BufferData(BufferTarget.ArrayBuffer, at * sizeof(float), upload, BufferUsageHint.StreamDraw);
                using (RenderDevice.CreateStateScope().Enable(RenderCapability.DepthTest).Disable(RenderCapability.CullFace).AlphaBlend().DepthWrite(false)) {
                    // Smoke and dust first (they sit behind the flames), then the glowing kinds additively on top.
                    foreach (int kind in new[] { 1, 4, 5, 3, 0, 2 }) {
                        int start = 0; for (int k = 0; k < kind; k++) start += byKind[k].Count;
                        int count = byKind[kind].Count;
                        if (count == 0) continue;
                        GL.VertexAttribPointer(0, 4, VertexAttribPointerType.Float, false, 32, start * 32);
                        GL.VertexAttribPointer(1, 4, VertexAttribPointerType.Float, false, 32, start * 32 + 16);
                        GL.VertexAttribDivisor(0, perSource[kind]); GL.VertexAttribDivisor(1, perSource[kind]);
                        GL.Uniform1(GlProgram.Uniform(program, "per_source"), perSource[kind]);
                        if (additive[kind]) GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.One);
                        else GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
                        GL.DrawArraysInstanced(PrimitiveType.Triangles, 0, 6, count * perSource[kind]);
                        SubmittedParticles += count * perSource[kind];
                    }
                    // Like fog, instanced fire particles on NVIDIA can leave subsequent frames unlit
                    // unless the driver receives the particle draws before the scene is composed.
                    GL.Flush();
                    GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
                }
                RenderMetrics.RecordDraw(SubmittedParticles * 6);
                GL.BindVertexArray(0);
                var error = GL.GetError();
                if (error != ErrorCode.NoError) throw new InvalidOperationException("Particle draw failed: " + error);
            }
            finally { GL.BindBuffer(BufferTarget.ArrayBuffer, previousBuffer); GL.UseProgram(previousProgram); }
        }

        private void Initialize()
        {
            program = GlProgram.Create(@"#version 330 core
layout(location=0) in vec4 anchor;   // xyz position, w radius
layout(location=1) in vec4 source;   // intensity, seed, age, kind
uniform mat4 camera;
uniform vec3 right, up, daylight;
uniform vec4 wind_time_metre;
uniform int per_source;
out vec2 uv;
out vec4 look;   // rgb colour, a opacity
out float soft, round_;
float hash(float n){ return fract(sin(n) * 43758.5453); }
void main(){
    const vec2 corners[6] = vec2[6](vec2(-1,-1),vec2(1,-1),vec2(1,1),vec2(-1,-1),vec2(1,1),vec2(-1,1));
    uv = corners[gl_VertexID];
    float i = float(gl_InstanceID % per_source), seed = source.y, t = wind_time_metre.z, heat = source.x;
    int kind = int(source.w + 0.5);
    float h1 = hash(seed * 1.31 + i * 7.7), h2 = hash(seed * 2.17 + i * 3.1), h3 = hash(seed * 0.73 + i * 5.3);
    vec2 scatter = (vec2(h1, h2) * 2 - 1) * anchor.w;
    vec2 wind = wind_time_metre.xy;
    vec3 at = anchor.xyz; float size = 1; soft = 0.55; round_ = 0;
    // Sizes and heights are in metres (m = world units per metre), so the effects keep the diorama scale.
    float m = wind_time_metre.w;
    if (kind == 0) {          // flame tongue: licks upward, narrows, deep orange to red to clear
        float life = fract(t * (1.1 + 0.8 * h3) + h1);
        at += vec3(scatter * (1 - life * 0.6), (1 + (4 + 10 * heat) * life) * m);
        at.xy += wind * 0.4 * m * life * life;
        size = mix(2.2, 0.6, life) * (0.6 + 0.6 * heat) * m;
        look = vec4(mix(vec3(1, .72, .25), vec3(.85, .22, .06), smoothstep(.1, .8, life)), (1 - life) * 0.75);
        soft = 0.2;
    } else if (kind == 1) {   // smoke column: slow, widening, leaning downwind
        float life = fract(t * (0.06 + 0.04 * h3) + h1);
        float rise = (6 + 34 * life) * (0.5 + 0.5 * heat) * m;
        at += vec3(scatter * 0.5 + wind * rise * 0.08, rise);
        size = mix(2.5, 11, life) * (0.6 + 0.5 * heat) * m;
        float grey = mix(0.16, 0.52, life);
        look = vec4(vec3(grey, grey * 0.97, grey * 0.95), sin(life * 3.1416) * 0.5 * heat);
    } else if (kind == 2) {   // embers: small sparks wandering up
        float life = fract(t * (0.5 + 0.5 * h3) + h2);
        at += vec3(scatter + (vec2(sin(t * 3 + i), cos(t * 2.3 + i)) * 1.5 + wind * 0.6) * m * life, (3 + 18 * life * heat) * m);
        size = 0.18 * m;
        look = vec4(1, .55 + .3 * h3, .15, (1 - life) * heat);
        soft = 0.0;
    } else if (kind >= 4) {   // smoke of a chimney, steam of a cooling tower: evenly spaced puffs that swell and bend with the wind
        bool steam = kind == 5;
        float life = fract(t * (steam ? 0.05 : 0.042) + (i + h1 * 0.6) / float(per_source));
        float reach = 1.6 * anchor.w + 5 * m;
        at.z += (steam ? 3.2 : 7.0) * reach * pow(life, 1.25);
        at.xy += (wind * 2.5 + vec2(5, 1.75)) * m * pow(life, 1.8) * (steam ? 1.6 : 2.4) + (vec2(h2, h3) - 0.5) * anchor.w * (0.5 + 3 * life);
        size = mix(anchor.w * 1.05, reach, life) * (0.85 + 0.3 * h2);
        float grey = steam ? 0.96 : mix(0.30, 0.66, sqrt(life));
        look = vec4(vec3(grey, grey * 0.99, grey * 0.98) * daylight, smoothstep(0, 0.03, life) * pow(1 - life, 1.3) * heat * (steam ? 0.65 : 0.7));
        soft = 0.15; round_ = 0.1;
    } else {                  // dust of a falling stem: a low ring that spreads and settles
        float life = clamp(source.z / 3, 0, 1);
        float angle = i / float(per_source) * 6.2832 + h1;
        at += vec3(vec2(cos(angle), sin(angle)) * anchor.w * (0.3 + 1.2 * life) + wind * m * life, (0.5 + 1.5 * life) * m);
        size = mix(1.5, 4.5, life) * m;
        look = vec4(.55, .48, .38, (1 - life) * 0.5);
    }
    gl_Position = camera * vec4(at + (right * uv.x + up * uv.y) * size, 1);
}", @"#version 330 core
in vec2 uv;
in vec4 look;
in float soft, round_;
out vec4 output_color;
void main(){
    float r = length(uv);
    float alpha = look.a * (1 - smoothstep(soft, 1, r));
    if (alpha < 0.004) discard;
    output_color = vec4(look.rgb * (1 + round_ * uv.y), alpha);
}");
            vao = GL.GenVertexArray(); buffer = GL.GenBuffer();
            GL.BindVertexArray(vao); GL.BindBuffer(BufferTarget.ArrayBuffer, buffer);
            GL.EnableVertexAttribArray(0); GL.EnableVertexAttribArray(1);
            GL.BindVertexArray(0);
            var error = GL.GetError();
            if (error != ErrorCode.NoError) throw new InvalidOperationException("Particle allocation failed: " + error);
        }

        public void Dispose()
        {
            if (disposed) return; owner.CheckIfBound(); disposed = true;
            if (program != 0) GlProgram.Delete(program);
            if (vao != 0) GL.DeleteVertexArray(vao);
            if (buffer != 0) GL.DeleteBuffer(buffer);
            program = vao = buffer = 0;
        }
    }
}
