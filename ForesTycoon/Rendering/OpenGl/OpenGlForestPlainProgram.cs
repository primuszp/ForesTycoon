using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace ForesTycoon.OpenGl
{
    /// <summary>Unlit trees, for when the enhanced surface shader is off or still loading.</summary>
    internal sealed class OpenGlForestPlainProgram
    {
        private readonly int program, matrixLocation, widthLocation, lodRangeLocation;

        /// <summary>Selects the scene's surface shader, or this one when there is none.</summary>
        internal static void UseScene(float outlineWorldWidth = 0)
        {
            if (RenderDevice.Visuals?.Active == true) RenderDevice.Visuals.Use(outlineWorldWidth);
            else RenderDevice.GetState(static () => new OpenGlForestPlainProgram()).Use(outlineWorldWidth);
        }

        private void Use(float outlineWorldWidth)
        {
            GL.UseProgram(program);
            OpenGlForestUniforms.Neutral(program);
            GL.Uniform2(lodRangeLocation, RenderDevice.LodRange);
            Matrix4 matrix = RenderDevice.Model * RenderDevice.ViewProjection;
            GL.UniformMatrix4(matrixLocation, false, ref matrix);
            GL.Uniform1(widthLocation, outlineWorldWidth);
        }

        private OpenGlForestPlainProgram()
        {
            string vertexSource = @"#version 330 core
layout(location=0) in vec3 position;
layout(location=1) in vec4 color;
layout(location=2) in vec3 normal;
uniform mat4 matrix;
uniform float outline_width;
out vec4 tint;
" + OpenGlForestGrowthShader.Shader + @"
void main() {
    gl_Position = matrix * vec4(forestPoint(position) + forestNormal(normal) * outline_width, 1);
    vec4 leaf_tint = forestTint(color);
    tint = outline_width > 0 ? vec4(0.075, 0.12, 0.045, 1) : leaf_tint;
    tint.a=color.a;
}";
            string fragmentSource = @"#version 330 core
" + OpenGlForestGrowthShader.FragmentShader + OpenGlForestGrowthShader.LodMaskShader + @"
in vec4 tint;
out vec4 output_color;
void main() { forestLodMask(); forestLeafMask(); forestReveal();
    output_color = vec4(tint.rgb,1); }";
            program = GlProgram.Create(vertexSource, fragmentSource);
            matrixLocation = GlProgram.Uniform(program, "matrix");
            widthLocation = GlProgram.Uniform(program, "outline_width");
            lodRangeLocation = GlProgram.Uniform(program, "lod_range");
            RenderDevice.Disposing += () => GlProgram.Delete(program);
        }
    }
}
