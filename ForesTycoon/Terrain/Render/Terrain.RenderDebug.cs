namespace ForesTycoon
{
    partial class Terrain
    {
        internal void DrawNodeMarker(float radius)
        {
            if (map.HasHoveredNode) DebugOverlayRenderer.DrawNodeMarker(map.SelectedNode, radius);
        }

        internal void DrawHoveredTile()
        {
            if (map.HoveredTile is not Tile tile || !visibleChunkSet.Contains(chunkIndex.GetByTile(tile.Id))) return;
            using var tint = RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Triangles, () => {
                DynamicPrimitiveBatch.Color4(SelectionStyle.Fill(SelectionStyle.Amber, 64));
                EmitSelectionTile(tile);
            });
            using var stroke = RenderDevice.CreateStateScope().StrokeWidthPoints(DioramaScale.ToolOutlinePoints);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Lines, () => {
                DynamicPrimitiveBatch.Color4(SelectionStyle.Line(SelectionStyle.Amber));
                EmitTileOutline(tile);
            });
        }
    }
}
