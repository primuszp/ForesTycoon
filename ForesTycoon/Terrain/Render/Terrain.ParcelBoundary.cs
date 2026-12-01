using System;
using System.Collections.Generic;
using System.Drawing;
using OpenTK.Mathematics;

namespace ForesTycoon;

partial class Terrain
{
    internal CompartmentSelection ParcelSelection;
    internal int BoundaryHover = -1;
    private readonly List<float> tileBreaks = new(), faceBreaks = new();

    private bool ParcelDiagonal(Tile tile)
    {
        if (!roads.Has(tile.Id)) return UseTileDiagonalWE(tile,GetTileSurface(tile));
        bool we = Math.Abs(RoadCorner(tile.W).Z-RoadCorner(tile.E).Z) <= Math.Abs(RoadCorner(tile.N).Z-RoadCorner(tile.S).Z);
        return flippedDiagonalTiles.Contains(tile.Id) ? !we : we;
    }

    // Break the line at each terrain triangle so its depth follows the same surface as the mouse ray.
    internal void DrawParcelGround()
    {
        var selection = ParcelSelection;
        if (selection == null || !selection.Drawing && selection.Parcel == null) return;
        var footprint = selection.Drawing ? selection.DraftTiles : selection.SelectedTiles;
        var edges = selection.Drawing ? selection.DraftOutline : selection.Outline;
        using var state = RenderDevice.CreateStateScope().Enable(RenderCapability.DepthTest).AlphaBlend().DepthWrite(false).PolygonOffset(-1,-2);
        if (footprint != null) DynamicPrimitiveBatch.Draw(PrimitiveTopology.Triangles, () => {
            DynamicPrimitiveBatch.Color4(Color.FromArgb(36, SelectionStyle.Amber));
            foreach (var tile in visibleTiles) {
                if (!footprint.Contains(tile.Id)) continue;
                if (reliefChunks.ContainsKey(chunkIndex.GetByTile(tile.Id))) EmitReliefTile(tile);
                else {
                    var a = SelectionPoint(tile.Id,0,0); var b = SelectionPoint(tile.Id,1,0);
                    var c = SelectionPoint(tile.Id,1,1); var d = SelectionPoint(tile.Id,0,1);
                    bool we = ParcelDiagonal(tile);
                    DynamicPrimitiveBatch.Vertex3(a); DynamicPrimitiveBatch.Vertex3(b); DynamicPrimitiveBatch.Vertex3(we ? c : d);
                    DynamicPrimitiveBatch.Vertex3(we ? a : b); DynamicPrimitiveBatch.Vertex3(c); DynamicPrimitiveBatch.Vertex3(d);
                }
            }
        });
        using var stroke = RenderDevice.CreateStateScope().StrokeWidthPoints(2.4f);
        DynamicPrimitiveBatch.Draw(PrimitiveTopology.Lines, () => {
            DynamicPrimitiveBatch.Color4(SelectionStyle.Amber);
            foreach (var edge in edges) GroundSpan(edge.Tile, new(edge.U0,edge.V0), new(edge.U1,edge.V1));
            if (!selection.Drawing) return;
            var corners = selection.Corners;
            Vector2 Centre(int id) => new(id/settings.TileRows+.5f,id%settings.TileRows+.5f);
            DynamicPrimitiveBatch.Color4(selection.Error == null ? Color.PaleTurquoise : Color.Salmon);
            if (!selection.BoundaryClosed || selection.Error != null) {
                for (int i = 1; i < corners.Count; i++) GroundPath(Centre(corners[i-1]), Centre(corners[i]));
                if (corners.Count > 1 && selection.BoundaryClosed) GroundPath(Centre(corners[^1]), Centre(corners[0]));
                else if (corners.Count > 0 && BoundaryHover >= 0) GroundPath(Centre(corners[^1]), Centre(BoundaryHover));
            }
            foreach (int id in corners) {
                GroundSpan(id, new(.34f,.5f), new(.66f,.5f)); GroundSpan(id, new(.5f,.34f), new(.5f,.66f));
            }
        });
    }

    private void GroundPath(Vector2 a, Vector2 b)
    {
        if (a == b) return;
        tileBreaks.Clear(); tileBreaks.Add(0); tileBreaks.Add(1);
        CrossGrid(a.X,b.X); CrossGrid(a.Y,b.Y);
        tileBreaks.Sort();
        for (int i = 1; i < tileBreaks.Count; i++) {
            float t0 = tileBreaks[i-1], t1 = tileBreaks[i];
            if (t0 == t1) continue;
            var mid = Vector2.Lerp(a,b,(t0+t1)*.5f);
            var origin = new Vector2((int)mid.X, (int)mid.Y);
            GroundSpan((int)mid.X * settings.TileRows + (int)mid.Y, Vector2.Lerp(a,b,t0)-origin, Vector2.Lerp(a,b,t1)-origin);
        }
        void CrossGrid(float from, float to) {
            for (int n = (int)Math.Min(from,to)+1; n < Math.Max(from,to); n++) tileBreaks.Add((n-from)/(to-from));
        }
    }

    private void GroundSpan(int id, Vector2 start, Vector2 end)
    {
        var chunk = chunkIndex.GetByTile(id);
        if (start == end || !visibleChunkSet.Contains(chunk)) return;
        var tile = tiles[id];
        faceBreaks.Clear(); faceBreaks.Add(1);
        var delta = end-start;
        if (reliefChunks.TryGetValue(chunk,out var relief)) {
            var patch = relief.Mesh.At(tile);
            Vector2 Local(int i) => new((patch.Points[i].X-tile.W.xPos)/tileSizeH,(patch.Points[i].Y-tile.W.yPos)/tileSizeV);
            foreach (var face in patch.Faces) {
                var a = Local(face.A); var b = Local(face.B); var c = Local(face.C);
                CrossEdge(a,b); CrossEdge(b,c); CrossEdge(c,a);
            }
        } else if (ParcelDiagonal(tile)) CrossEdge(Vector2.Zero,Vector2.One);
        else CrossEdge(Vector2.UnitX,Vector2.UnitY);
        faceBreaks.Sort();
        Vector3 At(Vector2 uv) => SelectionPoint(id, Math.Clamp(uv.X,0,1), Math.Clamp(uv.Y,0,1));
        var previous = At(start);
        float last = 0;
        foreach (float t in faceBreaks) {
            if (t <= last) continue;
            var next = At(start+delta*t);
            DynamicPrimitiveBatch.Vertex3(previous); DynamicPrimitiveBatch.Vertex3(next);
            previous = next; last = t;
        }
        void CrossEdge(Vector2 a, Vector2 b) {
            static float Cross(Vector2 x, Vector2 y) => x.X*y.Y-x.Y*y.X;
            var edge = b-a;
            float denominator = Cross(delta,edge);
            if (Math.Abs(denominator) < 1e-8f) return;
            float t = Cross(a-start,edge)/denominator, u = Cross(a-start,delta)/denominator;
            if (t > 0 && t < 1 && u >= 0 && u <= 1) faceBreaks.Add(t);
        }
    }
}
