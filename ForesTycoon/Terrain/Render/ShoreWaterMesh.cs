using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace ForesTycoon;

// Clip the resting sheet against the very same triangles that draw the bed.
// Cache the intersections between edits. Only the wet vertices move with the waves.
internal sealed class ShoreWaterMesh
{
    internal readonly record struct Sample(Vector3 Position, float Depth, Vector2 UV);
    internal readonly record struct Edge(int A, int B, int Side);
    internal readonly Sample[] Points;
    internal readonly int[] Triangles;
    internal readonly Edge[] Edges;
    internal readonly Edge[] DryEdges;
    internal readonly TerrainStudyMesh.Patch Bed;
    internal readonly Vector4 Levels;
    private static readonly int[] OpenTriangles = { 0,1,2, 0,2,3 };
    private static readonly Edge[] OpenEdges = { new(0,1,0), new(1,2,1), new(3,2,2), new(0,3,3) };

    internal ShoreWaterMesh(TerrainStudyMesh.Patch patch, Tile tile, Vector4 levels, float deepThreshold = float.PositiveInfinity)
    {
        Bed = patch;
        Levels = levels;
        // Once wave displacement is independent of depth, a level lake needs only
        // four corners, even over a finely subdivided bed. Rim walls still use the full bed.
        if (levels.X == levels.Y && levels.X == levels.Z && levels.X == levels.W &&
            float.IsFinite(deepThreshold) && Array.TrueForAll(patch.Points,p => levels.X-p.Z >= deepThreshold))
        {
            Points = new[] { Corner(patch.Edges[0][0],0,0), Corner(patch.Edges[0][^1],1,0),
                Corner(patch.Edges[2][^1],1,1), Corner(patch.Edges[2][0],0,1) };
            Triangles = OpenTriangles; Edges = OpenEdges; DryEdges = Array.Empty<Edge>();
            return;
        }
        Sample Corner(int i,int u,int v) {
            var p = patch.Points[i];
            return new(new(p.X,p.Y,levels.X),levels.X-p.Z,new(u,v));
        }
        var points = new List<Sample>(patch.Points.Length);
        var triangles = new List<int>(patch.Faces.Length * 3);
        var edges = new List<Edge>();
        var dryEdges = new List<Edge>();
        var crossings = new Dictionary<(int, int), int>();
        foreach (var bed in patch.Points)
        {
            float u = (bed.X-tile.W.xPos)/(tile.S.xPos-tile.W.xPos);
            float v = (bed.Y-tile.W.yPos)/(tile.N.yPos-tile.W.yPos);
            float south = levels.X + u*(levels.Y-levels.X), north = levels.W + u*(levels.Z-levels.W);
            float level = south + v*(north-south);
            points.Add(new(new(bed.X, bed.Y, level), level-bed.Z, new(u,v)));
        }

        Span<int> corners = stackalloc int[3], polygon = stackalloc int[4];
        foreach (var face in patch.Faces)
        {
            corners[0] = face.A; corners[1] = face.B; corners[2] = face.C;
            int n = 0;
            for (int i = 0; i < 3; i++)
            {
                int a = corners[(i+2)%3], b = corners[i];
                float da = points[a].Depth, db = points[b].Depth;
                if ((da < 0 && db > 0) || (da > 0 && db < 0)) polygon[n++] = Crossing(a,b);
                if (db >= 0) polygon[n++] = b;
            }
            if (n < 3 || (points[face.A].Depth <= 0 && points[face.B].Depth <= 0 && points[face.C].Depth <= 0)) continue;
            for (int i = 2; i < n; i++)
            {
                triangles.Add(polygon[0]); triangles.Add(polygon[i-1]); triangles.Add(polygon[i]);
            }
        }

        for (int side = 0; side < 4; side++)
        {
            var edge = patch.Edges[side];
            for (int k = 1; k < edge.Length; k++)
            {
                int a = edge[k-1], b = edge[k];
                float da = points[a].Depth, db = points[b].Depth;
                if (da <= 0 && db <= 0) { dryEdges.Add(new(a,b,side)); continue; }
                if (da < 0) { int cut = Crossing(a,b); dryEdges.Add(new(a,cut,side)); a = cut; }
                else if (db < 0) { int cut = Crossing(a,b); dryEdges.Add(new(cut,b,side)); b = cut; }
                edges.Add(new(a,b,side));
            }
        }
        Points = points.ToArray(); Triangles = triangles.ToArray(); Edges = edges.ToArray(); DryEdges = dryEdges.ToArray();

        int Crossing(int a, int b)
        {
            // Both tiles must interpolate a shared shoreline from the same endpoint.
            // Local vertex indices can be ordered differently across the seam.
            if (points[a].Depth < 0) (a,b) = (b,a);
            if (crossings.TryGetValue((a,b), out int index)) return index;
            var start = points[a]; var end = points[b];
            float t = start.Depth / (start.Depth-end.Depth);
            index = points.Count;
            points.Add(new(Vector3.Lerp(start.Position,end.Position,t),0,Vector2.Lerp(start.UV,end.UV,t)));
            crossings.Add((a,b),index);
            return index;
        }
    }
}
