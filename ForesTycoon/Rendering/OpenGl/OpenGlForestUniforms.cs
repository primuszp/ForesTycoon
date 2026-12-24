using System;
using OpenTK.Graphics.OpenGL;

namespace ForesTycoon.OpenGl
{
    /// <summary>Program-owned forest uniforms, shared by retained and immediate geometry.</summary>
    internal sealed class OpenGlForestUniforms
    {
        private readonly int elapsedLocation, yearLocation, dynamicLocation, springLocation, coverageLocation;
        private readonly int windLocation, fallLocation;
        private float fall = float.NaN;
        private OpenTK.Mathematics.Vector3 wind;
        private float elapsed = float.NaN, year = float.NaN;
        private int dynamic = -1;
        private int coverage;
        private float[] spring;
        private readonly OpenGlForestStateBinding binding;

        internal OpenGlForestUniforms(int program)
        {
            windLocation = GlProgram.Uniform(program, "forest_wind");
            fallLocation = GlProgram.Uniform(program, "forest_fall_years");
            elapsedLocation = GlProgram.Uniform(program, "forest_elapsed");
            yearLocation = GlProgram.Uniform(program, "forest_year");
            dynamicLocation = GlProgram.Uniform(program, "forest_dynamic");
            coverageLocation = GlProgram.Uniform(program, "forest_coverage");
            springLocation = GlProgram.Uniform(program, "forest_spring[0]");
            // Even inactive samplers must use a unit distinct from sampler2D/Array.
            int sampler = GlProgram.Uniform(program, "forest_state");
            if (sampler >= 0) {
                GL.Uniform1(sampler, OpenGlForestStateBinding.Unit);
                binding = OpenGlForestStateBinding.Current;
            }
        }

        internal static void Apply(int program, float elapsedYears, float currentYear, int stateTexture, int coveragePart = 0) =>
            GlProgram.State(program, static p => new OpenGlForestUniforms(p)).Set(elapsedYears, currentYear, stateTexture, coveragePart);

        /// <summary>For geometry without trees drawn by a forest program: no growth, no season, a complete sampler.</summary>
        internal static void Neutral(int program)
        {
            Apply(program, 0, 0, 0);
            // A tree mesh leaves the current values of its attributes unspecified.
            GL.VertexAttrib3(3, 0f, 0f, 0f);
            GL.VertexAttrib3(4, 0f, 0f, 0f);
            GL.VertexAttrib1(5, -1f);
        }

        private void Set(float elapsedYears, float currentYear, int stateTexture, int coveragePart)
        {
            var frame = ForestShaderFrame.Current;
            var springTints = frame.SpringTints;
            var currentWind = frame.Wind;
            if (wind != currentWind) { GL.Uniform3(windLocation, currentWind); wind = currentWind; }
            float currentFall = frame.FallYears;
            if (fall != currentFall) { GL.Uniform1(fallLocation, currentFall); fall = currentFall; }
            if (elapsed != elapsedYears) { GL.Uniform1(elapsedLocation, elapsedYears); elapsed = elapsedYears; }
            if (year != currentYear) { GL.Uniform1(yearLocation, currentYear); year = currentYear; }
            int enabled = stateTexture != 0 ? 1 : 0;
            if (dynamic != enabled) { GL.Uniform1(dynamicLocation, enabled); dynamic = enabled; }
            if (coverage != coveragePart) { GL.Uniform1(coverageLocation, coveragePart); coverage = coveragePart; }
            if (!ReferenceEquals(spring, springTints))
            {
                GL.Uniform3(springLocation, 18, springTints);
                spring = springTints;
            }
            binding?.Use(stateTexture);
        }
    }
}
