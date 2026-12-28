using System;
using System.Drawing;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    /// <summary>Paints the road foundations (embankments and cuttings) classified by <see cref="TerrainMap"/>.</summary>
    partial class Terrain
    {
        internal void DrawRoadFoundations() => DrawRoadFoundations(CurvedEstate);

        private void DrawRoadFoundations(bool curved)
        {
            // The rounded mesh already contains both the deck and the sloped banks.
            if (curved || !map.HasTransportSurfaces) return;
            using var state = RenderDevice.CreateStateScope().PolygonOffset(-1.0f, -1.0f);
            // The untouched ground beside a road is the same grass as everywhere else.
            ForestMachineRenderer.SetKind(SurfaceKind.Ground); Beds(false);
            ForestMachineRenderer.SetKind(SurfaceKind.Road); Beds(true);
            void Beds(bool earthwork) => DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
                foreach (Tile tile in VisibleNetwork.Beds) {
                    if (map.HasEarthwork(tile) != earthwork || !RoadTileVisible(tile)) continue;
                    // Keep the original ground beyond the road shoulder or ballast unless grading changed it.
                    if (!map.HasEarthwork(tile)) {
                        DrawTerrainTileQuad(tile);
                        continue;
                    }
                    DynamicPrimitiveBatch.Color4(IsGraded(tile.Id) ? RoadFoundationColor : GroundColor(tile));
                    map.GetSurfaceCorners(tile, out var w, out var s, out var e, out var n);
                    DynamicPrimitiveBatch.Vertex3(w); DynamicPrimitiveBatch.Vertex3(s);
                    DynamicPrimitiveBatch.Vertex3(e); DynamicPrimitiveBatch.Vertex3(n);
                }
            });
        }

        private bool IsBank(Tile tile) => GetTileSurfaceMaterial(tile) != TileSurfaceMaterial.Grass || map.HasEarthwork(tile);

        private void DrawFoundationTerrainSurfaces()
        {
            if (!map.HasTransportSurfaces) return;
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Triangles, () => {
                foreach (var tile in VisibleNetwork.Foundations) {
                    var visual = GetTileSurface(tile);
                    map.GetSurfaceCorners(tile, out var w, out var s, out var e, out var n);
                    if (UseTileDiagonalWE(tile, visual)) {
                        Triangle(tile,w,s,e,visual.FirstTriangleMaterial);
                        Triangle(tile,w,e,n,visual.SecondTriangleMaterial);
                    } else {
                        Triangle(tile,n,w,s,visual.FirstTriangleMaterial);
                        Triangle(tile,n,s,e,visual.SecondTriangleMaterial);
                    }
                }
            });

            void Triangle(Tile tile, Vector3 a, Vector3 b, Vector3 c, TileSurfaceMaterial material)
            {
                var color = material == TileSurfaceMaterial.Foundation ? RoadFoundationSlopeColor : GroundColor(tile);
                DynamicPrimitiveBatch.Color4(TileShading.Shade(color,a,b,c));
                DynamicPrimitiveBatch.Vertex3(a); DynamicPrimitiveBatch.Vertex3(b); DynamicPrimitiveBatch.Vertex3(c);
            }
        }
    }
}
