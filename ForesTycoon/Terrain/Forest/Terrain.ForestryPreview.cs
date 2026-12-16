using System;
using System.Drawing;

namespace ForesTycoon
{
    /// <summary>
    /// Preview for area planting and felling. It deliberately uses the same graphics as the
    /// road placement preview — translucent tile fill plus a bright tile outline, white for
    /// a placement and red for a removal — so one gesture language covers every area tool.
    /// </summary>
    partial class Terrain
    {
        private int forestryPreviewStart = -1;
        private int forestryPreviewEnd = -1;
        private bool forestryPreviewRemoval;
        private int[] compartmentPreview;
        // Reused between frames: the preview is rebuilt every frame, and a Span cannot cross
        // into the batch callbacks the primitive batch is driven by.
        private readonly int[] forestryPreviewTiles = new int[TerrainMap.MaximumAreaTiles];

        public int ForestryPreviewCount
        {
            get
            {
                if (forestryPreviewStart < 0 || forestryPreviewEnd < 0) return 0;
                return compartmentPreview?.Length ?? map.GetTileRectangle(forestryPreviewStart, forestryPreviewEnd, forestryPreviewTiles);
            }
        }

        public void SetForestryPreview(int startTileId, int endTileId, bool removal, int[] parcel = null)
        {
            compartmentPreview = parcel;
            forestryPreviewStart = startTileId;
            forestryPreviewEnd = endTileId;
            forestryPreviewRemoval = removal;
        }

        public void ClearForestryPreview()
        {
            compartmentPreview = null;
            forestryPreviewStart = -1;
            forestryPreviewEnd = -1;
            forestryPreviewRemoval = false;
        }

        internal void DrawForestryPreview()
        {
            if (forestryPreviewStart < 0 || forestryPreviewEnd < 0) return;

            int[] tileIds = compartmentPreview ?? forestryPreviewTiles;
            int count = ForestryPreviewCount;
            if (count == 0) return;

            // The shared selection palette: moss places, clay removes; the outline breathes.
            Color plan = SelectionStyle.Plan(true, forestryPreviewRemoval);
            Color fill = SelectionStyle.Fill(plan, 70), line = SelectionStyle.Line(plan);

            using (RenderDevice.CreateStateScope().AlphaBlend())
            {
                DynamicPrimitiveBatch.Draw(TileFillTopology, () =>
                {
                    DynamicPrimitiveBatch.Color4(fill);
                    for (int i = 0; i < count; i++) TileQuad(tiles[tileIds[i]]);
                });

                using (RenderDevice.CreateStateScope().StrokeWidthPoints(DioramaScale.ToolOutlinePoints))
                {
                    DynamicPrimitiveBatch.Draw(PrimitiveTopology.Lines, () =>
                    {
                        DynamicPrimitiveBatch.Color4(line);
                        for (int i = 0; i < count; i++) EmitTileOutline(tiles[tileIds[i]]);
                    });
                }
            }
        }

        private PrimitiveTopology TileFillTopology => CurvedEstate ? PrimitiveTopology.Triangles : PrimitiveTopology.Quads;

        private void EmitTileOutline(Tile tile)
        {
            if (CurvedEstate) {
                if (!visibleChunkSet.Contains(chunkIndex.GetByTile(tile.Id))) return;
                var patch = ContactPatch(tile);
                foreach (var edge in patch.Edges)
                    for (int i = 1; i < edge.Length; i++) {
                        DynamicPrimitiveBatch.Vertex3(patch.Points[edge[i-1]]);
                        DynamicPrimitiveBatch.Vertex3(patch.Points[edge[i]]);
                    }
                return;
            }
            map.GetSurfaceCorners(tile, out var w, out var s, out var e, out var n);
            DynamicPrimitiveBatch.Vertex3(w); DynamicPrimitiveBatch.Vertex3(s);
            DynamicPrimitiveBatch.Vertex3(s); DynamicPrimitiveBatch.Vertex3(e);
            DynamicPrimitiveBatch.Vertex3(e); DynamicPrimitiveBatch.Vertex3(n);
            DynamicPrimitiveBatch.Vertex3(n); DynamicPrimitiveBatch.Vertex3(w);
        }

        private void TileQuad(Tile tile)
        {
            if (CurvedEstate) {
                if (visibleChunkSet.Contains(chunkIndex.GetByTile(tile.Id))) EmitReliefTile(tile);
                return;
            }
            map.GetSurfaceCorners(tile, out var w, out var s, out var e, out var n);
            DynamicPrimitiveBatch.Vertex3(w); DynamicPrimitiveBatch.Vertex3(s);
            DynamicPrimitiveBatch.Vertex3(e); DynamicPrimitiveBatch.Vertex3(n);
        }
    }
}
