using System;
using System.Collections.Generic;
using System.Diagnostics;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace ForesTycoon.OpenGl
{
    internal sealed class OpenGlSurfaceVisualRenderer : ISurfaceRenderBackend
    {
        private readonly RenderResourceOwner owner = new();
        private bool disposed, initialized;
        private IEnumerator<int> initialization, environmentUpload;
        private int program, depthProgram, textures, shadowTexture, shadowFramebuffer;
        private readonly Dictionary<SurfaceKind, int> materialPrograms = new();
        private readonly HashSet<int> globalsUploaded = new();
        private readonly Dictionary<int, Matrix4> uploadedCameras = new();
        private int environmentTexture;
        private float[] environmentPixels;
        // The per-tile ground map (pattern, steep pattern, steep blend) and the terrain ground revision it was built from.
        private int groundTexture; private byte[] groundPixels; private ulong groundRevision;
        private ulong environmentRevision = ulong.MaxValue;
        private readonly EnvironmentSystem environment;
        private readonly Terrain environmentTerrain;
        private readonly GraphicsSettings settings;
        private readonly WeatherVisualState weather;
        public SurfaceKind Kind { get; set; }
        public bool ShadowPass { get; private set; }
        public Matrix4 ShadowCamera => lightMatrix;
        public Vector4 Atmosphere => settings.Weather ? new Vector4(weather.Cloud, weather.Storm, weather.Flash, weather.Wetness) : Vector4.Zero;
        /// <summary>Diagnostics: a uniform drought stress (0-1) on the whole ground instead of the environment's; negative is off.</summary>
        public float DroughtOverride { get; set; } = -1;
        public Vector4 WeatherMotion => settings.Weather ? new Vector4(weather.Blizzard, weather.CloudOffset.X, weather.CloudOffset.Y, settings.Clouds ? 1 : 0) : Vector4.Zero;
        public bool ShadowsReady => shadowsReady;
        public bool Active => settings.Enhanced && initialized || ShadowPass;
        private Matrix4 lightMatrix;
        private Vector3 sun;
        private float shadowFloor, shadowFilterMargin;
        public bool ShadowCasterVisible(Vector3 center, float radius) =>
            RenderDevice.Visibility.ShadowCasterVisible(center, radius, sun, shadowFloor, shadowFilterMargin);
        private bool shadowsReady;
        private int shadowSize;

        internal OpenGlSurfaceVisualRenderer(GraphicsSettings settings, WeatherVisualState weather, EnvironmentSystem environment = null, Terrain terrain = null)
        { this.settings = settings; this.weather = weather; this.environment = environment; environmentTerrain = terrain; }

        public IEnumerable<int> PrepareWork()
        {
            ObjectDisposedException.ThrowIf(disposed, this); owner.Check();
            if (!settings.Enhanced) yield break;
            while (!PrepareOneUnit()) yield return 64;
            if (environment != null)
            {
                environmentUpload ??= UploadEnvironmentWork().GetEnumerator();
                while (true) {
                    owner.Check();
                    if (!environmentUpload.MoveNext()) break;
                    GL.ActiveTexture(TextureUnit.Texture0); yield return 64;
                }
                environmentUpload.Dispose(); environmentUpload = null;
            }
            GL.ActiveTexture(TextureUnit.Texture0);
        }

        private bool PrepareOneUnit()
        {
            ObjectDisposedException.ThrowIf(disposed, this); owner.Check();
            if (initialized) return true;
            initialization ??= InitializeWork().GetEnumerator();
            if (initialization.MoveNext()) return false;
            initialization.Dispose(); initialization = null; initialized = true; return true;
        }

        private float waterTime;

        public void BeginFrame(float waterTime)
        {
            ObjectDisposedException.ThrowIf(disposed, this); owner.Check();
            this.waterTime = waterTime;
            float az = MathHelper.DegreesToRadians(settings.SunAzimuth), el = MathHelper.DegreesToRadians(settings.SunElevation);
            sun = new Vector3(MathF.Cos(az) * MathF.Cos(el), MathF.Sin(az) * MathF.Cos(el), MathF.Sin(el));
            shadowsReady = false;
            globalsUploaded.Clear();
            uploadedCameras.Clear();
            if (settings.Enhanced && !PrepareOneUnit()) return;
            if (settings.Enhanced && environment != null)
            {
                environmentUpload ??= UploadEnvironmentWork().GetEnumerator();
                long started = Stopwatch.GetTimestamp(); int units = 0;
                do
                {
                    if (environmentUpload.MoveNext()) continue;
                    environmentUpload.Dispose(); environmentUpload = null; break;
                } while (++units < 16 && Stopwatch.GetElapsedTime(started).TotalMilliseconds < 1);
                GL.ActiveTexture(TextureUnit.Texture0);
            }
            if (settings.Enhanced && initialized) UploadGround();
            if (settings.Enhanced && shadowSize != settings.ShadowResolution)
            {
                shadowSize = settings.ShadowResolution;
                GL.ActiveTexture(TextureUnit.Texture0);
                GL.BindTexture(TextureTarget.Texture2D, shadowTexture);
                GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.DepthComponent24, shadowSize, shadowSize, 0, PixelFormat.DepthComponent, PixelType.Float, IntPtr.Zero);
            }
        }

        public void RenderShadows(Terrain terrain, Action<float> draw)
        {
            ObjectDisposedException.ThrowIf(disposed, this); owner.Check();
            if (!settings.Enhanced || !initialized || !settings.Lighting || !settings.Shadows) return;
            terrain.GetWeatherBounds(out Vector3 min, out Vector3 max);
            Vector3 center = (min + max) * 0.5f;
            float radius = Math.Max(24, (max - min).Length * 0.6f + 12);
            shadowFloor = min.Z - 2;
            shadowFilterMargin = 6 * radius / shadowSize; // two texels per axis, including the diagonal
            lightMatrix = Matrix4.LookAt(center + sun * radius * 2, center, Vector3.UnitZ) *
                Matrix4.CreateOrthographic(radius * 2, radius * 2, 1, radius * 4);
            int[] viewport = new int[4]; GL.GetInteger(GetPName.Viewport, viewport);
            GL.GetInteger(GetPName.DrawFramebufferBinding, out int oldFramebuffer);
            try
            {
                ShadowPass = true;
                GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, shadowFramebuffer);
                GL.Viewport(0, 0, shadowSize, shadowSize);
                using (RenderDevice.CreateStateScope().Enable(RenderCapability.DepthTest).Disable(RenderCapability.Blend).DepthWrite(true).PolygonOffset(2, 4))
                {
                    GL.Clear(ClearBufferMask.DepthBufferBit);
                    draw(shadowSize / (radius * 2));
                }
                shadowsReady = true;
            }
            finally
            {
                ShadowPass = false;
                GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, oldFramebuffer);
                GL.Viewport(viewport[0], viewport[1], viewport[2], viewport[3]);
            }
        }

        public void Use(float outlineWidth = 0)
        {
            ObjectDisposedException.ThrowIf(disposed, this); owner.Check();
            var materialKind = Kind == SurfaceKind.CurvedGround ? SurfaceKind.Ground : Kind;
            int shader = ShadowPass ? depthProgram :
                RenderDevice.LodRange == Vector2.UnitY && materialPrograms.TryGetValue(materialKind, out int material) ? material : program;
            GL.UseProgram(shader);
            OpenGlForestUniforms.Neutral(shader);
            if (shader == program) GL.Uniform2(GlProgram.Uniform(shader, "lod_range"), RenderDevice.LodRange);
            Matrix4 model = RenderDevice.Model;
            Matrix4 camera = ShadowPass ? lightMatrix : RenderDevice.ViewProjection;
            GL.UniformMatrix4(GlProgram.Uniform(shader, "model"), false, ref model);
            if (!uploadedCameras.TryGetValue(shader, out Matrix4 uploadedCamera) || uploadedCamera != camera)
            {
                GL.UniformMatrix4(GlProgram.Uniform(shader, "camera"), false, ref camera);
                uploadedCameras[shader] = camera;
            }
            GL.Uniform1(GlProgram.Uniform(shader, "kind"), (int)materialKind);
            if (ShadowPass) return;
            if (materialKind == SurfaceKind.Ground || shader == program)
                GL.Uniform1(GlProgram.Uniform(shader, "curved_ground"), Kind == SurfaceKind.CurvedGround ? 1 : 0);
            GL.Uniform1(GlProgram.Uniform(shader, "outline_width"), outlineWidth);
            if (globalsUploaded.Add(shader))
            {
                GL.UniformMatrix4(GlProgram.Uniform(shader, "light_matrix"), false, ref lightMatrix);
                GL.Uniform1(GlProgram.Uniform(shader, "textured"), settings.Textures ? 1 : 0);
                GL.Uniform1(GlProgram.Uniform(shader, "lit"), settings.Lighting ? 1 : 0);
                GL.Uniform1(GlProgram.Uniform(shader, "shadowed"), shadowsReady ? 1 : 0);
                GL.Uniform3(GlProgram.Uniform(shader, "sun"), sun);
                var light = Daylight.Current;
                GL.Uniform3(GlProgram.Uniform(shader, "sun_tint"), light.SunTint);
                GL.Uniform3(GlProgram.Uniform(shader, "sky_tint"), light.SkyTint);
                GL.Uniform3(GlProgram.Uniform(shader, "ground_tint"), light.GroundTint);
                GL.Uniform4(GlProgram.Uniform(shader, "climate"), settings.Weather ? new Vector4(weather.Cloud, weather.Wetness, weather.SnowCover, weather.Rain) : Vector4.Zero);
                GL.Uniform1(GlProgram.Uniform(shader, "clouds"), settings.Weather && settings.Clouds ? 1 : 0);
                GL.Uniform1(GlProgram.Uniform(shader, "flash"), settings.Weather ? weather.Flash : 0);
                GL.Uniform1(GlProgram.Uniform(shader, "storm"), settings.Weather ? weather.Storm : 0);
                GL.Uniform1(GlProgram.Uniform(shader, "time"), (float)(weather.Time % 4096));
                if (shader == program) GL.Uniform1(GlProgram.Uniform(shader, "water_time"), waterTime);
                GL.Uniform4(GlProgram.Uniform(shader, "weather_motion"), WeatherMotion);
                GL.Uniform1(GlProgram.Uniform(shader, "materials"), 0);
                GL.Uniform1(GlProgram.Uniform(shader, "environment_map"), 5);
                GL.Uniform1(GlProgram.Uniform(shader, "ground_map"), 6);
                GL.Uniform1(GlProgram.Uniform(shader, "ground_active"), groundTexture != 0 ? 1 : 0);
                GL.Uniform1(GlProgram.Uniform(shader, "drought_override"), DroughtOverride);
                GL.Uniform1(GlProgram.Uniform(shader, "environment_active"), environment != null && environmentRevision != ulong.MaxValue && settings.AutomaticWeather && settings.Weather ? 1 : 0);
                if (environmentTerrain != null)
                {
                    environmentTerrain.GetWeatherBounds(out var min, out var max);
                    GL.Uniform4(GlProgram.Uniform(shader, "environment_bounds"), min.X, min.Y, max.X - min.X, max.Y - min.Y);
                }
                GL.Uniform1(GlProgram.Uniform(shader, "shadow_map"), 1);
            }
            // Keep the inactive sampler complete while the environment is absent or still uploading.
            GL.ActiveTexture(TextureUnit.Texture5);
            GL.BindTexture(TextureTarget.Texture2D, environmentRevision == ulong.MaxValue ? groundTexture : environmentTexture);
            GL.ActiveTexture(TextureUnit.Texture6); GL.BindTexture(TextureTarget.Texture2D, groundTexture);
            GL.ActiveTexture(TextureUnit.Texture0); GL.BindTexture(TextureTarget.Texture2DArray, textures);
            GL.ActiveTexture(TextureUnit.Texture1); GL.BindTexture(TextureTarget.Texture2D, shadowTexture);
            GL.ActiveTexture(TextureUnit.Texture0);
        }

        /// <summary>Sends the terrain's ground map when its ground changed: one small RGBA8 texel per tile.</summary>
        private void UploadGround()
        {
            if (environmentTerrain == null || groundRevision == environmentTerrain.GroundRevision) return;
            int columns = environmentTerrain.Settings.TileColumns, rows = environmentTerrain.Settings.TileRows;
            if (groundPixels?.Length != columns * rows * 4) groundPixels = new byte[columns * rows * 4];
            var region = environmentTerrain.ChangedGround(groundRevision);
            environmentTerrain.FillGroundMap(groundPixels, region);
            GL.ActiveTexture(TextureUnit.Texture6);
            if (groundTexture == 0)
            {
                groundTexture = GL.GenTexture(); GL.BindTexture(TextureTarget.Texture2D, groundTexture);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            }
            GL.BindTexture(TextureTarget.Texture2D, groundTexture);
            if (groundRevision == 0)
                GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, columns, rows, 0, PixelFormat.Rgba, PixelType.UnsignedByte, groundPixels);
            else
                GL.TexSubImage2D(TextureTarget.Texture2D, 0, region.X, region.Y, region.Width, region.Height, PixelFormat.Rgba, PixelType.UnsignedByte, groundPixels);
            environmentTerrain.GroundUploaded();
            GL.ActiveTexture(TextureUnit.Texture0);
            groundRevision = environmentTerrain.GroundRevision;
        }

        private IEnumerable<int> UploadEnvironmentWork()
        {
            if (environmentRevision == environment.Revision) yield break;
            ulong targetRevision = environment.Revision;
            GL.ActiveTexture(TextureUnit.Texture5);
            if (environmentTexture == 0)
            {
                environmentTexture = GL.GenTexture(); GL.BindTexture(TextureTarget.Texture2D, environmentTexture);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            }
            GL.BindTexture(TextureTarget.Texture2D, environmentTexture);
            if (environmentRevision != environment.Revision)
            {
                int columns = environmentTerrain.Settings.TileColumns, rows = environmentTerrain.Settings.TileRows;
                environmentPixels ??= new float[columns * rows * 4];
                for (int id = 0; id < environment.CellCount; id++)
                {
                    if (id % 128 == 0) { GL.ActiveTexture(TextureUnit.Texture0); yield return 1; }
                    var cell = environment.Cell(id); int offset = ((id % rows) * columns + id / rows) * 4;
                    environmentPixels[offset] = (float)Math.Clamp(cell.Surface / 2 + cell.Canopy / 4, 0, 1);
                    environmentPixels[offset + 1] = (float)(cell.Soil / cell.Capacity);
                    environmentPixels[offset + 2] = (float)cell.Drought;
                    environmentPixels[offset + 3] = (float)(environment.SnowWaterAt(id) / 6);
                }
                GL.ActiveTexture(TextureUnit.Texture5); GL.BindTexture(TextureTarget.Texture2D, environmentTexture);
                GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba32f, columns, rows, 0, PixelFormat.Rgba, PixelType.Float, environmentPixels);
                environmentRevision = targetRevision;
            }
            GL.ActiveTexture(TextureUnit.Texture0);
        }

        private IEnumerable<int> InitializeWork()
        {
            string vertex = @"
layout(location=0) in vec3 position;
layout(location=1) in vec4 color;
layout(location=2) in vec3 normal;
uniform mat4 model, camera, light_matrix;
uniform float outline_width;
out vec3 world, smooth_normal;
out vec4 tint, light_position;
flat out vec3 eye;
" + OpenGlForestGrowthShader.Shader + @"
void main() {
#if SURFACE_KIND == 1 || SURFACE_KIND == 2 || SURFACE_KIND == 8
    vec4 p = model * vec4(position, 1);
    smooth_normal = mat3(model) * normal; forest_foliage = 1.0; forest_under = vec3(0); tint = color;
#else
    vec3 n = forestNormal(normal);
    vec4 p = model * vec4(forestPoint(position) + n * outline_width, 1);
    smooth_normal = mat3(transpose(inverse(model))) * n;
    tint = forestTint(color);
#endif
    world = p.xyz; light_position = light_matrix * p; eye = " + OpenGlModelSurface.Eye + @";
    gl_Position = camera * p;
#if SURFACE_KIND == 6
    // Every crown triangle belongs to one individual. Reject a bare crown
    // before rasterization, allowing early depth tests on the remaining crowns.
    if (forest_foliage <= 0.0) gl_Position = vec4(2,2,2,1);
#endif
}";
            string fragment = @"
" + OpenGlForestGrowthShader.FragmentShader + OpenGlForestGrowthShader.LodMaskShader + @"
in vec3 world, smooth_normal;
in vec4 tint, light_position;
flat in vec3 eye;
out vec4 output_color;
uniform sampler2DArray materials;
uniform sampler2DShadow shadow_map;
uniform sampler2D environment_map;
uniform vec4 environment_bounds;
uniform int environment_active;
uniform float drought_override;
uniform sampler2D ground_map;
uniform int ground_active;
#ifdef SURFACE_KIND
const int kind = SURFACE_KIND;
#else
uniform int kind;
#endif
uniform int textured, lit, shadowed;
uniform int curved_ground;
uniform float outline_width, time, flash, storm;
uniform float water_time;
uniform int clouds;
uniform vec3 sun, sun_tint, sky_tint, ground_tint;
uniform vec4 climate;

float shadow(vec3 n) {
    if(shadowed == 0) return 1.0;
    vec3 p = light_position.xyz / light_position.w * 0.5 + 0.5;
    if(p.z <= 0 || p.z >= 1 || any(lessThan(p.xy, vec2(0))) || any(greaterThan(p.xy, vec2(1)))) return 1.0;
    float bias = max(0.00025, 0.0012 * (1 - max(dot(n, sun), 0)));
    // The 3x3 grid of bilinear comparisons covers four texels per axis.
    // Combine adjacent pairs with their original weights and sample four times.
    vec2 size = vec2(textureSize(shadow_map,0));
    vec2 texel = p.xy * size - 0.5, f = fract(texel);
    vec2 left = 2.0 - f, right = 1.0 + f;
    vec2 centre = floor(texel) + 0.5;
    vec2 a = (centre - 1.0 + 1.0 / left) / size;
    vec2 b = (centre + 1.0 + f / right) / size;
    float z = p.z - bias;
    return (left.x * left.y * texture(shadow_map, vec3(a, z))
        + right.x * left.y * texture(shadow_map, vec3(b.x, a.y, z))
        + left.x * right.y * texture(shadow_map, vec3(a.x, b.y, z))
        + right.x * right.y * texture(shadow_map, vec3(b, z))) / 9.0;
}
" + OpenGlNoiseShader.Noise + OpenGlWeatherShading.Functions + OpenGlBarkShader.Pattern + OpenGlModelSurface.Functions + @"
vec3 foliagePattern(int code, vec3 c, vec3 w, vec3 n){
    // Species-specific, mipmapped leaf/needle clusters. Triplanar sampling follows the
    // whole rounded crown without UV seams; geometry keeps its original silhouette.
    vec3 weights = pow(abs(n), vec3(4));
    weights /= max(dot(weights, vec3(1)), 0.0001);
    float scale = (code == 2 || code == 8 || code == 9 || code == 10 || code == 17) ? 0.48 : 0.32;
    float layer = float(6 + clamp(code - 2, 0, 15));
    vec3 p = w * scale;
    float leaves = dot(weights, vec3(texture(materials, vec3(p.yz, layer)).r,
        texture(materials, vec3(p.xz, layer)).r, texture(materials, vec3(p.xy, layer)).r));
    // A second, coarser and rotated sampling breaks the visible repeat of the cluster cells.
    vec3 q = vec3(p.x*0.8 - p.y*0.6, p.x*0.6 + p.y*0.8, p.z) * 0.43 + 0.37;
    float coarse = dot(weights, vec3(texture(materials, vec3(q.yz, layer)).r,
        texture(materials, vec3(q.xz, layer)).r, texture(materials, vec3(q.xy, layer)).r));
    leaves = mix(leaves, coarse, 0.4);
    // Broad light and shade masses, like sunlit and shaded leaf clumps of a real crown.
    float clumps = 0.93 + 0.14 * surfaceNoise2(w.xy * 0.55 + w.z * 0.35);
    float under = 0.82 + 0.20*smoothstep(-0.5, 0.7, n.z);
    return c * under * clumps * mix(0.9, 1.1, clamp((leaves - 0.53) / 0.30, 0.0, 1.0));
}
// The ground's detail from the per-tile ground map: each tile blends its ground and steep patterns, and the four tiles
// around the point blend bilinearly, so patterns fade across tile edges like the vertex colours do. The map holds the
// texture layers themselves (no integer mapping or branching here: macOS compiles such variants very slowly).
float groundTile(ivec2 c, vec2 uv){
    vec4 m = texelFetch(ground_map, clamp(c, ivec2(0), textureSize(ground_map, 0) - 1), 0) * 255.0;
    return mix(texture(materials, vec3(uv, m.r)).r, texture(materials, vec3(uv, m.g)).r, m.b / 255.0);
}
float groundDetail(vec2 uv){
    vec2 t = (world.xy - environment_bounds.xy) / environment_bounds.zw * vec2(textureSize(ground_map, 0)) - 0.5;
    ivec2 i = ivec2(floor(t)); vec2 f = fract(t);
    return mix(mix(groundTile(i, uv), groundTile(i + ivec2(1, 0), uv), f.x),
               mix(groundTile(i + ivec2(0, 1), uv), groundTile(i + ivec2(1, 1), uv), f.x), f.y);
}
void main() {
#ifndef SURFACE_KIND
    forestLodMask();
#endif
#if !defined(SURFACE_KIND) || SURFACE_KIND == 0
    forestLeafMask();
#endif
    forestReveal();

    if(kind == 0) { output_color = tint; return; }
    if(outline_width > 0 && (kind == 4 || kind == 9 || kind == 10)) { output_color = vec4(0.07,0.085,0.09,1); return; }
    if(outline_width > 0) { output_color = vec4(mix(vec3(0.075,0.12,0.045),vec3(0.27,0.32,0.33),climate.z),1); return; }
    vec3 face = cross(dFdx(world),dFdy(world));
    vec3 n = length(face)>0.000001 ? normalize(face) : vec3(0,0,1);
    if(!gl_FrontFacing) n = -n;
    if((kind == 5 || kind == 6 || kind == 4 || kind == 9 || kind == 10 || (kind == 1 && curved_ground != 0)) && length(smooth_normal)>0.1) n = normalize(smooth_normal);
    if(kind == 1 || kind == 3 || kind == 7 || kind == 8 || (kind >= 11 && kind != 16)) { if(n.z<0) n=-n; }
    vec3 base = pow(max(tint.rgb,vec3(0)),vec3(2.2));
    int species_code = (kind == 5 || kind == 6) ? int(tint.a*255.0 + 0.5) - 246 : 0;
    int crown_species = kind == 6 ? int(tint.a*255.0 + 0.5) - 224 : 0;
    if(crown_species < 2 || crown_species > 17) crown_species = 0;
    if(species_code < 1 || species_code > 5 || (kind == 6 && species_code == 1)) species_code = 0;
    float detail = 1;
    float materialPatch = texture(materials, vec3(world.xy/24.0,1)).r;
    if(textured != 0) {
        float layer = kind == 14 ? 23 : kind == 3 ? 5 : (kind == 11 ? 25 : (kind == 5 ? 3 : (kind == 8 || kind == 2 || kind == 12 || kind == 13 ? 1 : 0)));
        vec2 uv = kind == 5 || kind == 2 ? vec2(world.x+world.y,world.z)/4.0 : world.xy/5.0;
        detail = texture(materials,vec3(uv,layer)).r / 0.84;
        if(kind == 1 && ground_active != 0) detail = groundDetail(uv) / 0.84;
        detail *= 0.94 + materialPatch * 0.1;
        if(kind == 6) detail = 0.94 + 0.1 * texture(materials,vec3(world.xy/2.5,0)).r;
        if(kind == 4 || kind == 9 || kind == 16) detail = 1;
        if(kind == 10) detail = 0.88 + 0.16*surfaceNoise2(vec2(world.x+world.y,world.z)*12);
        if(kind == 2) detail *= 0.92 + 0.08*sin(world.z*1.8 + materialPatch*2);
        // Gravel pebbles read at road scale: a finer repeat than the generic ground patterns.
        if(kind == 11) detail = mix(detail, texture(materials,vec3(world.xy/2.2,25)).r / 0.84, 0.6);
        // Skid-trail ruts: churned, streaky mud with darker water-holding pockets.
        if(kind == 12) detail *= 0.80 + 0.26*surfaceNoise2(world.xy*5.0) - 0.12*smoothstep(0.62,0.85,surfaceNoise2(world.xy*1.3));
        // Asphalt ages unevenly: lighter oxidised patches and darker repair seals.
        if(kind == 3) detail *= 0.93 + 0.1*smoothstep(0.3,0.8,surfaceNoise2(world.xy*0.35)) - 0.08*step(0.78,surfaceNoise2(world.xy*0.9+7.0));
        if(crown_species > 0) {
            detail = 1;
            base = foliagePattern(crown_species, base, world, n);
        } else if(species_code > 0) {
            detail = 1;
            base = kind == 5 ? barkPattern(species_code, base, world, n) : foliagePattern(species_code, base, world, n);
        }
    }
    base *= detail;
    // Vehicles move through the world, so only what stands still can carry a pattern laid out in it.
    ModelMaterial material = ModelMaterial(0.0,0.0,0.0);
    bool crafted = textured != 0 && (kind == 4 || kind == 16);
    if(crafted) base = modelDetail(base, world, n, kind == 16 ? 1.0 : 0.0, 1.0, material);
    // Rounded banks: the sward thins and dries on the steeper faces, so a slope reads as a bank, not a shadow band.
    bool rounded = kind == 1 && curved_ground != 0;
    if(rounded) base = mix(base, base*vec3(1.16,1.0,0.74), smoothstep(0.95,0.72,n.z)*(0.35+0.3*materialPatch));
    // The season colours green ground: fresh in spring, straw in autumn, faded in winter (snow covers it later).
    if(kind == 1 || kind == 8) {
        float green = clamp((base.g - max(base.r, base.b)) * 9.0, 0.0, 1.0);
        base *= mix(vec3(1.0), ground_tint, green);
    }

    vec4 local_environment=environment_active!=0?texture(environment_map,(world.xy-environment_bounds.xy)/environment_bounds.zw):vec4(0);
    float wetness=environment_active!=0?local_environment.r:climate.y;
    if(environment_active!=0&&kind==6)base=mix(base,base*vec3(1.22,0.83,0.52),local_environment.b*0.65);
    // Drought browns the sward the way an NDVI anomaly reads: green turns to straw in patches, exposed ground first,
    // while moist soil (green channel) holds its colour longer.
    if((environment_active!=0||drought_override>0.0)&&(kind==1||kind==8)){
        float green=clamp((base.g-max(base.r,base.b))*9.0,0.0,1.0);
        float patchy=0.7+0.6*surfaceNoise2(world.xy*0.09);
        float stress=max(environment_active!=0?local_environment.b:0.0,drought_override);
        float soil=environment_active!=0?local_environment.g:0.3;
        float dry=smoothstep(0.12,0.75,stress*patchy)*(1.0-0.5*soil);
        float luma=dot(base,vec3(0.2126,0.7152,0.0722));
        base=mix(base,vec3(1.45,1.12,0.55)*luma,green*dry*0.8);
    }
    if(kind != 2 && kind != 7) base *= 1 - wetness * (kind == 6 ? 0.08 : (kind == 12 ? 0.42 : kind == 11 ? 0.32 : 0.24));
    bool roadMaterial = kind == 3 || kind == 11 || kind == 12;
    float puddle = roadMaterial ? wetness * smoothstep(0.54,0.76,surfaceNoise2(world.xy*0.65)) * smoothstep(0.75,0.98,n.z) : 0;
    float snow = 0;
    float depth=environment_active!=0?local_environment.a:climate.z;
    if(depth > 0.08 && kind != 2 && kind != 5 && kind != 7) {
        float up = smoothstep(0.25,0.8,n.z);
        float cover=clamp(depth,0,1);
        // World-space wind-shaped ripples keep neighbouring tile depths visually distinct.
        float drift=surfaceNoise2(vec2(dot(world.xy,vec2(1,0.35))*0.16,dot(world.xy,vec2(-0.35,1))*0.55));
        snow = smoothstep(0.08,0.8,cover - (1-materialPatch)*0.2 - drift*0.12) * up;
        if(kind == 8) snow *= 0.55;
        // Compacted snow/slush leaves the road alignment legible against untouched snowy ground.
        if(kind == 3 || kind == 11) snow *= 0.86;
        // The compressed wheel ruts retain dark slush under accumulating snow.
        if(kind == 12) snow *= 0.48;
        puddle *= 1-snow;
        vec3 snowColor=mix(vec3(0.70,0.79,0.86),vec3(0.91,0.94,0.97),clamp(depth*0.5,0,1));
        if(kind==1||kind==3||kind==8||(kind>=11&&kind!=16)){
            float ripple=dot(world.xy,vec2(-0.35,1))*1.5+surfaceNoise2(world.xy*0.12)*4;
            n=normalize(n+vec3(0.35,-1,0)*cos(ripple)*snow*min(depth,2)*0.28);
            snowColor*=0.93+0.07*cos(ripple);
        }
        base = mix(base,snowColor * (textured != 0 ? texture(materials,vec3(world.xy/3,4)).r : 1),snow);
    }
    if(lit != 0) {
        float direct = max(dot(n,sun),0);
        vec3 ambient = mix(vec3(0.62,0.70,0.79),vec3(0.76,0.81,0.88),climate.x);
        // Wrapped sun and a sky that sees less of a steep face: soft, modelled light on the rounded relief.
        if(rounded) { direct = max((dot(n,sun)+0.3)/1.3,0); ambient *= 0.84+0.16*n.z; }
        // The colours of these faces come with a little shade of their own.
        if(crafted) ambient *= modelAmbient(n) * 1.25;
        vec3 sunlight = mix(vec3(0.62,0.55,0.43),vec3(0.13,0.14,0.15),climate.x) * (crafted ? 1.3 : 1.0);
        // Beer-Lambert transmittance of a moving, layered coverage field.
        if (direct > 0) {
            float transmission = weatherCloudTransmission(world, sun, climate.x, storm);
            // A hill's own shadow stays readable on the rounded relief without turning its far side black.
            direct *= (rounded ? mix(1.0, shadow(n), 0.7) : shadow(n)) * transmission;
        }
        base *= ambient * sky_tint * weatherStormAmbient(storm) + sunlight * sun_tint * direct;
        if(crafted) {
            // Rain adds a shine; snow covers it.
            material.gloss = clamp(material.gloss + wetness*0.25, 0.0, 1.0) * (1.0-snow); material.glass *= 1.0-snow;
            float open = dot(n,sun) > 0 ? direct / max(dot(n,sun),0.001) : 0.0;
            base = modelShine(base, material, kind == 16 ? world : vec3(0), n, eye, sun, sunlight * sun_tint * open, ambient * sky_tint * weatherStormAmbient(storm));
        }
        base += vec3(0.65,0.75,1) * flash * (0.35+max(n.z,0)*0.65);
    }
    if(lit != 0 && !crafted && (kind == 4 || kind == 9 || kind == 10)) {
        // Readable form without applying terrain texture to the vehicle paint.
        float edge = pow(1-abs(dot(n,normalize(vec3(0,-0.7,0.7)))),3);
        base += edge * vec3(0.025,0.032,0.04);
        if(kind == 4) base += vec3(0.07)*pow(max(dot(n,normalize(sun+vec3(0,-0.7,0.7))),0),28);
    }
    if(kind == 7) {
        // Travelling crests span several tiles; a shorter cross-wave breaks up their highlights.
        float swell = sin(dot(world.xy, vec2(0.28, 0.19)) - water_time * 1.3);
        float crossWave = sin(dot(world.xy, vec2(-0.43, 0.61)) - water_time * 1.8);
        float crest = 0.7 * swell + 0.3 * crossWave;
        base *= 0.95 + crest * 0.11;
        base += vec3(0.035,0.06,0.075) * smoothstep(0.5,1.0,crest) * (1-climate.x*0.7);
        // Seeded impacts: each cell has an independent birth time and centre.
        if (climate.w > 0) {
            vec2 cell=floor(world.xy/2.5);
            float rings=0;
            for(int y=-1;y<=1;y++) for(int x=-1;x<=1;x++){
                vec2 c=cell+vec2(x,y);
                float seed=hash2(c);
                float cycle=floor(time*1.7+seed*7);
                float age=fract(time*1.7+seed*7);
                vec2 centre=(c+vec2(hash2(c+cycle),hash2(c+cycle+13)))*2.5;
                float distance=length(world.xy-centre);
                float ring=exp(-pow((distance-age*1.6)/0.055,2));
                rings+=ring*(1-age)*smoothstep(0,0.08,age);
            }
            base += climate.w * vec3(0.045,0.065,0.08) * rings;
        }
    }
    if(roadMaterial || kind == 1 || kind == 13) {
        float wet=wetness*smoothstep(0.7,0.98,materialPatch)*smoothstep(0.75,0.98,n.z);
        vec3 halfVector=normalize(sun+vec3(0,-0.7,0.7));
        base += wet * pow(max(dot(n,halfVector),0),48) * vec3(0.18,0.21,0.25);
        // Broad sky reflections keep rain legible in the miniature's orthographic view.
        base = mix(base,base*0.72+vec3(0.035,0.052,0.065),puddle*0.65);
        float ripple = pow(0.5+0.5*sin(length(fract(world.xy*0.8)-0.5)*32-time*5),12);
        base += puddle * climate.w * ripple * vec3(0.012,0.019,0.023);
    }
    base = mix(base,base*vec3(0.91,0.97,1.07),climate.x*0.35);
    // Blowing snow veils the table in a cold whiteout. Gust bands race downwind with the cloud field, so the
    // visibility visibly pulses; the ground and low objects stay faintly legible even at full blizzard.
    if(kind != 2) base = weatherBlizzardVeil(base, world, climate.x);
    output_color = vec4(pow(max(base,vec3(0)),vec3(1.0/2.2)),species_code > 0 || crown_species > 0 ? 1.0 : tint.a);
}";
            const string version = "#version 330 core\n";
            string noise = $"#define SURFACE_NOISE_LAYER {ProceduralSurfaceTextures.Layers}\n";
            program = GlProgram.Create(version + "#define SURFACE_KIND -1\n" + vertex, version + noise + fragment);
            yield return 64;
            // Compile the dominant materials separately. Geometry, sampling and
            // lighting equations remain shared with the screen-door LOD transition path.
            foreach (var kind in new[] { SurfaceKind.Ground, SurfaceKind.Wood, SurfaceKind.Foliage, SurfaceKind.ForestFloor, SurfaceKind.Skirt, SurfaceKind.Plain }) {
                var header = version + $"#define SURFACE_KIND {(int)kind}\n";
                materialPrograms.Add(kind, GlProgram.Create(header + vertex, header + noise + fragment));
                yield return 64;
            }
            depthProgram = GlProgram.Create(@"#version 330 core
layout(location=0) in vec3 position;
layout(location=1) in vec4 color;
layout(location=2) in vec3 normal;
uniform mat4 model, camera;
out vec4 tint;
" + OpenGlForestGrowthShader.Shader + @"
void main(){gl_Position=camera*model*vec4(forestPoint(position),1); tint=forestTint(color);
}",
                "#version 330 core\n" + OpenGlForestGrowthShader.FragmentShader + @"void main(){ forestLeafMask(); }");
            yield return 64;
            var uploaded = new WorkResult<int>();
            foreach (int unit in ProceduralSurfaceTextures.UploadWork(uploaded)) { textures = uploaded.Value; yield return unit; }
            textures = uploaded.Value;
            shadowTexture = GL.GenTexture();
            shadowSize = settings.ShadowResolution;
            GL.BindTexture(TextureTarget.Texture2D, shadowTexture);
            GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.DepthComponent24, settings.ShadowResolution, settings.ShadowResolution, 0, PixelFormat.DepthComponent, PixelType.Float, IntPtr.Zero);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureCompareMode, (int)TextureCompareMode.CompareRefToTexture);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureCompareFunc, (int)DepthFunction.Lequal);
            GL.GetInteger(GetPName.DrawFramebufferBinding, out int oldFramebuffer);
            shadowFramebuffer = GL.GenFramebuffer();
            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, shadowFramebuffer);
            GL.FramebufferTexture2D(FramebufferTarget.DrawFramebuffer, FramebufferAttachment.DepthAttachment, TextureTarget.Texture2D, shadowTexture, 0);
            GL.DrawBuffer(DrawBufferMode.None);
            if (GL.CheckFramebufferStatus(FramebufferTarget.DrawFramebuffer) != FramebufferErrorCode.FramebufferComplete)
                throw new InvalidOperationException("Shadow framebuffer is incomplete.");
            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, oldFramebuffer);
        }

        public void Dispose()
        {
            if (disposed) return; owner.CheckIfBound(); disposed = true;
            initialization?.Dispose(); environmentUpload?.Dispose(); initialization = environmentUpload = null;
            if (program != 0) GlProgram.Delete(program);
            if (depthProgram != 0) GlProgram.Delete(depthProgram);
            foreach (var material in materialPrograms.Values) GlProgram.Delete(material);
            materialPrograms.Clear();
            if (textures != 0) GL.DeleteTexture(textures);
            if (shadowTexture != 0) GL.DeleteTexture(shadowTexture);
            if (shadowFramebuffer != 0) GL.DeleteFramebuffer(shadowFramebuffer);
            if (environmentTexture != 0) GL.DeleteTexture(environmentTexture); environmentTexture = 0;
            if (groundTexture != 0) GL.DeleteTexture(groundTexture); groundTexture = 0;
            program = depthProgram = textures = shadowTexture = shadowFramebuffer = 0;
            environmentPixels = null; shadowsReady = ShadowPass = false;
        }
    }
}
