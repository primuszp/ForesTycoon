using System;
using OpenTK.Graphics.OpenGL;

namespace ForesTycoon.OpenGl
{
    /// <summary>Program-owned forest uniforms, shared by retained and immediate geometry.</summary>
    internal sealed class OpenGlForestUniforms
    {
        /// <summary>The canopy-thinning mask on its own texture unit, uploaded when the frame's mask changes.</summary>
        private sealed class RevealTexture
        {
            internal static RevealTexture Current => RenderDevice.GetState(static () => new RevealTexture());
            private int texture, revision = -1;
            internal void Use(ForestShaderFrame frame)
            {
                if (texture != 0 && (frame.Reveal == null || revision == frame.RevealRevision)) return;
                GL.ActiveTexture(TextureUnit.Texture0 + RevealUnit);
                if (texture == 0) {
                    texture = GL.GenTexture();
                    GL.BindTexture(TextureTarget.Texture2D, texture);
                    GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
                    GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
                    GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToBorder);
                    GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToBorder);
                    int id = texture;
                    RenderDevice.Disposing += () => GL.DeleteTexture(id);
                }
                GL.BindTexture(TextureTarget.Texture2D, texture);
                GL.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
                // Even with the canopy effect off, the linked sampler needs a complete texture.
                if (frame.Reveal == null)
                    GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.R8, 1, 1, 0, PixelFormat.Red, PixelType.UnsignedByte, new byte[1]);
                else
                    GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.R8, frame.RevealColumns, frame.RevealRows, 0, PixelFormat.Red, PixelType.UnsignedByte, frame.Reveal);
                GL.PixelStore(PixelStoreParameter.UnpackAlignment, 4);
                GL.ActiveTexture(TextureUnit.Texture0);
                revision = frame.Reveal == null ? -1 : frame.RevealRevision;
            }
        }

        private readonly int elapsedLocation, yearLocation, dynamicLocation, springLocation, coverageLocation;
        private readonly int windLocation, fallLocation, viewLocation, revealULocation, revealVLocation;
        private OpenTK.Mathematics.Vector3 view, revealU, revealV;
        private const int RevealUnit = 11;
        private float fall = float.NaN;
        private OpenTK.Mathematics.Vector3 wind;
        private float elapsed = float.NaN, year = float.NaN;
        private int dynamic = -1;
        private int coverage;
        private float[] spring;
        private readonly OpenGlForestStateBinding binding;
        private readonly RevealTexture revealTexture;

        internal OpenGlForestUniforms(int program)
        {
            windLocation = GlProgram.Uniform(program, "forest_wind");
            fallLocation = GlProgram.Uniform(program, "forest_fall_years");
            elapsedLocation = GlProgram.Uniform(program, "forest_elapsed");
            yearLocation = GlProgram.Uniform(program, "forest_year");
            dynamicLocation = GlProgram.Uniform(program, "forest_dynamic");
            coverageLocation = GlProgram.Uniform(program, "forest_coverage");
            springLocation = GlProgram.Uniform(program, "forest_spring[0]");
            viewLocation = GlProgram.Uniform(program, "forest_view");
            revealULocation = GlProgram.Uniform(program, "forest_reveal_u");
            revealVLocation = GlProgram.Uniform(program, "forest_reveal_v");
            int reveal = GlProgram.Uniform(program, "forest_reveal");
            if (reveal >= 0) {
                GL.Uniform1(reveal, RevealUnit);
                revealTexture = RevealTexture.Current;
            }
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
            // Shadows stay whole: only the colour view thins the canopy.
            bool thin = frame.Reveal != null && RenderDevice.Visuals?.ShadowPass != true;
            var toward = thin ? frame.View : default;
            if (view != toward || revealU != frame.RevealU || revealV != frame.RevealV) {
                GL.Uniform3(viewLocation, toward); GL.Uniform3(revealULocation, frame.RevealU); GL.Uniform3(revealVLocation, frame.RevealV);
                view = toward; revealU = frame.RevealU; revealV = frame.RevealV;
            }
            revealTexture?.Use(frame);
            binding?.Use(stateTexture);
        }
    }
}
