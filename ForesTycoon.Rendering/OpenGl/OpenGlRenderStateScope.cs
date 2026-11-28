using System;
using OpenTK.Graphics.OpenGL;

namespace ForesTycoon.Rendering.OpenGl
{
    internal class OpenGlRenderStateScope : RenderStateScope
    {
        private readonly RenderResourceOwner owner = new();
        private readonly bool depthTest;
        private readonly bool blend;
        private readonly bool cullFace;
        private readonly bool polygonOffsetFill;
        private readonly bool depthMask;
        private float lineWidth;
        private bool lineWidthCaptured;
        private int blendSourceRgb,blendDestinationRgb,blendSourceAlpha,blendDestinationAlpha,blendEquationRgb,blendEquationAlpha;
        private bool blendFunctionCaptured;
        private bool polygonOffsetCaptured;
        private float polygonOffsetFactor, polygonOffsetUnits;
        private bool disposed;
        private bool cullModeCaptured;
        private int cullMode;
        internal override bool IsDisposed => disposed;

        public OpenGlRenderStateScope()
        {
            owner.Check();
            depthTest = GL.IsEnabled(EnableCap.DepthTest);
            blend = GL.IsEnabled(EnableCap.Blend);
            cullFace = GL.IsEnabled(EnableCap.CullFace);
            polygonOffsetFill = GL.IsEnabled(EnableCap.PolygonOffsetFill);
            GL.GetBoolean(GetPName.DepthWritemask, out depthMask);
        }

        public override RenderStateScope Enable(RenderCapability cap)
        {
            VerifyAccess();
            GL.Enable(OpenGlConversions.Capability(cap));
            return this;
        }

        public override RenderStateScope Disable(RenderCapability cap)
        {
            VerifyAccess();
            GL.Disable(OpenGlConversions.Capability(cap));
            return this;
        }

        public override RenderStateScope AlphaBlend()
        {
            VerifyAccess();
            // Solid-only scopes need no additional driver state queries.
            if(!blendFunctionCaptured) {
                GL.GetInteger(GetPName.BlendSrcRgb,out blendSourceRgb);
                GL.GetInteger(GetPName.BlendDstRgb,out blendDestinationRgb);
                GL.GetInteger(GetPName.BlendSrcAlpha,out blendSourceAlpha);
                GL.GetInteger(GetPName.BlendDstAlpha,out blendDestinationAlpha);
                GL.GetInteger(GetPName.BlendEquationRgb,out blendEquationRgb);
                GL.GetInteger(GetPName.BlendEquationAlpha,out blendEquationAlpha);
                blendFunctionCaptured=true;
            }
            GL.Enable(EnableCap.Blend);
            GL.BlendEquation(BlendEquationMode.FuncAdd);
            GL.BlendFuncSeparate(BlendingFactorSrc.SrcAlpha, BlendingFactorDest.OneMinusSrcAlpha,
                BlendingFactorSrc.One, BlendingFactorDest.OneMinusSrcAlpha);
            return this;
        }

        public override RenderStateScope DepthWrite(bool enabled)
        {
            VerifyAccess();
            GL.DepthMask(enabled);
            return this;
        }

        public override RenderStateScope StrokeWidthPoints(float points)
        {
            VerifyAccess();
            if (!float.IsFinite(points) || points <= 0) throw new ArgumentOutOfRangeException(nameof(points));
            if (!lineWidthCaptured)
            {
                lineWidth = RenderDevice.Environment.StrokeWidthPixels;
                lineWidthCaptured = true;
            }
            RenderDevice.Environment.StrokeWidthPixels = points * RenderDevice.Environment.PixelScale;
            return this;
        }

        public override RenderStateScope PolygonOffset(float factor, float units)
        {
            VerifyAccess();
            if (!polygonOffsetCaptured)
            {
                GL.GetFloat(GetPName.PolygonOffsetFactor, out polygonOffsetFactor);
                GL.GetFloat(GetPName.PolygonOffsetUnits, out polygonOffsetUnits);
                polygonOffsetCaptured = true;
            }
            GL.Enable(EnableCap.PolygonOffsetFill);
            GL.PolygonOffset(factor, units);
            return this;
        }

        public override RenderStateScope Cull(RenderCullFace face)
        {
            VerifyAccess();
            if (!cullModeCaptured) { GL.GetInteger(GetPName.CullFaceMode, out cullMode); cullModeCaptured = true; }
            GL.Enable(EnableCap.CullFace);
            GL.CullFace(face == RenderCullFace.Front ? TriangleFace.Front : TriangleFace.Back);
            return this;
        }

        public override void Dispose()
        {
            if (disposed) return;
            owner.CheckIfBound();
            disposed = true;

            Restore(EnableCap.DepthTest, depthTest);
            Restore(EnableCap.Blend, blend);
            Restore(EnableCap.CullFace, cullFace);
            Restore(EnableCap.PolygonOffsetFill, polygonOffsetFill);
            GL.DepthMask(depthMask);
            if (cullModeCaptured) GL.CullFace((TriangleFace)cullMode);
            if(blendFunctionCaptured) {
                GL.BlendFuncSeparate((BlendingFactorSrc)blendSourceRgb,(BlendingFactorDest)blendDestinationRgb,
                    (BlendingFactorSrc)blendSourceAlpha,(BlendingFactorDest)blendDestinationAlpha);
                GL.BlendEquationSeparate((BlendEquationMode)blendEquationRgb,(BlendEquationMode)blendEquationAlpha);
            }
            if (lineWidthCaptured) RenderDevice.Environment.StrokeWidthPixels = lineWidth;
            if (polygonOffsetCaptured) GL.PolygonOffset(polygonOffsetFactor, polygonOffsetUnits);
        }

        internal void VerifyAccess() { ObjectDisposedException.ThrowIf(disposed, this); owner.Check(); }
        private static void Restore(EnableCap cap, bool enabled)
        {
            if (enabled) GL.Enable(cap);
            else GL.Disable(cap);
        }
    }
}
