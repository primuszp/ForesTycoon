using System;
using OpenTK.Mathematics;
namespace ForesTycoon
{
    internal sealed class ForestMaterial : IDisposable
    {
        private readonly IForestMaterialBackend backend;
        internal ForestMaterial(IForestMaterialBackend backend = null) => this.backend = backend ?? SceneRenderBackends.Current.CreateForestMaterial();
        internal void Use(float outlineWorldWidth = 0) => backend.Use(outlineWorldWidth);
        internal void ProjectCrowns(Vector2 min, Vector2 max, float heightRange, float pixelsPerWorldUnit,
            ReadOnlySpan<Vector3> stems, Action drawCrowns, Action drawGround, CrownProjectionMode mode) =>
            backend.ProjectCrowns(min, max, heightRange, pixelsPerWorldUnit, stems, drawCrowns, drawGround, mode);
        public void Dispose() => backend.Dispose();
    }
}
