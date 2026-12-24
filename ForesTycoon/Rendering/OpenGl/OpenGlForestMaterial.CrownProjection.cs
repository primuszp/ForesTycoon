using System;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace ForesTycoon.OpenGl;

internal sealed partial class OpenGlForestMaterial
{
    // An overhead tree-ID image retains concavities and separates even touching canopies.
    // Projecting it onto the land mesh follows the same slopes and diagonals as the terrain.
    private const int MaskSize = 1536;
    private int maskFramebuffer, treeIds, smoothedIds, mapTexture, maskDepth;
    private int maskProgram, smoothProgram, resolveProgram, mapProgram, stemProgram, stemVao, stemBuffer;
    private readonly int[] savedViewport = new int[4];
    private int resolveVao;
    private static readonly uint[] EmptyMask = new uint[4];

    public unsafe void ProjectCrowns(Vector2 min, Vector2 max, float heightRange, float pixelsPerWorldUnit,
        ReadOnlySpan<Vector3> stems, Action drawCrowns, Action drawGround, CrownProjectionMode mode)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        owner.Check();
        GL.GetInteger(GetPName.Viewport, savedViewport);
        GL.GetInteger(GetPName.DrawFramebufferBinding, out int framebuffer);
        GL.GetInteger(GetPName.CurrentProgram, out int previousProgram);
        GL.GetInteger(GetPName.ActiveTexture, out int activeTexture);
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.GetInteger(GetPName.TextureBinding2D, out int previousTexture);
        GL.GetInteger(GetPName.ArrayBufferBinding, out int arrayBuffer);
        GL.GetInteger(GetPName.VertexArrayBinding, out int vao);
        GL.GetInteger(GetPName.RenderbufferBinding, out int renderbuffer);
        bool programPointSize = GL.IsEnabled(EnableCap.ProgramPointSize);
        using var state = RenderDevice.CreateStateScope();
        try {
            if (maskFramebuffer == 0) PrepareCrownProjection();
            var extent = max - min;
            float texel = Math.Max(extent.X, extent.Y) / (MaskSize - 4);
            float side = texel * MaskSize;
            var origin = (min + max - new Vector2(side)) * .5f;
            var mapping = new Vector3(origin.X, origin.Y, 1 / side);
            // Use a physical scale close up and cap the filter's reach on screen.
            float smoothRadius = Math.Min(.65f * TreeScale.MetresToWorld, 9f / pixelsPerWorldUnit);

            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, maskFramebuffer);
            AttachColour(treeIds);
            GL.Viewport(0, 0, MaskSize, MaskSize);
            state.Disable(RenderCapability.Blend).Disable(RenderCapability.CullFace)
                .Disable(RenderCapability.PolygonOffsetFill).Enable(RenderCapability.DepthTest).DepthWrite(true);
            GL.ClearBuffer(ClearBuffer.Color, 0, EmptyMask);
            GL.Clear(ClearBufferMask.DepthBufferBit);
            GL.UseProgram(maskProgram);
            GL.Uniform3(GlProgram.Uniform(maskProgram, "mapping"), mapping);
            GL.Uniform1(GlProgram.Uniform(maskProgram, "height_range"), heightRange);
            GL.Uniform1(GlProgram.Uniform(maskProgram, "core_radius"), smoothRadius * .7f);
            drawCrowns();

            state.Disable(RenderCapability.DepthTest).DepthWrite(false);
            GL.ActiveTexture(TextureUnit.Texture0);
            GL.BindVertexArray(resolveVao);
            AttachColour(smoothedIds);
            GL.BindTexture(TextureTarget.Texture2D, treeIds);
            GL.UseProgram(smoothProgram);
            GL.Uniform1(GlProgram.Uniform(smoothProgram, "radius"), Math.Clamp(smoothRadius / texel, 1f, 16f));
            GL.DrawArrays(PrimitiveType.Triangles, 0, 3);

            AttachColour(mapTexture);
            GL.BindTexture(TextureTarget.Texture2D, smoothedIds);
            GL.UseProgram(resolveProgram);
            GL.Uniform1(GlProgram.Uniform(resolveProgram, "stroke"), Math.Clamp(1.3f / (pixelsPerWorldUnit * texel), 1.2f, 8f));
            GL.Uniform1(GlProgram.Uniform(resolveProgram, "show_trees"), mode == CrownProjectionMode.ShadedGround ? 0 : 1);
            GL.DrawArrays(PrimitiveType.Triangles, 0, 3);

            // Draw stem cross-sections over the finished map so filtering never alters their diameter or rim.
            if (!stems.IsEmpty) {
                state.AlphaBlend();
                GL.Enable(EnableCap.ProgramPointSize);
                GL.UseProgram(stemProgram);
                GL.Uniform3(GlProgram.Uniform(stemProgram, "mapping"), mapping);
                GL.Uniform1(GlProgram.Uniform(stemProgram, "texels_per_unit"), 1 / texel);
                GL.Uniform1(GlProgram.Uniform(stemProgram, "pixel_world"), 1 / Math.Max(.1f, pixelsPerWorldUnit));
                GL.BindVertexArray(stemVao);
                GL.BindBuffer(BufferTarget.ArrayBuffer, stemBuffer);
                fixed (Vector3* source = stems)
                    GL.BufferData(BufferTarget.ArrayBuffer, stems.Length * Vector3.SizeInBytes, (IntPtr)source, BufferUsageHint.StreamDraw);
                GL.DrawArrays(PrimitiveType.Points, 0, stems.Length);
            }

            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, framebuffer);
            GL.Viewport(savedViewport[0], savedViewport[1], savedViewport[2], savedViewport[3]);
            state.Enable(RenderCapability.DepthTest).AlphaBlend().DepthWrite(false).PolygonOffset(-1, -2);
            GL.UseProgram(mapProgram);
            OpenGlForestUniforms.Neutral(mapProgram);
            var camera = RenderDevice.ViewProjection;
            GL.UniformMatrix4(GlProgram.Uniform(mapProgram, "camera"), false, ref camera);
            GL.Uniform3(GlProgram.Uniform(mapProgram, "mapping"), mapping);
            GL.ActiveTexture(TextureUnit.Texture0);
            GL.BindTexture(TextureTarget.Texture2D, mapTexture);
            int canopy = GlProgram.Uniform(mapProgram, "on_canopy");
            GL.Uniform1(canopy, 0);
            drawGround();
            // Ground XY lines coincide with the visible canopy silhouette only when looking straight down.
            if (mode == CrownProjectionMode.OverheadContours) {
                state.Cull(RenderCullFace.Back);
                GL.Uniform1(canopy, 1);
                drawCrowns();
            }
        }
        finally {
            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, framebuffer);
            GL.Viewport(savedViewport[0], savedViewport[1], savedViewport[2], savedViewport[3]);
            GL.UseProgram(previousProgram);
            GL.BindVertexArray(vao);
            GL.BindBuffer(BufferTarget.ArrayBuffer, arrayBuffer);
            GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, renderbuffer);
            if (!programPointSize) GL.Disable(EnableCap.ProgramPointSize);
            GL.ActiveTexture(TextureUnit.Texture0);
            GL.BindTexture(TextureTarget.Texture2D, previousTexture);
            GL.ActiveTexture((TextureUnit)activeTexture);
        }
    }

    private static void AttachColour(int texture) =>
        GL.FramebufferTexture2D(FramebufferTarget.DrawFramebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, texture, 0);

    private static int MapTexture(PixelInternalFormat format, PixelFormat channels, PixelType type, bool filtered)
    {
        int texture = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, texture);
        GL.TexImage2D(TextureTarget.Texture2D, 0, format, MaskSize, MaskSize, 0, channels, type, IntPtr.Zero);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)(filtered ? TextureMinFilter.Linear : TextureMinFilter.Nearest));
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)(filtered ? TextureMagFilter.Linear : TextureMagFilter.Nearest));
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        return texture;
    }

    private void PrepareCrownProjection()
    {
        try {
            maskProgram = GlProgram.Create(MaskVertex, MaskFragment);
            stemProgram = GlProgram.Create(StemVertex, StemFragment);
            mapProgram = GlProgram.Create(MapVertex, MapFragment);
            smoothProgram = GlProgram.Create(ResolveVertex, SmoothFragment);
            resolveProgram = GlProgram.Create(ResolveVertex, ResolveFragment);
            treeIds = MapTexture(PixelInternalFormat.R32ui, PixelFormat.RedInteger, PixelType.UnsignedInt, false);
            smoothedIds = MapTexture(PixelInternalFormat.R32ui, PixelFormat.RedInteger, PixelType.UnsignedInt, false);
            mapTexture = MapTexture(PixelInternalFormat.Rgba8, PixelFormat.Rgba, PixelType.UnsignedByte, true);
            maskDepth = GL.GenRenderbuffer();
            GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, maskDepth);
            GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, RenderbufferStorage.DepthComponent24, MaskSize, MaskSize);
            maskFramebuffer = GL.GenFramebuffer();
            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, maskFramebuffer);
            AttachColour(treeIds);
            GL.FramebufferRenderbuffer(FramebufferTarget.DrawFramebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, maskDepth);
            if (GL.CheckFramebufferStatus(FramebufferTarget.DrawFramebuffer) != FramebufferErrorCode.FramebufferComplete)
                throw new InvalidOperationException("Incomplete crown projection framebuffer.");
            resolveVao = GL.GenVertexArray();
            stemVao = GL.GenVertexArray();
            stemBuffer = GL.GenBuffer();
            GL.BindVertexArray(stemVao);
            GL.BindBuffer(BufferTarget.ArrayBuffer, stemBuffer);
            GL.EnableVertexAttribArray(0);
            GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, Vector3.SizeInBytes, 0);
        }
        catch { DisposeCrownProjection(); throw; }
    }

    private void DisposeCrownProjection()
    {
        if (maskProgram != 0) GlProgram.Delete(maskProgram);
        if (stemProgram != 0) GlProgram.Delete(stemProgram);
        if (mapProgram != 0) GlProgram.Delete(mapProgram);
        if (resolveProgram != 0) GlProgram.Delete(resolveProgram);
        if (smoothProgram != 0) GlProgram.Delete(smoothProgram);
        if (stemVao != 0) GL.DeleteVertexArray(stemVao);
        if (resolveVao != 0) GL.DeleteVertexArray(resolveVao);
        if (stemBuffer != 0) GL.DeleteBuffer(stemBuffer);
        if (maskFramebuffer != 0) GL.DeleteFramebuffer(maskFramebuffer);
        if (maskDepth != 0) GL.DeleteRenderbuffer(maskDepth);
        if (treeIds != 0) GL.DeleteTexture(treeIds);
        if (smoothedIds != 0) GL.DeleteTexture(smoothedIds);
        if (mapTexture != 0) GL.DeleteTexture(mapTexture);
        resolveVao = stemVao = stemBuffer = maskFramebuffer = maskDepth = treeIds = smoothedIds = mapTexture = 0;
        maskProgram = smoothProgram = stemProgram = mapProgram = resolveProgram = 0;
    }

    private const string MaskVertex = @"#version 330 core
layout(location=0) in vec3 position;
uniform vec3 mapping;
uniform float height_range;
flat out uint label;
out float tone;
out vec2 from_stem;
layout(location=1) in vec4 vertex_color;
layout(location=2) in vec3 normal;
" + OpenGlForestGrowthShader.Shader + @"
void main() {
    vec3 point = forestPoint(position);
    vec2 root = forest_coverage != 0 ? coverage_root_radius.xy : forest_origin.xy;
    uvec2 bits = floatBitsToUint(root);
    uint hash = bits.x * 0x9e3779b1u ^ bits.y * 0x85ebca77u;
    hash ^= hash >> 16u;
    hash *= 0x7feb352du;
    hash ^= hash >> 15u;
    label = (hash & 0x00fffffeu) | 4u;
    from_stem = point.xy - root;
    vec3 pigment = forest_coverage == 0 ? vertex_color.rgb : coverage_crown.rgb;
    tone = dot(pigment,vec3(.23,.67,.10)) * (.65 + .35 * max(0.0,dot(forestNormal(normal),vec3(-.36,.48,.8))));
    gl_Position = vec4((point.xy - mapping.xy) * mapping.z * 2 - 1, -point.z / height_range, 1);
}";
    private const string MaskFragment = @"#version 330 core
flat in uint label;
in float tone;
in vec2 from_stem;
uniform float core_radius;
out uint id;
void main() {
    uint core = dot(from_stem,from_stem) <= core_radius*core_radius ? 1u : 0u;
    id = label | core | (uint(clamp(tone * 255.0,0.0,255.0)) << 24u);
}";

    private const string StemVertex = @"#version 330 core
layout(location=0) in vec3 stem;
uniform vec3 mapping;
uniform float texels_per_unit, pixel_world;
flat out float rimStart, pointRadius;
void main() {
    float radius = max(stem.z, 2.4 * pixel_world) * texels_per_unit;
    float halfRim = max(.95 * pixel_world * texels_per_unit, .85);
    rimStart = max(.65, radius - halfRim);
    pointRadius = rimStart + 2 * halfRim;
    gl_PointSize = 2 * (pointRadius + .5);
    gl_Position = vec4((stem.xy - mapping.xy) * mapping.z * 2 - 1, 0, 1);
}";
    private const string StemFragment = @"#version 330 core
flat in float rimStart, pointRadius;
out vec4 color;
void main() {
    float r = length(2 * gl_PointCoord - 1) * (pointRadius + .5);
    vec3 wood = vec3(.96,.77,.47), bark = vec3(.16,.105,.065);
    color = vec4(mix(wood, bark, smoothstep(rimStart-.5,rimStart+.5,r)),
                 1.0 - smoothstep(pointRadius-.5,pointRadius+.5,r));
}";

    private const string MapVertex = @"#version 330 core
layout(location=0) in vec3 position;
layout(location=1) in vec4 vertex_color;
uniform mat4 camera;
uniform vec3 mapping;
uniform int on_canopy;
out vec2 uv;
out vec3 world;
" + OpenGlForestGrowthShader.Shader + @"
void main() {
    vec3 point = position;
    forest_foliage = 1;
    if (on_canopy != 0) {
        point = forestPoint(position);
        forest_foliage = forestSeason(forest_coverage != 0 ? coverage_crown : vertex_color).x;
    }
    uv = (point.xy - mapping.xy) * mapping.z;
    world = point;
    gl_Position = camera * vec4(point, 1);
}";
    private const string MapFragment = @"#version 330 core
uniform sampler2D map_ink;
uniform int on_canopy;
in vec2 uv;
in vec3 world;
out vec4 color;
" + OpenGlForestGrowthShader.FragmentShader + @"
void main() {
    float up = normalize(cross(dFdx(world),dFdy(world))).z;
    forestLeafMask();
    if (any(lessThan(uv, vec2(0))) || any(greaterThan(uv, vec2(1)))) discard;
    color = texture(map_ink, uv);
    if (on_canopy != 0) color.a *= smoothstep(.05,.42,up);
}";
    private const string ResolveVertex = @"#version 330 core
void main() {
    vec2 p = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
    gl_Position = vec4(2*p-1,0,1);
}";
    private const string SmoothFragment = @"#version 330 core
uniform usampler2D labels;
uniform float radius;
out uint result;
const uint idMask = 0x00fffffeu;
void main() {
    ivec2 p = ivec2(gl_FragCoord.xy), hi = textureSize(labels,0)-1;
    uint centre = texelFetch(labels,p,0).r;
    uint id = centre & idMask;
    result = centre & ~1u;
    // Even a seedling keeps its own crown at the stem.
    if ((centre & 1u) != 0u) return;

    // Find a competing label on the perimeter. Uniform interiors finish here.
    uint candidate = centre;
    int balance = 0;
    for (int y=-1; y<=1; ++y) for (int x=-1; x<=1; ++x) {
        if (x==0 && y==0) continue;
        ivec2 offset = ivec2(round(normalize(vec2(x,y)) * radius));
        uint sampleValue = texelFetch(labels,clamp(p+offset,ivec2(0),hi),0).r;
        if ((sampleValue & idMask) == id) continue;
        if (balance == 0) candidate = sampleValue;
        balance += (sampleValue & idMask) == (candidate & idMask) ? 1 : -1;
    }
    if ((candidate & idMask) == id) return;

    // Only a strict local majority can move a boundary. Shading never counts as another crown.
    int votes = 0, samples = 0;
    for (int y=-3; y<=3; ++y) for (int x=-3; x<=3; ++x) {
        if (x*x+y*y > 10) continue;
        ivec2 offset = ivec2(round(vec2(x,y) * (radius/3.2)));
        uint sampleValue = texelFetch(labels,clamp(p+offset,ivec2(0),hi),0).r;
        if ((sampleValue & idMask) == (candidate & idMask)) ++votes;
        ++samples;
    }
    if (votes * 2 > samples) result = candidate & ~1u;
}";
    private const string ResolveFragment = @"#version 330 core
uniform usampler2D labels;
uniform float stroke;
uniform int show_trees;
out vec4 color;
void main() {
    ivec2 p = ivec2(gl_FragCoord.xy), hi = textureSize(labels,0)-1;
    uint sampleValue = texelFetch(labels,p,0).r;
    uint id = sampleValue & 0x00ffffffu;
    const vec2 dirs[8] = vec2[8](vec2(1,0),vec2(.707,.707),vec2(0,1),vec2(-.707,.707),
        vec2(-1,0),vec2(-.707,-.707),vec2(0,-1),vec2(.707,-.707));
    float inner = 0, outer = 0;
    for (int i=0; i<8; ++i) {
        ivec2 a = clamp(p+ivec2(round(dirs[i]*stroke)),ivec2(0),hi);
        ivec2 b = clamp(p+ivec2(round(dirs[i]*(stroke+1.0))),ivec2(0),hi);
        uint s = texelFetch(labels,a,0).r & 0x00ffffffu;
        uint t = texelFetch(labels,b,0).r & 0x00ffffffu;
        inner += s != id ? .4 : 0.0;
        outer += t != id ? .4 : 0.0;
    }
    float shade = smoothstep(.10,.49,float(sampleValue >> 24u) / 255.0);
    vec3 pigment = mix(vec3(.08,.24,.16),vec3(.46,.59,.26),shade);
    vec4 wash = vec4(pigment, id == 0u || show_trees != 0 ? 0 : .66);
    color = mix(mix(wash,vec4(.065,.16,.12,.85),min(1,outer)),vec4(.59,.84,.59,.97),min(1,inner));
}";
}
