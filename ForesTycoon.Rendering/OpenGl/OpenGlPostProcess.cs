using System;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace ForesTycoon.Rendering.OpenGl
{
    /// <summary>
    /// Miniature-photography finish for the world view. The scene is drawn into an offscreen
    /// multisampled target, then composited in full-screen passes:
    ///   1. SSAO at full resolution (half resolution stair-stepped the tree silhouettes): hemisphere samples around the surface normal rebuilt from the
    ///      (orthographic, so linear) depth, then a depth-aware blur that keeps edges crisp;
    ///   2. the occlusion applied, and colour grading;
    ///   3. depth-of-field tilt-shift: the ground at the centre of the view is in focus, blur grows
    ///      with the depth distance from it (as with a macro lens over a model), with a gather that
    ///      lets sharp foreground not bleed into the blurred background; vignette and dither.
    /// A studio backdrop replaces the flat clear colour so the terrain slab reads as a model
    /// standing on a table. Purely visual: nothing here feeds back into simulation or picking.
    /// </summary>
    internal sealed class OpenGlPostProcess : IPostProcessBackend, ISceneDepthSource
    {
        private readonly RenderResourceOwner owner = new();
        private bool disposed;
        private int msaaFramebuffer, msaaColor, msaaDepth;
        private int resolveFramebuffer, sceneTexture, depthTexture;
        private int gradeFramebuffer, gradeTexture;
        private int aoFramebuffer, aoTexture;
        private int gradeProgram, finishProgram, backdropProgram, aoProgram, vao;
        private int width, height, samples;
        private int aoKernelSize, blurKernelSize;
        private const int MaxKernelSize = 32;
        private bool active, composeDiorama, finalDepthResolved;
        private int outputReadFramebuffer, outputDrawFramebuffer;
        private readonly int[] outputViewport = new int[4];
        private SceneDepth depthResource;
        internal sealed record SceneDepth(int Texture) : ISceneDepthTexture;

        public bool Active => active;
        public ISceneDepthSource DepthSource => composeDiorama ? this : null;
        private static readonly bool DebugOcclusion = Environment.GetEnvironmentVariable("FORES_DEBUG_AO") == "1";

        internal static bool Enabled(IPostProcessSettings settings) => settings.Enhanced && settings.Diorama;

        /// <summary>Redirects drawing into the offscreen target. Returns false when the effect is off.</summary>
        public bool Begin(IPostProcessSettings settings, int framebufferWidth, int framebufferHeight, bool multisampleScene)
        {
            ObjectDisposedException.ThrowIf(disposed, this); owner.Check();
            if (active) throw new InvalidOperationException("The previous scene pass is still active.");
            composeDiorama = Enabled(settings);
            if ((!composeDiorama && !multisampleScene) || framebufferWidth <= 0 || framebufferHeight <= 0) return false;
            GL.GetInteger(GetPName.ReadFramebufferBinding, out outputReadFramebuffer);
            GL.GetInteger(GetPName.DrawFramebufferBinding, out outputDrawFramebuffer);
            GL.GetInteger(GetPName.Viewport, outputViewport);
            try
            {
                if (composeDiorama && gradeProgram == 0)
                {
                    try { CreatePrograms(); }
                    catch { DeletePrograms(); throw; }
                }
                try { EnsureTargets(framebufferWidth, framebufferHeight, Math.Max(1, settings.SceneSamples)); }
                catch { DeleteTargets(); throw; }
                GL.BindFramebuffer(FramebufferTarget.Framebuffer, msaaFramebuffer);
                GL.Viewport(0, 0, width, height);
            }
            catch { RestoreOutput(); throw; }
            finalDepthResolved = false;
            active = true;
            return true;
        }

        void ISceneDepthSource.Invalidate() => finalDepthResolved = false;

        // Called by a depth-reading effect. The pipeline invalidates the resolve before a depth writer.
        // A different viewport or framebuffer uses the effect's own depth target.
        ISceneDepthTexture ISceneDepthSource.Resolve(int x, int y, int viewportWidth, int viewportHeight)
        {
            owner.Check();
            if (!active || x != 0 || y != 0 || viewportWidth != width || viewportHeight != height) return null;
            GL.GetInteger(GetPName.DrawFramebufferBinding, out int draw);
            if (draw != msaaFramebuffer) return null;
            if (finalDepthResolved) return depthResource;
            GL.GetInteger(GetPName.ReadFramebufferBinding, out int read);
            try {
                GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, draw);
                GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, resolveFramebuffer);
                GL.BlitFramebuffer(0, 0, width, height, 0, 0, width, height,
                    ClearBufferMask.DepthBufferBit, BlitFramebufferFilter.Nearest);
                finalDepthResolved = true;
                return depthResource;
            } finally {
                GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, read);
                GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, draw);
            }
        }

        /// <summary>Soft radial studio backdrop, drawn right after the clear and before the world.</summary>
        public void DrawBackdrop(IPostProcessSettings settings, Vector3 clearColor)
        {
            ObjectDisposedException.ThrowIf(disposed, this); owner.Check();
            if (!active || !composeDiorama || !settings.StudioBackdrop) return;
            using var state = new OpenGlRenderStateScope().Disable(RenderCapability.DepthTest).Disable(RenderCapability.Blend).DepthWrite(false);
            GL.UseProgram(backdropProgram);
            GL.Uniform3(GlProgram.Uniform(backdropProgram, "base_color"), clearColor);
            GL.Uniform2(GlProgram.Uniform(backdropProgram, "aspect"), new Vector2(width / (float)Math.Max(1, height), 1));
            DrawFullScreen();
        }

        /// <summary>Resolves the offscreen frame and composites it into the caller's target.</summary>
        public void End(IPostProcessSettings settings, float pixelsPerWorldUnit, float dpiScale, float time)
        {
            ObjectDisposedException.ThrowIf(disposed, this); owner.Check();
            if (!active) return;
            try {
                if (composeDiorama) Composite(settings, pixelsPerWorldUnit, dpiScale, time);
                else {
                    GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, msaaFramebuffer);
                    GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, outputDrawFramebuffer);
                    GL.BlitFramebuffer(0, 0, width, height, 0, 0, width, height,
                        ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Nearest);
                }
            }
            finally { Abort(); }
        }

        public void Abort()
        {
            if (!active) return;
            owner.Check();
            active = false;
            RestoreOutput();
        }

        private void RestoreOutput()
        {
            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, outputReadFramebuffer);
            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, outputDrawFramebuffer);
            GL.Viewport(outputViewport[0], outputViewport[1], outputViewport[2], outputViewport[3]);
        }

        private void Composite(IPostProcessSettings settings, float pixelsPerWorldUnit, float dpiScale, float time)
        {
            // The passes below use units 0 and 1; what the scene left there (unit 1: the shadow map that model and surface
            // shaders sample) is put back afterwards. Leaving them empty made the next frame sample texture 0 as a shadow map,
            // which is undefined behaviour (the driver's debug output reports it).
            GL.GetInteger(GetPName.ActiveTexture, out int activeUnit);
            GL.ActiveTexture(TextureUnit.Texture0); GL.GetInteger(GetPName.TextureBinding2D, out int unit0);
            GL.ActiveTexture(TextureUnit.Texture1); GL.GetInteger(GetPName.TextureBinding2D, out int unit1);

            // Multisample resolve: colour and depth go to plain textures the shaders can read.
            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, msaaFramebuffer);
            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, resolveFramebuffer);
            GL.BlitFramebuffer(0, 0, width, height, 0, 0, width, height,
                ClearBufferMask.ColorBufferBit | (finalDepthResolved ? 0 : ClearBufferMask.DepthBufferBit), BlitFramebufferFilter.Nearest);

            using var state = new OpenGlRenderStateScope().Disable(RenderCapability.DepthTest).Disable(RenderCapability.Blend)
                .Disable(RenderCapability.CullFace).DepthWrite(false);
            GL.Viewport(0, 0, width, height);

            // World units per framebuffer texel of the orthographic view, and the camera's depth span.
            float worldPerTexel = 1f / Math.Max(1e-3f, pixelsPerWorldUnit * dpiScale);
            const float DepthRange = 2000f;
            int samples = settings.AmbientOcclusion ? settings.OcclusionPairs * 2 : 0;

            // Retain full-resolution SSAO and its guide depth together for the bilateral gather.
            if (samples > 0)
            {
                GL.BindFramebuffer(FramebufferTarget.Framebuffer, aoFramebuffer);
                GL.UseProgram(aoProgram);
                BindTexture(TextureUnit.Texture0, depthTexture);
                GL.Uniform1(GlProgram.Uniform(aoProgram, "depth"), 0);
                GL.Uniform2(GlProgram.Uniform(aoProgram, "size"), new Vector2(width, height));
                GL.Uniform1(GlProgram.Uniform(aoProgram, "world_per_texel"), worldPerTexel);
                GL.Uniform1(GlProgram.Uniform(aoProgram, "depth_range"), DepthRange);
                // About two metres of world: crevices between trunks, under machines and stacks, along banks.
                GL.Uniform1(GlProgram.Uniform(aoProgram, "radius"), Math.Max(0.6f, 0.75f + 6f * worldPerTexel));
                GL.Uniform1(GlProgram.Uniform(aoProgram, "samples"), samples);
                UpdateSpiral(aoProgram, samples, ref aoKernelSize, hemisphere: true);
                DrawFullScreen();
            }

            // Pass 2 – occlusion applied and colour grade, into an intermediate texture.
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, gradeFramebuffer);
            GL.UseProgram(gradeProgram);
            BindTexture(TextureUnit.Texture0, sceneTexture);
            BindTexture(TextureUnit.Texture1, aoTexture);
            GL.Uniform1(GlProgram.Uniform(gradeProgram, "has_ao"), samples > 0 ? 1 : 0);
            GL.Uniform1(GlProgram.Uniform(gradeProgram, "edge"), 1f / Math.Max(0.05f, 3f * worldPerTexel));
            GL.Uniform1(GlProgram.Uniform(gradeProgram, "scene"), 0);
            GL.Uniform1(GlProgram.Uniform(gradeProgram, "ao"), 1);
            GL.Uniform1(GlProgram.Uniform(gradeProgram, "occlusion_strength"), samples > 0 ? settings.AmbientOcclusionStrength : 0f);
            GL.Uniform1(GlProgram.Uniform(gradeProgram, "grade"), settings.ColorGrading ? 1f : 0f);
            // Diagnostics: FORES_DEBUG_AO=1 shows the occlusion buffer alone.
            GL.Uniform1(GlProgram.Uniform(gradeProgram, "debug_ao"), DebugOcclusion ? 1f : 0f);
            DrawFullScreen();

            // Pass 3 – tilt-shift, vignette and dither, onto the window.
            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, outputDrawFramebuffer);
            GL.Viewport(outputViewport[0], outputViewport[1], width, height);
            GL.UseProgram(finishProgram);
            BindTexture(TextureUnit.Texture0, gradeTexture);
            BindTexture(TextureUnit.Texture1, depthTexture);
            GL.Uniform1(GlProgram.Uniform(finishProgram, "graded"), 0);
            GL.Uniform1(GlProgram.Uniform(finishProgram, "depth"), 1);
            GL.Uniform1(GlProgram.Uniform(finishProgram, "depth_range"), DepthRange);
            // In focus: most of the play area; only the far background and the nearest foreground soften.
            GL.Uniform2(GlProgram.Uniform(finishProgram, "focus_uv"), settings.FocusUv);
            GL.Uniform1(GlProgram.Uniform(finishProgram, "focus_range"), Math.Max(2f, height * worldPerTexel * 0.5f));
            GL.Uniform2(GlProgram.Uniform(finishProgram, "texel"), new Vector2(1f / width, 1f / height));
            GL.Uniform2(GlProgram.Uniform(finishProgram, "aspect"), new Vector2(width / (float)Math.Max(1, height), 1));
            // The miniature illusion is strongest from afar; close-ups soften less but keep a visible tilt.
            float distance = Math.Clamp(1.35f - pixelsPerWorldUnit / 45f, 0.6f, 1f);
            float blur = settings.TiltShift ? settings.TiltShiftStrength * distance * 21f * dpiScale : 0f;
            GL.Uniform1(GlProgram.Uniform(finishProgram, "blur_radius"), blur);
            GL.Uniform1(GlProgram.Uniform(finishProgram, "blur_taps"), settings.TiltShiftTaps);
            UpdateSpiral(finishProgram, settings.TiltShiftTaps, ref blurKernelSize, hemisphere: false);
            GL.Uniform1(GlProgram.Uniform(finishProgram, "vignette"), settings.Vignette ? 1f : 0f);
            GL.Uniform1(GlProgram.Uniform(finishProgram, "time"), time % 64f);
            DrawFullScreen();

            GL.ActiveTexture(TextureUnit.Texture1); GL.BindTexture(TextureTarget.Texture2D, unit1);
            GL.ActiveTexture(TextureUnit.Texture0); GL.BindTexture(TextureTarget.Texture2D, unit0);
            GL.ActiveTexture((TextureUnit)activeUnit);
        }

        private static void UpdateSpiral(int program, int count, ref int current, bool hemisphere)
        {
            if (current == count) return;
            current = count;
            if (count <= 0 || count > MaxKernelSize) return;
            var kernel = new float[count * 3];
            for (int i = 0; i < count; i++) {
                float f = (i + .5f) / count, radial = MathF.Sqrt(f);
                float scale = hemisphere ? .3f + .7f * f * f : 1f;
                var (sin, cos) = MathF.SinCos(i * 2.39996323f);
                kernel[3 * i] = cos * radial * scale;
                kernel[3 * i + 1] = sin * radial * scale;
                kernel[3 * i + 2] = hemisphere ? MathF.Sqrt(1 - f) * scale : radial;
            }
            GL.Uniform3(GlProgram.Uniform(program, "spiral[0]"), count, kernel);
        }

        private static void BindTexture(TextureUnit unit, int texture)
        {
            GL.ActiveTexture(unit);
            GL.BindTexture(TextureTarget.Texture2D, texture);
        }

        private void DrawFullScreen()
        {
            GL.BindVertexArray(vao);
            GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
            GL.BindVertexArray(0);
            RenderMetrics.RecordDraw(3);
        }

        private void EnsureTargets(int framebufferWidth, int framebufferHeight, int requestedSamples)
        {
            if (framebufferWidth != width || framebufferHeight != height || msaaFramebuffer == 0) {
                DeleteTargets();
                width = framebufferWidth;
                height = framebufferHeight;
                msaaColor = GL.GenRenderbuffer();
                msaaDepth = GL.GenRenderbuffer();
                msaaFramebuffer = GL.GenFramebuffer();
                samples = 0;
            }
            if (samples != requestedSamples) {
                samples = requestedSamples;
                AllocateSceneSamples();
            }
            if (composeDiorama && resolveFramebuffer == 0) CreateCompositionTargets();
        }

        private void AllocateSceneSamples()
        {
            GL.GetInteger(GetPName.MaxSamples, out int maxSamples);
            int count = Math.Clamp(samples, 1, Math.Max(1, maxSamples));

            GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, msaaColor);
            GL.RenderbufferStorageMultisample(RenderbufferTarget.Renderbuffer, count, RenderbufferStorage.Rgba8, width, height);
            GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, msaaDepth);
            GL.RenderbufferStorageMultisample(RenderbufferTarget.Renderbuffer, count, RenderbufferStorage.DepthComponent24, width, height);
            GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, 0);
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, msaaFramebuffer);
            GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, RenderbufferTarget.Renderbuffer, msaaColor);
            GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, msaaDepth);
            Check("Diorama multisample");
        }

        private void CreateCompositionTargets()
        {
            sceneTexture = CreateTexture(PixelInternalFormat.Rgba8, PixelFormat.Rgba, PixelType.UnsignedByte, TextureMinFilter.Linear);
            depthTexture = CreateTexture(PixelInternalFormat.DepthComponent24, PixelFormat.DepthComponent, PixelType.Float, TextureMinFilter.Nearest);
            depthResource = new SceneDepth(depthTexture);
            resolveFramebuffer = GL.GenFramebuffer();
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, resolveFramebuffer);
            GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, sceneTexture, 0);
            GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, TextureTarget.Texture2D, depthTexture, 0);
            Check("Diorama resolve");

            gradeTexture = CreateTexture(PixelInternalFormat.Rgba8, PixelFormat.Rgba, PixelType.UnsignedByte, TextureMinFilter.Linear);
            gradeFramebuffer = GL.GenFramebuffer();
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, gradeFramebuffer);
            GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, gradeTexture, 0);
            Check("Diorama grade");

            // One texel holds the source D24 depth and the original eight-bit AO value.
            aoTexture = CreateTexture(PixelInternalFormat.R32ui, PixelFormat.RedInteger, PixelType.UnsignedInt, TextureMinFilter.Nearest);
            aoFramebuffer = GL.GenFramebuffer();
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, aoFramebuffer);
            GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, aoTexture, 0);
            Check("Diorama occlusion");
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        }

        private int CreateTexture(PixelInternalFormat internalFormat, PixelFormat format, PixelType type, TextureMinFilter filter,
            int textureWidth = 0, int textureHeight = 0)
        {
            int texture = GL.GenTexture();
            GL.BindTexture(TextureTarget.Texture2D, texture);
            GL.TexImage2D(TextureTarget.Texture2D, 0, internalFormat, textureWidth > 0 ? textureWidth : width,
                textureHeight > 0 ? textureHeight : height, 0, format, type, IntPtr.Zero);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)filter);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)(filter == TextureMinFilter.Linear ? TextureMagFilter.Linear : TextureMagFilter.Nearest));
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            GL.BindTexture(TextureTarget.Texture2D, 0);
            return texture;
        }

        private static void Check(string name)
        {
            FramebufferErrorCode status = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
            if (status != FramebufferErrorCode.FramebufferComplete)
                throw new InvalidOperationException($"{name} framebuffer is incomplete: {status}.");
        }

        private const string FullScreenVertex = @"#version 330 core
out vec2 uv;
void main() {
    vec2 p = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
    uv = p;
    gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
}";

        private void CreatePrograms()
        {
            vao = GL.GenVertexArray();

            backdropProgram = GlProgram.Create(FullScreenVertex, @"#version 330 core
in vec2 uv;
out vec4 output_color;
uniform vec3 base_color;
uniform vec2 aspect;
void main() {
    // Photographic paper sweep: lit from above, falling off toward the corners.
    vec2 p = (uv - vec2(0.5, 0.58)) * aspect;
    float light = 1.0 - smoothstep(0.05, 1.05, length(p));
    float exposure = clamp(dot(base_color, vec3(.30, .59, .11)) * 3.8, .04, 1.0);
    vec3 warm = vec3(.96, .90, .79) * exposure;
    vec3 deep = vec3(.68, .63, .54) * exposure;
    vec3 color = mix(deep, warm, light) + vec3(0.02) * (uv.y - 0.5);
    // The sweep curves into the floor in the lower third: a soft horizon makes the table read as a real surface.
    float horizon = smoothstep(0.18, 0.42, uv.y) * (1.0 - smoothstep(0.42, 0.62, uv.y));
    color *= 1.0 - 0.05 * horizon;
    // Fine, screen-fixed paper grain (static, so it never crawls).
    float grain = fract(sin(dot(floor(gl_FragCoord.xy * 0.5), vec2(12.9898, 78.233))) * 43758.5453);
    color *= 0.985 + 0.03 * grain;
    output_color = vec4(color, 1.0);
}");

            gradeProgram = GlProgram.Create(FullScreenVertex, @"#version 330 core
in vec2 uv;
out vec4 output_color;
uniform sampler2D scene;
uniform usampler2D ao;
uniform int has_ao;
uniform float edge;
float bilateralAo() {
    ivec2 at = ivec2(gl_FragCoord.xy), last = textureSize(ao, 0) - 1;
    // A normalized bilateral filter returns the common AO exactly even across depth edges.
    // Retain the original 25 samples for the weighted path around actual contact shadows.
    uint neighbourhood[25];
    uint sharedBits = 255u, anyValue = 0u;
    for(int y = -2; y <= 2; y++) for(int x = -2; x <= 2; x++) {
        uint sampleValue = texelFetch(ao, clamp(at + ivec2(x,y), ivec2(0), last), 0).r;
        neighbourhood[(y + 2) * 5 + x + 2] = sampleValue;
        sharedBits &= sampleValue;
        anyValue |= sampleValue;
    }
    if (sharedBits == (anyValue & 255u)) return float(sharedBits) / 255.0;
    uint centre = neighbourhood[12] >> 8u;
    float sum = 0.0, weight = 0.0;
    for(int y = -2; y <= 2; y++) for(int x = -2; x <= 2; x++) {
        uint value = neighbourhood[(y + 2) * 5 + x + 2];
        float dz = float(abs(int(value >> 8u) - int(centre))) * (2000.0 / 16777215.0);
        float w = exp(-dz * edge) * (1.0 - 0.12 * float(abs(x) + abs(y)));
        sum += float(value & 255u) * w;
        weight += w;
    }
    return roundEven(sum / weight) / 255.0;
}
uniform float occlusion_strength, grade, debug_ao;
vec3 graded(vec3 c) {
    // Calm miniature look shared by every layer (terrain, water, foliage, models):
    // soft-knee chroma compression tames neon greens and blues without greying the
    // already muted bark, soil and HUD-adjacent tones; vivid greens lean slightly
    // towards olive; a matte toe and gentle S-curve; cool shade, warm light.
    float luma = dot(c, vec3(0.2126, 0.7152, 0.0722));
    vec3 d = c - vec3(luma);
    float chroma = length(d);
    // Only the extreme neon tail is compressed; ordinary greens, ochres and blues keep their full strength.
    float knee = 0.24;
    float kept = chroma <= knee ? chroma * 1.06 : knee * 1.06 + (chroma - knee) * 0.8;
    c = vec3(luma) + d * (chroma > 1e-5 ? kept / chroma : 1.0);
    float green = clamp((c.g - max(c.r, c.b)) * 3.0, 0.0, 1.0);
    c.r += 0.03 * green * luma;
    c.b -= 0.015 * green * luma;
    c = clamp(c, 0.0, 1.0);
    c = mix(c, c * c * (3.0 - 2.0 * c), 0.24);
    c = c * 0.985 + 0.008;
    float l = dot(c, vec3(0.2126, 0.7152, 0.0722));
    c += vec3(-0.010, 0.002, 0.018) * (1.0 - smoothstep(0.0, 0.45, l));
    c += vec3(0.028, 0.016, -0.014) * smoothstep(0.45, 1.0, l);
    return c;
}
void main() {
    vec3 c = texture(scene, uv).rgb;
    // Occlusion darkens the ambient share of the light; keep a little of it even in full contact.
    float o = has_ao != 0 ? bilateralAo() : 1.0;
    c *= mix(1.0, pow(o, 1.6), clamp(occlusion_strength, 0.0, 1.5));
    if(grade > 0.5) c = graded(c);
    if(debug_ao > 0.5) c = vec3(o);
    output_color = vec4(clamp(c, 0.0, 1.0), 1.0);
}");

            aoProgram = GlProgram.Create(FullScreenVertex, @"#version 330 core
in vec2 uv;
out uint packed_ao;
uniform sampler2D depth;
uniform vec2 size;
uniform float world_per_texel, depth_range, radius;
uniform int samples;
uniform vec3 spiral[32];
const float GOLDEN = 2.39996323;
// View-space position: the view is orthographic, so x/y scale with the texel and depth is linear.
vec3 view_position(vec2 p) { return vec3(p * size * world_per_texel, texture(depth, p).r * depth_range); }
float hash(vec2 p) { return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453); }
void main() {
    float d = texture(depth, uv).r;
    uint guide = uint(roundEven(d * 16777215.0)) << 8u;
    if(d >= 0.99999) { packed_ao = guide | 255u; return; }
    vec3 p = view_position(uv);
    // Normal from the depth of the neighbours, taking the smaller step on each axis so silhouettes stay sharp.
    vec2 t = 1.0 / size;
    vec3 l = view_position(uv - vec2(t.x, 0.0)), r = view_position(uv + vec2(t.x, 0.0));
    vec3 b = view_position(uv - vec2(0.0, t.y)), u = view_position(uv + vec2(0.0, t.y));
    vec3 dx = abs(r.z - p.z) < abs(p.z - l.z) ? r - p : p - l;
    vec3 dy = abs(u.z - p.z) < abs(p.z - b.z) ? u - p : p - b;
    vec3 n = normalize(cross(dx, dy));
    if(n.z > 0.0) n = -n;   // face the camera (depth grows away from it)
    // A 4x4 interleaved rotation pattern: every block of 16 pixels covers all directions, so the blur pass averages it away.
    ivec2 cell = ivec2(gl_FragCoord.xy) & 3;
    const float bayer[16] = float[16](0.0, 8.0, 2.0, 10.0, 12.0, 4.0, 14.0, 6.0, 3.0, 11.0, 1.0, 9.0, 15.0, 7.0, 13.0, 5.0);
    float spin = (bayer[cell.y * 4 + cell.x] + 0.5) / 16.0 * 6.2831;
    vec3 helper = abs(n.x) < 0.9 ? vec3(1.0, 0.0, 0.0) : vec3(0.0, 1.0, 0.0);
    vec3 tx = normalize(cross(helper, n)), ty = cross(n, tx);
    vec3 tangent = tx * cos(spin) + ty * sin(spin);
    vec3 bitangent = ty * cos(spin) - tx * sin(spin);
    float hidden = 0.0;
    for(int i = 0; i < samples; i++) {
        vec3 k;
        if (samples <= 32) k = spiral[i];
        else {
            float fi = (float(i) + 0.5) / float(samples), a = float(i) * GOLDEN;
            k = vec3(vec2(cos(a),sin(a)) * sqrt(fi),sqrt(1.0-fi)) * mix(0.3,1.0,fi*fi);
        }
        vec3 q = p + radius * (tangent * k.x + bitangent * k.y + n * k.z);
        vec2 qp = q.xy / (size * world_per_texel);
        if(qp.x < 0.0 || qp.y < 0.0 || qp.x > 1.0 || qp.y > 1.0) continue;
        float surface = texture(depth, qp).r * depth_range;
        // Occluded when the scene surface there lies in front of the sample point; distant geometry does not count.
        float range = 1.0 - smoothstep(radius * 0.6, radius * 2.0, p.z - surface);
        // Ignore the slight folds of the low-poly ground: only something standing clearly in front occludes.
        hidden += smoothstep(0.15 * radius, 0.35 * radius, q.z - surface) * range;
    }
    packed_ao = guide | uint(roundEven(clamp(1.0 - hidden / float(samples), 0.0, 1.0) * 255.0));
}");

            // All pixels share one focus plane. Sample it at the fullscreen triangle's
            // vertices and pass the identical value across the frame.
            const string focusVertex = @"#version 330 core
out vec2 uv;
flat out float focus;
uniform sampler2D depth;
uniform vec2 focus_uv;
uniform float depth_range;
float linear_depth(vec2 p) { return textureLod(depth, p, 0.0).r * depth_range; }
// The focus plane: the ground at the centre of the view (median of five samples, so a single trunk
// or the backdrop at the centre does not throw it off).
float focus_depth() {
    float s[5];
    s[0] = linear_depth(focus_uv); s[1] = linear_depth(focus_uv + vec2(-.08, 0)); s[2] = linear_depth(focus_uv + vec2(.08, 0));
    s[3] = linear_depth(focus_uv + vec2(0, -.06)); s[4] = linear_depth(focus_uv + vec2(0, .06));
    for(int i = 0; i < 5; i++) for(int j = i + 1; j < 5; j++) if(s[j] < s[i]) { float t = s[i]; s[i] = s[j]; s[j] = t; }
    return s[2];
}
void main() {
    vec2 p = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
    uv = p;
    focus = focus_depth();
    gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
}";
            finishProgram = GlProgram.Create(focusVertex, @"#version 330 core
in vec2 uv;
out vec4 output_color;
flat in float focus;
uniform sampler2D graded, depth;
uniform vec2 texel, aspect, focus_uv;
uniform float blur_radius, vignette, time, depth_range, focus_range;
uniform int blur_taps;
uniform vec3 spiral[32];
const float GOLDEN = 2.39996323;
float hash(vec2 p) { return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453); }
// Circle of confusion as a share of the full blur. A tilted lens keeps one horizontal band sharp: the
// band around the focus point, where the player works, stays crisp and the blur grows smoothly towards
// the top and bottom of the frame - the classic miniature-photograph look. Far depth (the studio sweep
// and distant terrain) softens too, but never inside the sharp band.
float coc(vec2 p, float focus) {
    float d = texture(depth, p).r;
    float off = abs(p.y - focus_uv.y);
    float band = smoothstep(0.22, 0.56, off);
    float depth_blur = d >= 0.99999 ? 1.0 : smoothstep(1.0, 2.0, abs(d * depth_range - focus) / focus_range);
    return max(band * band * (3.0 - 2.0 * band), depth_blur * smoothstep(0.16, 0.34, off));
}
void main() {
    vec3 c = texture(graded, uv).rgb;
    float own = coc(uv, focus);
    float r = blur_radius * own;
    if(r > 0.6) {
        vec3 sum = c;
        float weight = 1.0;
        for(int i = 0; i < blur_taps; i++) {
            // A fixed spiral: a per-pixel random turn is screen-fixed noise that crawls when the camera moves.
            vec3 tap;
            if (blur_taps <= 32) tap = spiral[i];
            else {
                float a = float(i) * GOLDEN;
                float k = sqrt((float(i) + 0.5) / float(blur_taps));
                tap = vec3(vec2(cos(a),sin(a)) * k, k);
            }
            vec2 p = uv + tap.xy * r * texel;
            vec3 s = texture(graded, p).rgb;
            // A tap counts only as far as its own blur reaches: sharp objects do not smear into the blurred background.
            float reach = clamp(coc(p, focus) * 1.4 - tap.z * 0.5, 0.0, 1.0);
            // Bright taps weigh more: out-of-focus highlights bloom like a real lens.
            float w = reach * (1.0 + 1.5 * smoothstep(0.7, 1.0, dot(s, vec3(0.333))));
            sum += s * w;
            weight += w;
        }
        c = sum / weight;
    }
    if(vignette > 0.5) {
        vec2 p = (uv - 0.5) * aspect;
        c *= mix(1.0, 0.72, smoothstep(0.42, 1.05, length(p)));
    }
    // Sub-LSB dither keeps the backdrop gradient and the sky free of banding.
    c += (hash(gl_FragCoord.xy + time) - 0.5) / 255.0;
    output_color = vec4(c, 1.0);
}");
        }

        private void DeleteTargets()
        {
            if (msaaFramebuffer != 0) GL.DeleteFramebuffer(msaaFramebuffer);
            if (resolveFramebuffer != 0) GL.DeleteFramebuffer(resolveFramebuffer);
            if (gradeFramebuffer != 0) GL.DeleteFramebuffer(gradeFramebuffer);
            if (aoFramebuffer != 0) GL.DeleteFramebuffer(aoFramebuffer);
            if (aoTexture != 0) GL.DeleteTexture(aoTexture);
            aoFramebuffer = aoTexture = 0;
            if (msaaColor != 0) GL.DeleteRenderbuffer(msaaColor);
            if (msaaDepth != 0) GL.DeleteRenderbuffer(msaaDepth);
            if (sceneTexture != 0) GL.DeleteTexture(sceneTexture);
            if (depthTexture != 0) GL.DeleteTexture(depthTexture);
            if (gradeTexture != 0) GL.DeleteTexture(gradeTexture);
            msaaFramebuffer = resolveFramebuffer = gradeFramebuffer = msaaColor = msaaDepth = 0;
            sceneTexture = depthTexture = gradeTexture = 0;
            depthResource = null;
            width = height = 0;
        }

        public void Dispose()
        {
            if (disposed) return;
            owner.CheckIfBound();
            Abort();
            DeleteTargets();
            DeletePrograms();
            disposed = true;
        }

        private void DeletePrograms()
        {
            if (gradeProgram != 0) GlProgram.Delete(gradeProgram);
            if (finishProgram != 0) GlProgram.Delete(finishProgram);
            if (backdropProgram != 0) GlProgram.Delete(backdropProgram);
            if (aoProgram != 0) GlProgram.Delete(aoProgram);
            aoProgram = 0;
            if (vao != 0) GL.DeleteVertexArray(vao);
            gradeProgram = finishProgram = backdropProgram = vao = 0;
        }
    }
}
