using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using OpenTK.Mathematics;

namespace ForesTycoon;

partial class Terrain
{
    private readonly List<Vector3> projectedStems = new();

    private void DrawCrownProjection(ForestSystem forest, RenderContext context, bool showTrees)
    {
        if (drawnForestChunks.Count == 0) return;
        var mode = !showTrees ? CrownProjectionMode.ShadedGround :
            context.CameraTilt == 0f ? CrownProjectionMode.OverheadContours : CrownProjectionMode.GroundContours;
        var view = new IsometricView(context.CameraTilt, context.CameraYaw);
        var min = new Vector2(float.PositiveInfinity);
        var max = new Vector2(float.NegativeInfinity);
        projectedStems.Clear();
        double year = forest.ForestYear;
        foreach (var tile in visibleTiles) {
            var lo = new Vector3(tile.W.xPos, tile.W.yPos, tile.LowPos);
            var hi = new Vector3(tile.E.xPos, tile.E.yPos,
                Math.Max(Math.Max(tile.W.zPos, tile.S.zPos), Math.Max(tile.N.zPos, tile.E.zPos)));
            forest.TryGetPresentedPatch(tile.Id, out var patch);
            if (mode == CrownProjectionMode.OverheadContours && patch != null) {
                float radius = 0;
                for (int i = 0; i < patch.Count; i++)
                    radius = Math.Max(radius, patch.Trees[i].At(year).CrownRadius);
                var reach = new Vector3(radius, radius, 0) * TreeScale.MetresToWorld;
                lo -= reach;
                hi += reach;
            }
            view.ProjectBounds(lo, hi, out var a, out var b);
            if (b.X < context.ViewMinX || a.X > context.ViewMaxX ||
                b.Y < context.ViewMinY || a.Y > context.ViewMaxY) continue;
            min = Vector2.ComponentMin(min, lo.Xy);
            max = Vector2.ComponentMax(max, hi.Xy);
            if (patch == null || roads.Has(tile.Id)) continue;
            for (int i = 0; i < patch.Count; i++) {
                ref readonly var tree = ref patch.Trees[i];
                SurfacePoint(tile, tree.U, tree.V, out float x, out float y, out _);
                projectedStems.Add(new(x, y, tree.At(year).Diameter * .5f * TreeScale.MetresToWorld));
            }
        }
        if (max.X <= min.X || max.Y <= min.Y) return;
        forestMaterial.ProjectCrowns(min, max, settings.MaxHeight * (float)tileSizeM + 256f,
            context.PixelsPerWorldUnit, CollectionsMarshal.AsSpan(projectedStems), DrawCrowns, DrawGround, mode);

        void DrawCrowns()
        {
            // Choose one mesh per tree during LOD fades. Dithering the overhead mask would create false edges.
            foreach (var draw in drawnForestChunks)
                if (draw.LodRange.X <= .5f && draw.LodRange.Y > .5f)
                    DrawForestPart(draw.Geometry, 1, false, groundProjection: true);
        }

        void DrawGround()
        {
            if (CurvedEstate) { DrawReliefLand(raw: true); return; }
            foreach (var chunk in visibleChunks) staticTerrain[chunk].Land.DrawArray(useGeometryShader: false);
        }
    }
}
