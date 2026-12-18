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
    internal bool? BoundaryBrush;

    /// <summary>A compartment drawn on the map: its tiles, its boundary and the colour of its name.
    /// Only a filled plate washes its ground: where the colour carries meaning (to-do state, suggestion, tool area). The forest
    /// of any other compartment stays clear. Proposed plates are fainter; a lit plate is under the pointer and has a thicker line.
    /// Faint plates are the always-on layer of ordinary play: a thin line without a rim.</summary>
    internal readonly record struct CompartmentPlate(int[] Tiles, ForestBoundary.Span[] Edges, Color Colour, bool Proposed = false, bool Lit = false, bool Faint = false, bool Filled = false);
    internal readonly List<CompartmentPlate> CompartmentPlates = new();
    private readonly Dictionary<int, int> plateOfTile = new();
    private readonly List<float> faceBreaks = new();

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

    // Fills stop at the rounded boundary line. Keyed by the footprint collection, which is replaced whenever it changes.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, Dictionary<int, float[]>> insetFills = new();
    private Dictionary<int, float[]> InsetFill(IEnumerable<int> footprint) =>
        insetFills.GetValue(footprint, f => ForestBoundary.InsetFill(((IEnumerable<int>)f).ToArray(), settings.TileRows));

    private readonly List<Vector2> faceClip = new(), faceClipNext = new();
    private void EmitFillTile(Tile tile, Dictionary<int, float[]> fill)
    {
        if (!fill.TryGetValue(tile.Id, out var triangles)) { EmitSelectionTile(tile); return; }
        // Each piece is cut by the terrain faces of its tile so it lies on the same planes as the ground.
        var chunk = chunkIndex.GetByTile(tile.Id);
        if (reliefChunks.TryGetValue(chunk, out var relief)) {
            var patch = relief.Mesh.At(tile);
            Vector2 Local(int i) => new((patch.Points[i].X-tile.W.xPos)/tileSizeH,(patch.Points[i].Y-tile.W.yPos)/tileSizeV);
            foreach (var face in patch.Faces) EmitClipped(tile.Id, triangles, Local(face.A), Local(face.B), Local(face.C));
        } else if (ParcelDiagonal(tile)) {
            EmitClipped(tile.Id, triangles, Vector2.Zero, Vector2.UnitX, Vector2.One);
            EmitClipped(tile.Id, triangles, Vector2.Zero, Vector2.One, Vector2.UnitY);
        } else {
            EmitClipped(tile.Id, triangles, Vector2.Zero, Vector2.UnitX, Vector2.UnitY);
            EmitClipped(tile.Id, triangles, Vector2.UnitX, Vector2.One, Vector2.UnitY);
        }
    }

    private void EmitClipped(int id, float[] triangles, Vector2 a, Vector2 b, Vector2 c)
    {
        static float Cross(Vector2 x, Vector2 y) => x.X*y.Y-x.Y*y.X;
        float winding = Math.Sign(Cross(b-a, c-a));
        if (winding == 0) return;
        Span<Vector2> face = [a, b, c];
        for (int t = 0; t + 5 < triangles.Length; t += 6) {
            faceClip.Clear();
            for (int k = 0; k < 6; k += 2) faceClip.Add(new(triangles[t+k], triangles[t+k+1]));
            for (int e = 0; e < 3 && faceClip.Count > 0; e++) {
                var p0 = face[e]; var edge = face[(e+1)%3]-p0;
                faceClipNext.Clear();
                for (int i = 0; i < faceClip.Count; i++) {
                    var p = faceClip[i]; var q = faceClip[(i+1)%faceClip.Count];
                    float dp = Cross(edge, p-p0)*winding, dq = Cross(edge, q-p0)*winding;
                    if (dp >= 0) faceClipNext.Add(p);
                    if (dp >= 0 != dq >= 0) faceClipNext.Add(Vector2.Lerp(p, q, dp/(dp-dq)));
                }
                faceClip.Clear(); faceClip.AddRange(faceClipNext);
            }
            for (int i = 1; i + 1 < faceClip.Count; i++) {
                DynamicPrimitiveBatch.Vertex3(SelectionPoint(id, faceClip[0].X, faceClip[0].Y));
                DynamicPrimitiveBatch.Vertex3(SelectionPoint(id, faceClip[i].X, faceClip[i].Y));
                DynamicPrimitiveBatch.Vertex3(SelectionPoint(id, faceClip[i+1].X, faceClip[i+1].Y));
            }
        }
    }

    // Break the line at each terrain triangle so its depth follows the same surface as the mouse ray.
    internal void DrawParcelGround()
    {
        DrawCompartmentPlates();
        var selection = ParcelSelection;
        if (selection == null || !selection.Drawing && selection.Parcel == null) return;
        IReadOnlySet<int> footprint = selection.Drawing ? selection.DraftTiles : selection.SelectedTiles;
        var edges = selection.Drawing ? selection.DraftOutline : selection.Outline;
        using var state = RenderDevice.CreateStateScope().Enable(RenderCapability.DepthTest).AlphaBlend().DepthWrite(false).PolygonOffset(-1,-2);
        // The compartment keeps its own ground colours; what lies around it steps back.
        if (selection.Spotlight && footprint.Count > 0) DynamicPrimitiveBatch.Draw(PrimitiveTopology.Triangles, () => {
            DynamicPrimitiveBatch.Color4(Color.FromArgb(OutsideDimAlpha, 18, 26, 20));
            foreach (var tile in visibleTiles)
                if (!footprint.Contains(tile.Id)) EmitSelectionTile(tile);
        });
        if (selection.Drawing) DrawBrush(selection);
        StrokeGround(8f, () => {
            DynamicPrimitiveBatch.Color4(PlateRim);
            foreach (var edge in edges) GroundSpan(edge.Tile, new(edge.U0,edge.V0), new(edge.U1,edge.V1));
        });
        StrokeGround(4.5f, () => {
            DynamicPrimitiveBatch.Color4(SelectionStyle.Amber);
            foreach (var edge in edges) GroundSpan(edge.Tile, new(edge.U0,edge.V0), new(edge.U1,edge.V1));
        });
    }

    private const int OutsideDimAlpha = 70;

    // The running stroke in green or red, and the tile under the pointer in the colour of what a press would do there.
    private void DrawBrush(CompartmentSelection selection)
    {
        Color adds = Color.FromArgb(120, 104, 214, 92), takes = Color.FromArgb(120, 226, 84, 66);
        DynamicPrimitiveBatch.Draw(PrimitiveTopology.Triangles, () => {
            foreach (var tile in visibleTiles) {
                bool now = selection.DraftTiles.Contains(tile.Id);
                bool changed = selection.StrokeBase is {} before && before.Contains(tile.Id) != now;
                bool? brush = changed ? now : tile.Id == BoundaryHover ? BoundaryBrush : null;
                if (brush is not {} add) continue;
                DynamicPrimitiveBatch.Color4(add ? adds : takes);
                EmitSelectionTile(tile);
            }
        });
    }

    // Every compartment lies on the ground as a forest map does: a full-colour border, and a paler fill where the colour means something.
    private void DrawCompartmentPlates()
    {
        if (CompartmentPlates.Count == 0) return;
        plateOfTile.Clear();
        for (int i = 0; i < CompartmentPlates.Count; i++)
            foreach (int id in CompartmentPlates[i].Tiles) plateOfTile[id] = i;
        // Inner-corner slivers over empty ground; where a neighbour owns that tile, its own fill covers it.
        for (int i = 0; i < CompartmentPlates.Count; i++)
            foreach (int id in InsetFill(CompartmentPlates[i].Tiles).Keys) plateOfTile.TryAdd(id, i);
        using var state = RenderDevice.CreateStateScope().Enable(RenderCapability.DepthTest).AlphaBlend().DepthWrite(false).PolygonOffset(-1,-2);
        DynamicPrimitiveBatch.Draw(PrimitiveTopology.Triangles, () => {
            foreach (var tile in visibleTiles) {
                if (!plateOfTile.TryGetValue(tile.Id, out int plate)) continue;
                var p = CompartmentPlates[plate];
                if (!p.Filled) continue;
                DynamicPrimitiveBatch.Color4(Color.FromArgb(p.Proposed ? PlateFillAlpha / 2 : PlateFillAlpha, p.Colour));
                EmitFillTile(tile, InsetFill(p.Tiles));
            }
        });
        // A dark rim under the coloured line keeps it legible on light grass and dark soil alike. Proposals draw thinner.
        StrokePlates(p => !p.Faint, p => (p.Proposed ? 6f : 8f) + (p.Lit ? 2f : 0f), _ => PlateRim);
        StrokePlates(p => !p.Faint, p => (p.Proposed ? 3f : 4.5f) + (p.Lit ? 2f : 0f), p => Color.FromArgb(255, p.Colour));
        StrokePlates(p => p.Faint, p => p.Lit ? 5f : 2.5f, p => Color.FromArgb(255, p.Colour));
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

    // Pale wash: the ground stays readable under it; a proposal or a dimmed plate halves it.
    internal const int PlateFillAlpha = 84;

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
