using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using OpenTK.Mathematics;

namespace ForesTycoon;

partial class Terrain
{
    internal CompartmentSelection ParcelSelection;
    internal int BoundaryHover = -1;

    /// <summary>A compartment drawn on the map: its tiles, its boundary and the colour of its name.
    /// Proposed plates are the forester's suggestions: same ground drawing, a fainter fill. A lit plate is the one under the pointer.
    /// Faint plates are the always-on layer of ordinary play: a thin line only, filled while lit.</summary>
    internal readonly record struct CompartmentPlate(int[] Tiles, ForestBoundary.Span[] Edges, Color Colour, bool Proposed = false, bool Lit = false, bool Faint = false);
    internal readonly List<CompartmentPlate> CompartmentPlates = new();
    private readonly Dictionary<int, int> plateOfTile = new();
    private readonly List<float> tileBreaks = new(), faceBreaks = new();

    private bool ParcelDiagonal(Tile tile) => UseTileDiagonalWE(tile, GetTileSurface(tile));

    private void EmitSelectionTile(Tile tile)
    {
        if (reliefChunks.ContainsKey(chunkIndex.GetByTile(tile.Id))) {
            EmitReliefTile(tile);
            return;
        }
        map.GetSurfaceCorners(tile, out var a, out var b, out var c, out var d);
        bool we = ParcelDiagonal(tile);
        DynamicPrimitiveBatch.Vertex3(a); DynamicPrimitiveBatch.Vertex3(b); DynamicPrimitiveBatch.Vertex3(we ? c : d);
        DynamicPrimitiveBatch.Vertex3(we ? a : b); DynamicPrimitiveBatch.Vertex3(c); DynamicPrimitiveBatch.Vertex3(d);
    }

    // Break the line at each terrain triangle so its depth follows the same surface as the mouse ray.
    internal void DrawParcelGround()
    {
        DrawCompartmentPlates();
        var selection = ParcelSelection;
        if (selection == null || !selection.Drawing && selection.Parcel == null) return;
        var footprint = selection.Drawing ? selection.DraftTiles : selection.SelectedTiles;
        var edges = selection.Drawing ? selection.DraftOutline : selection.Outline;
        using var state = RenderDevice.CreateStateScope().Enable(RenderCapability.DepthTest).AlphaBlend().DepthWrite(false).PolygonOffset(-1,-2);
        if (footprint != null) DynamicPrimitiveBatch.Draw(PrimitiveTopology.Triangles, () => {
            DynamicPrimitiveBatch.Color4(Color.FromArgb(PlateFillAlpha * 3 / 2, SelectionStyle.Amber));
            foreach (var tile in visibleTiles) {
                if (!footprint.Contains(tile.Id)) continue;
                EmitSelectionTile(tile);
            }
        });
        StrokeGround(8f, () => {
            DynamicPrimitiveBatch.Color4(PlateRim);
            foreach (var edge in edges) GroundSpan(edge.Tile, new(edge.U0,edge.V0), new(edge.U1,edge.V1));
        });
        StrokeGround(4.5f, () => {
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

    // Every compartment lies on the ground as a forest map does: a paler fill of its colour inside a full-colour border.
    private void DrawCompartmentPlates()
    {
        if (CompartmentPlates.Count == 0) return;
        plateOfTile.Clear();
        for (int i = 0; i < CompartmentPlates.Count; i++)
            foreach (int id in CompartmentPlates[i].Tiles) plateOfTile[id] = i;
        using var state = RenderDevice.CreateStateScope().Enable(RenderCapability.DepthTest).AlphaBlend().DepthWrite(false).PolygonOffset(-1,-2);
        DynamicPrimitiveBatch.Draw(PrimitiveTopology.Triangles, () => {
            foreach (var tile in visibleTiles) {
                if (!plateOfTile.TryGetValue(tile.Id, out int plate)) continue;
                var p = CompartmentPlates[plate];
                if (p.Faint && !p.Lit) continue;
                DynamicPrimitiveBatch.Color4(Color.FromArgb(p.Lit ? PlateFillAlpha * 2 : p.Proposed ? PlateFillAlpha / 2 : PlateFillAlpha, p.Colour));
                EmitSelectionTile(tile);
            }
        });
        // A dark rim under the coloured line keeps it legible on light grass and dark soil alike. Proposals draw thinner.
        StrokePlates(p => !p.Faint, p => p.Proposed ? 6f : 8f, _ => PlateRim);
        StrokePlates(p => !p.Faint, p => p.Proposed ? 3f : 4.5f, p => Color.FromArgb(255, p.Colour));
        StrokePlates(p => p.Faint, p => p.Lit ? 3.5f : 2.5f, p => Color.FromArgb(255, p.Colour));
    }

    private static readonly Color PlateRim = Color.FromArgb(255, 30, 36, 28);
    // Ground lines sit on rounded relief that the line's straight pieces would otherwise dip under.
    private const float PlateStrokeBias = .0004f;

    // Strokes are opaque: their round ends overlap at every joint, and a translucent colour would show beads there.
    private void StrokeGround(float points, Action draw)
    {
        var environment = RenderDevice.Environment;
        environment.RoundStrokeCaps = true;
        try { DynamicPrimitiveBatch.Draw(PrimitiveTopology.Lines, draw, (points * environment.PixelScale, PlateStrokeBias)); }
        finally { environment.RoundStrokeCaps = false; }
    }

    private void StrokePlates(Func<CompartmentPlate, bool> which, Func<CompartmentPlate, float> points, Func<CompartmentPlate, Color> colour)
    {
        foreach (float width in CompartmentPlates.Where(which).Select(points).Distinct().ToList())
            StrokeGround(width, () => {
                foreach (var plate in CompartmentPlates) {
                    if (!which(plate) || points(plate) != width) continue;
                    DynamicPrimitiveBatch.Color4(colour(plate));
                    foreach (var edge in plate.Edges) GroundSpan(edge.Tile, new(edge.U0,edge.V0), new(edge.U1,edge.V1));
                }
            });
    }

    // Pale wash: the ground stays readable under it; hovered doubles it, a proposal or a dimmed plate halves it.
    internal const int PlateFillAlpha = 84;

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
