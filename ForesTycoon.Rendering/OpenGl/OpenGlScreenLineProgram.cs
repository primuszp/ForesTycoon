using System;
using System.IO;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace ForesTycoon.Rendering.OpenGl;

/// <summary>Projects retained or streamed world segments before CadStroke expands them in framebuffer pixels.</summary>
internal sealed class OpenGlScreenLineProgram : IDisposable
{
    private int program, cameraLocation, modelLocation, viewportLocation, widthLocation, colorLocation, biasLocation, capLocation;
    private readonly int[] viewport = new int[4];

    internal const float DefaultDepthBias = 0.00001f;

    internal void Use(float widthPixels, Vector4 colorOverride, float depthBias = DefaultDepthBias)
    {
        if (!float.IsFinite(depthBias) || depthBias < 0 || depthBias > 0.01f) throw new ArgumentOutOfRangeException(nameof(depthBias));
        if (!float.IsFinite(widthPixels) || widthPixels <= 0) throw new ArgumentOutOfRangeException(nameof(widthPixels));
        if (program == 0)
        {
            program = GlProgram.Create(VertexSource, Header + Include("stroke") + FragmentMain,
                Header + Include("geometry") + GeometryMain);
            cameraLocation = GlProgram.Uniform(program, "view_projection");
            modelLocation = GlProgram.Uniform(program, "model");
            viewportLocation = GlProgram.Uniform(program, "viewport_size");
            widthLocation = GlProgram.Uniform(program, "half_width");
            colorLocation = GlProgram.Uniform(program, "color_override");
            biasLocation = GlProgram.Uniform(program, "depth_bias");
            capLocation = GlProgram.Uniform(program, "cap_type");
        }
        GL.UseProgram(program);
        Matrix4 camera = RenderDevice.ViewProjection, model = RenderDevice.Model;
        GL.UniformMatrix4(cameraLocation, false, ref camera);
        GL.UniformMatrix4(modelLocation, false, ref model);
        GL.GetInteger(GetPName.Viewport, viewport);
        GL.Uniform2(viewportLocation, (float)Math.Max(1, viewport[2]), (float)Math.Max(1, viewport[3]));
        GL.Uniform1(widthLocation, widthPixels * .5f);
        GL.Uniform4(colorLocation, colorOverride);
        GL.Uniform1(biasLocation, depthBias);
        GL.Uniform1(capLocation, RenderDevice.Environment.RoundStrokeCaps ? 2 : 0);
    }

    private static string Include(string name)
    {
        using var stream = typeof(OpenGlScreenLineProgram).Assembly.GetManifestResourceStream($"CadStroke.{name}.inc")
            ?? throw new InvalidOperationException($"Missing embedded CadStroke shader {name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public void Dispose() { if (program != 0) GlProgram.Delete(program); program = 0; }
    private const string Header = "#version 330 core\n";
    private const string VertexSource = Header + @"
layout(location=0) in vec3 in_position;
layout(location=1) in vec4 in_color;
uniform mat4 view_projection, model;
out vec4 line_color;
void main(){
    gl_Position = view_projection * model * vec4(in_position, 1);
    line_color = in_color;
}";
    private const string GeometryMain = @"
layout(lines) in;
layout(triangle_strip, max_vertices=4) out;
in vec4 line_color[];
out vec4 color;
noperspective out vec4 stroke_data;
flat out vec2 direction;
flat out ivec2 caps;
uniform vec2 viewport_size;
uniform float half_width, depth_bias;
uniform int cap_type;

vec4 screenNode(vec4 clip) {
    vec3 ndc = clip.xyz / clip.w;
    return vec4((ndc.xy * 0.5 + 0.5) * viewport_size, ndc.z - depth_bias, clip.w);
}

void main(){
    vec4 from = gl_in[0].gl_Position, to = gl_in[1].gl_Position;
    float nearA = from.z + from.w, nearB = to.z + to.w;
    if (nearA < 0.0 && nearB < 0.0) return;
    float first = nearA < 0.0 ? nearA / (nearA - nearB) : 0.0;
    float last  = nearB < 0.0 ? nearA / (nearA - nearB) : 1.0;
    vec4 ca = mix(from, to, first), cb = mix(from, to, last);
    if (ca.w <= 0.0 || cb.w <= 0.0) return;
    vec4 a = screenNode(ca), b = screenNode(cb);
    vec2 delta = b.xy - a.xy;
    float len = length(delta);
    if (len < 0.0001) return;
    vec2 tangent = delta / len;
    ivec2 ends = ivec2(nearA < 0.0 ? -1 : cap_type, nearB < 0.0 ? -1 : cap_type);
    const int corners[4] = int[4](0, 1, 3, 2);
    for (int i = 0; i < 4; ++i) {
        int corner = corners[i];
        GeneratedStroke v = generateStroke(a, b, vec4(tangent, tangent),
            vec4(len, half_width, 1, 0), vec4(0, ends, 0), corner, viewport_size, false);
        gl_Position = v.clip;
        color = mix(line_color[0], line_color[1], corner == 1 || corner == 2 ? last : first);
        direction = tangent;
        caps = ends;
        stroke_data = v.data;
        EmitVertex();
    }
    EndPrimitive();
}";
    private const string FragmentMain = @"
in vec4 color;
noperspective in vec4 stroke_data;
flat in vec2 direction;
flat in ivec2 caps;
uniform vec4 color_override;
out vec4 output_color;
void main(){
    vec4 tint = color_override.a > 0.0 ? color_override : color;
    StrokeUniforms u;
    u.color = tint;
    u.directions = vec4(direction, direction);
    u.startCap = caps.x;
    u.endCap = caps.y;
    u.primitive = 0;
    u.maskPass = 0;
    u.dashCount = 0;
    u.depthData = vec4(0);
    float alpha = strokeFragment(u, stroke_data.xy, stroke_data.zw, 0.0, 0.0).a;
    if (alpha <= 0.0) discard;
    output_color = vec4(tint.rgb, alpha);
}";
}
