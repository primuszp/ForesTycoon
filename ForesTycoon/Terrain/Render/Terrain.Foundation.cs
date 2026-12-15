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
            if (roads.Count == 0) return;
            int tpc = nodeRows - 1;

            using (RenderDevice.CreateStateScope().PolygonOffset(-1.0f, -1.0f))
            {
                DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
                {
                    foreach (Tile t in VisibleNetwork.Roads)
                    {
                        int u = t.Id / tpc, v = t.Id % tpc;
                        if (curved) {
                            // The earthwork and its upper surface are already in the terrain mesh.
                            // An independent raised deck can still expose a face at the shared edge.
                            Riser(u,v-1,t.W,t.S); Riser(u+1,v,t.S,t.E);
                            Riser(u,v+1,t.E,t.N); Riser(u-1,v,t.N,t.W);
                            continue;
                        }
                        RoadFootprintCorners(t, out Vector3 iW, out Vector3 iS, out Vector3 iE, out Vector3 iN);

                        DynamicPrimitiveBatch.Color4(RoadFoundationColor);
                        DynamicPrimitiveBatch.Vertex3(iW); DynamicPrimitiveBatch.Vertex3(iS); DynamicPrimitiveBatch.Vertex3(iE); DynamicPrimitiveBatch.Vertex3(iN);

                        DrawFoundationFacesForRoadTile(u, v, t);
                    }
                });
            }

            void Riser(int u,int v,Node a,Node b) {
                if (!checkTile(u,v)) return;
                var land = getTileByCoords(u,v);
                if (map.IsNetworkTile(land.Id)) return;
                var topA = RoadCorner(a); var topB = RoadCorner(b);
                if (topA.Z == a.zPos && topB.Z == b.zPos) return;
                DrawFoundationFace(new(land.Id,topA,topB,new(a.xPos,a.yPos,a.zPos),new(b.xPos,b.yPos,b.zPos)));
            }
        }

        private void DrawFoundationTerrainSurfaces()
        {
            if (roads.Count == 0) return;
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
            {
                foreach (Tile tile in VisibleNetwork.Foundations)
                {
                    TileSurface visual = GetTileSurface(tile);
                    if (visual.SurfaceMaterial != TileSurfaceMaterial.Foundation) continue;

                    if (tile.Shape.IsPlanar)
                        DrawFoundationTileQuad(tile, visual);
                }
            });

            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Triangles, () =>
            {
                foreach (Tile tile in VisibleNetwork.Foundations)
                {
                    TileSurface visual = GetTileSurface(tile);
                    if (visual.SurfaceMaterial == TileSurfaceMaterial.Foundation && tile.Shape.IsPlanar) continue;

                    DrawMixedFoundationTileSurface(tile, visual);
                }
            });
        }

        private static void DrawFoundationTileQuad(Tile tile, TileSurface visual)
        {
            Color baseColor = SurfaceColor(tile, visual.FirstTriangleMaterial);
            Vector3 w = Corner(tile, TileCorner.W);
            Vector3 s = Corner(tile, TileCorner.S);
            Vector3 e = Corner(tile, TileCorner.E);
            Vector3 n = Corner(tile, TileCorner.N);
            DynamicPrimitiveBatch.Color4(TileShading.Shade(baseColor, w, s, e));
            DynamicPrimitiveBatch.Vertex3(w);
            DynamicPrimitiveBatch.Vertex3(s);
            DynamicPrimitiveBatch.Vertex3(e);
            DynamicPrimitiveBatch.Vertex3(n);
        }

        private void DrawMixedFoundationTileSurface(Tile tile, TileSurface visual)
        {
            if (UseTileDiagonalWE(tile, visual))
            {
                DrawSurfaceTriangle(tile, TileCorner.W, TileCorner.S, TileCorner.E, SurfaceColor(tile, visual.FirstTriangleMaterial));
                DrawSurfaceTriangle(tile, TileCorner.W, TileCorner.E, TileCorner.N, SurfaceColor(tile, visual.SecondTriangleMaterial));
            }
            else
            {
                DrawSurfaceTriangle(tile, TileCorner.N, TileCorner.W, TileCorner.S, SurfaceColor(tile, visual.FirstTriangleMaterial));
                DrawSurfaceTriangle(tile, TileCorner.N, TileCorner.S, TileCorner.E, SurfaceColor(tile, visual.SecondTriangleMaterial));
            }
        }

        private static Color SurfaceColor(Tile tile, TileSurfaceMaterial material)
        {
            return material == TileSurfaceMaterial.Foundation
                ? RoadFoundationSlopeColor
                : TerrainSurfaceColor(tile.Code, tile.Low);
        }

        private static void DrawSurfaceTriangle(Tile tile, TileCorner a, TileCorner b, TileCorner c, Color baseColor)
        {
            Vector3 pa = Corner(tile, a);
            Vector3 pb = Corner(tile, b);
            Vector3 pc = Corner(tile, c);
            DynamicPrimitiveBatch.Color4(TileShading.Shade(baseColor, pa, pb, pc));
            DynamicPrimitiveBatch.Vertex3(pa);
            DynamicPrimitiveBatch.Vertex3(pb);
            DynamicPrimitiveBatch.Vertex3(pc);
        }


        private void DrawFoundationFacesForRoadTile(int u, int v, Tile roadTile)
        {
            if (TryGetFoundationFaceForRoadEdge(u, v - 1, roadTile.W, roadTile.S, RoadEdge.WS, out FoundationFaceData ws))
            {
                DrawFoundationFace(ws);
            }

            if (TryGetFoundationFaceForRoadEdge(u + 1, v, roadTile.S, roadTile.E, RoadEdge.SE, out FoundationFaceData se))
            {
                DrawFoundationFace(se);
            }

            if (TryGetFoundationFaceForRoadEdge(u, v + 1, roadTile.E, roadTile.N, RoadEdge.EN, out FoundationFaceData en))
            {
                DrawFoundationFace(en);
            }

            if (TryGetFoundationFaceForRoadEdge(u - 1, v, roadTile.N, roadTile.W, RoadEdge.NW, out FoundationFaceData nw))
            {
                DrawFoundationFace(nw);
            }
        }

        private void DrawFoundationFace(FoundationFaceData face)
        {
            DynamicPrimitiveBatch.Color4(FoundationFaceColor(face.BottomA, face.BottomB,
                face.TopB == face.BottomB ? face.TopA : face.TopB));
            DynamicPrimitiveBatch.Vertex3(face.BottomA); DynamicPrimitiveBatch.Vertex3(face.BottomB); DynamicPrimitiveBatch.Vertex3(face.TopB); DynamicPrimitiveBatch.Vertex3(face.TopA);
        }

        private static Color FoundationFaceColor(Vector3 p0, Vector3 p1, Vector3 p2) =>
            TileShading.Shade(Color.FromArgb(255, RoadFoundationSlopeColor), p0, p1, p2);

    }
}
