using System.Drawing;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    partial class Terrain
    {
        // RGBA per tile id (alpha 0 = untinted); owned by the management view, read every frame.
        private uint[] managementOverlay;
        internal Vector3 SelectionPoint(int id, float u, float v)
        {
            var tile = tiles[id];
            if (reliefChunks.TryGetValue(chunkIndex.GetByTile(id),out var relief)) {
                float px = tile.W.xPos + u*tileSizeH, py = tile.W.yPos + v*tileSizeV;
                return new(px,py,TerrainStudyMesh.HeightAt(relief.Mesh.At(tile),px,py));
            }
            if (roads.Has(id)) {
                var w = RoadCorner(tile.W); var s = RoadCorner(tile.S);
                var e = RoadCorner(tile.E); var n = RoadCorner(tile.N);
                if (ParcelDiagonal(tile)) return u >= v ? (1-u)*w + (u-v)*s + v*e : (1-v)*w + u*e + (v-u)*n;
                return u+v <= 1 ? (1-u-v)*w + u*s + v*n : (1-v)*s + (u+v-1)*e + (1-u)*n;
            }
            TerrainMap.SurfacePoint(tile, u, v, UseTileDiagonalWE(tile,GetTileSurface(tile)), out float x, out float y, out float z);
            return new(x, y, z);
        }

        internal void SetManagementOverlay(uint[] colours) => managementOverlay = colours;

        /// <summary>The active management lens as translucent tile fills, on the visible tiles only.</summary>
        internal void DrawManagementOverlay() => DrawTileOverlay(managementOverlay);

        private void DrawTileOverlay(uint[] colours)
        {
            if (colours == null) return;
            using var state = RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false);
            DynamicPrimitiveBatch.Draw(TileFillTopology, () =>
            {
                foreach (Tile tile in visibleTiles)
                {
                    if ((uint)tile.Id >= (uint)colours.Length) continue;
                    uint c = colours[tile.Id];
                    if (c >> 24 == 0) continue;
                    DynamicPrimitiveBatch.Color4(Color.FromArgb((int)(c >> 24), (int)(c & 255), (int)(c >> 8 & 255), (int)(c >> 16 & 255)));
                    TileQuad(tile);
                }
            });
        }
    }
}
