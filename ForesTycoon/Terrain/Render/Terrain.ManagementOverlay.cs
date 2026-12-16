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
            if (!CurvedEstate && !reliefChunks.ContainsKey(chunkIndex.GetByTile(id))) return map.GroundPoint(tile, u, v);
            var patch = CurvedEstate ? ContactPatch(tile) : reliefChunks[chunkIndex.GetByTile(id)].Mesh.At(tile);
            float px = tile.W.xPos + u*tileSizeH, py = tile.W.yPos + v*tileSizeV;
            return new(px,py,TerrainStudyMesh.HeightAt(patch,px,py));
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
