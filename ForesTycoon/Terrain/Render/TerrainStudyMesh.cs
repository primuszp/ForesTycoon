using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>A bounded visual patch over logical tiles. Only the integer map nodes are editable.</summary>
internal sealed class TerrainStudyMesh
{
    internal readonly record struct Face(int A, int B, int C);
    internal sealed record Patch(int TileId, Vector3[] Points, Face[] Faces, int[][] Edges, float[] Light, Vector3[] Normals)
    {
        internal readonly float[][] Lattice = new float[1][];
    }
    private static readonly Face[] SquareWE = { new(0, 2, 3), new(0, 3, 1) };
    private static readonly Face[] SquareNS = { new(0, 2, 1), new(1, 2, 3) };
    private static readonly float[] FlatLight = new float[6];
    static TerrainStudyMesh() => Array.Fill(FlatLight, TileShading.Intensity(Vector3.UnitZ));
    // WS, SE, NE, WN, each in increasing lattice coordinate.
    private static readonly int[][] SquareEdges = { new[] { 0, 2 }, new[] { 2, 3 }, new[] { 1, 3 }, new[] { 0, 1 } };
    internal readonly List<Patch> Tiles = new();
    internal int TriangleCount { get; private set; }
    internal int RebuiltTiles { get; private set; }
    // Lattice segments per tile edge: enough that grid lines and shading over a one-level step read as a curve.
    private const int Steps = 16, Side = Steps + 1, Count = Side * Side, Last = Count - 1, Corner = Last - Steps;
    internal Patch At(Tile tile) => Tiles[(tile.W.U - key.U) * key.Size + tile.W.V - key.V];

    // Sample exactly the triangles used for drawing, including grade transitions and shared edges.
    internal static float HeightAt(Patch patch, float x, float y)
    {
        foreach (var face in patch.Faces) {
            var a = patch.Points[face.A];
            var ab = patch.Points[face.B] - a;
            var ac = patch.Points[face.C] - a;
            float area = ab.X * ac.Y - ab.Y * ac.X;
            float u = ((x-a.X) * ac.Y - (y-a.Y) * ac.X) / area;
            float v = (ab.X * (y-a.Y) - ab.Y * (x-a.X)) / area;
            if (u >= -1e-5f && v >= -1e-5f && u+v <= 1.00001f)
                return a.Z + u*ab.Z + v*ac.Z;
        }
        throw new ArgumentOutOfRangeException(nameof(x), "Point outside terrain patch.");
    }
    // The same surface on the lattice, for what is laid over it anew in every frame.
    internal static float LatticeHeight(Patch patch, float u, float v)
    {
        var z = patch.Lattice[0];
        if (z == null) {
            var corner = patch.Points[patch.Edges[0][0]]; var far = patch.Points[patch.Edges[2][^1]];
            z = new float[Count];
            for (int k = 0; k < Count; k++)
                z[k] = HeightAt(patch, corner.X + (far.X - corner.X) * (k / Side) / Steps, corner.Y + (far.Y - corner.Y) * (k % Side) / Steps);
            patch.Lattice[0] = z;
        }
        float x = Math.Clamp(u, 0, 1) * Steps, y = Math.Clamp(v, 0, 1) * Steps;
        int i = Math.Min((int)x, Steps - 1), j = Math.Min((int)y, Steps - 1), at = i * Side + j;
        x -= i; y -= j;
        return (1 - x) * ((1 - y) * z[at] + y * z[at + 1]) + x * ((1 - y) * z[at + Side] + y * z[at + Side + 1]);
    }
    private readonly int[,] heights;
    private readonly bool[] diagonals;
    // Resting water levels at W, S, E, N per tile, or null when dry.
    private readonly Vector4?[] shores;
    private readonly int[] networks;
    private readonly (TerrainMap Map, int U, int V, int Columns, int Size, float Rounding, float Tolerance) key;

    internal static TerrainStudyMesh Refresh(TerrainMap map, int u, int v, int size, float rounding, float tolerance,
        TerrainStudyMesh previous, int? columns = null, Func<Tile, Vector4?> water = null)
    {
        if (previous?.key == (map, u, v, columns ?? size, size, rounding, tolerance) && previous.RegionUnchanged(water)) return previous;
        return new(map, u, v, size, rounding, tolerance, previous, columns, water);
    }

    // SurfaceVersion can also advance because of an edit outside the visible patch.
    private bool RegionUnchanged(Func<Tile, Vector4?> water)
    {
        int first = key.Rounding == 0 ? 1 : 0;
        for (int i = first; i < heights.GetLength(0)-first; i++)
        for (int j = first; j < heights.GetLength(1)-first; j++)
            if (heights[i, j] != ExtendedHeight(key.Map, key.U + i - 1, key.V + j - 1, key.Rounding > 0)) return false;
        for (int i = 0; i < key.Columns; i++)
        for (int j = 0; j < key.Size; j++)
        {
            var tile = key.Map.GetTile(key.U + i, key.V + j);
            int k = i * key.Size + j;
            if (diagonals[k] != UsesWestEastDiagonal(key.Map, tile)
                || networks[k] != NetworkMask(key.Map, tile, key.Rounding > 0) || shores[k] != water?.Invoke(tile)) return false;
        }
        return true;
    }

    internal TerrainStudyMesh(TerrainMap map, int startU, int startV, int size, float rounding,
        float tolerance, TerrainStudyMesh previous = null, int? columns = null, Func<Tile, Vector4?> water = null)
    {
        int width = columns ?? size;
        key = (map, startU, startV, width, size, rounding, tolerance);
        if (previous?.key != key) previous = null;
        heights = new int[width + 3, size + 3];
        diagonals = new bool[width * size];
        shores = new Vector4?[width * size];
        for (int i = 0; i < width + 3; i++)
        for (int j = 0; j < size + 3; j++)
            heights[i, j] = ExtendedHeight(map, startU + i - 1, startV + j - 1, rounding > 0);

        networks = new int[width * size];
        for (int i = 0; i < width; i++)
        for (int j = 0; j < size; j++)
        {
            var tile = map.GetTile(startU + i, startV + j);
            int k = Tiles.Count;
            diagonals[k] = UsesWestEastDiagonal(map, tile);
            networks[k] = NetworkMask(map, tile, rounding > 0);
            shores[k] = water?.Invoke(tile);
            Patch patch;
            if (previous != null && previous.networks[k] == networks[k] && previous.shores[k] == shores[k]
                && previous.diagonals[k] == diagonals[k] && SameStencil(previous, i, j))
            {
                var cached = previous.Tiles[k];
                patch = cached;
            }
            else
            {
                patch = Build(tile, i, j, diagonals[k], networks[k], shores[k]);
                RebuiltTiles++;
            }
            Tiles.Add(patch);
            TriangleCount += patch.Faces.Length;
        }
    }

    private static bool UsesWestEastDiagonal(TerrainMap map, Tile tile) =>
        !map.HasTransportSurfaces ? map.UseTileDiagonalWE(tile) : map.UseTileDiagonalWE(tile, map.GetTileSurface(tile));

    // Transport tiles in the 3×3 block around the tile that fix the tangents at the patch corners. On the rounded
    // relief only a railway does; roads and trails lie on the hill as it is.
    private static int NetworkMask(TerrainMap map, Tile tile, bool curved)
    {
        if (!map.HasTransportSurfaces && map.SkidTrailCount == 0) return 0;
        int u = tile.W.U, v = tile.W.V, mask = 0;
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++)
            if (map.CheckTile(u + dx, v + dy) && map.GetTile(u + dx, v + dy).Id is var id && (curved ? map.IsRail(id) : map.HasTransportDeck(id))) mask |= 1 << ((dx + 1) * 3 + dy + 1);
        return mask;
    }

    private bool SameStencil(TerrainStudyMesh previous, int i, int j)
    {
        int first = key.Rounding == 0 ? 1 : 0, end = key.Rounding == 0 ? 3 : 4;
        for (int u = first; u < end; u++)
        for (int v = first; v < end; v++)
            if (heights[i + u, j + v] != previous.heights[i + u, j + v]) return false;
        return true;
    }

    // Continue the last grade at a map boundary so even the end of a straight ramp stays planar.
    private static int ExtendedHeight(TerrainMap map, int u, int v, bool curved)
    {
        int x = Math.Clamp(u, 0, map.Settings.TileColumns), y = Math.Clamp(v, 0, map.Settings.TileRows);
        int Row(int row)
        {
            int z = Height(map.GetNode(x, row));
            return u == x ? z : 2 * z - Height(map.GetNode(2 * x - u, row));
        }
        int Height(Node node) => curved ? map.LandSurfaceZ(node) : map.RoadSurfaceZ(node);
        return v == y ? Row(y) : 2 * Row(y) - Row(2 * y - v);
    }

    private Patch Build(Tile tile, int i, int j, bool we, int network, Vector4? shore)
    {
        float w = heights[i+1,j+1], s = heights[i+2,j+1], e = heights[i+2,j+2], n = heights[i+1,j+2];
        bool deck = (network & (1 << 4)) != 0; // Centre of the 3×3 mask.
        bool flat = w == s && w == e && w == n;
        bool warpedTrail = deck && w+e != s+n;
        if (key.Rounding == 0 || flat || (!warpedTrail && (deck || PlaneContinues())))
        {
            var p = new[] { P(tile.W,w), P(tile.N,n), P(tile.S,s), P(tile.E,e) };
            var tris = we ? SquareWE : SquareNS;
            var light = flat ? FlatLight : new float[6];
            if (!flat)
                for (int f = 0; f < tris.Length; f++)
                {
                    var (a,b,c) = tris[f];
                    Array.Fill(light, TileShading.Intensity(Vector3.Cross(p[b]-p[a], p[c]-p[a]).Normalized()), f*3, 3);
                }
            return new(tile.Id, p, tris, SquareEdges, light, Array.Empty<Vector3>());
        }
        static Vector3 P(Node node, float height) => new(node.xPos, node.yPos, height);

        var surface = new RoundedLandPatch(heights, i, j, network);
        var samples = new Vector3[Count];
        var sampleNormals = new Vector3[Count];
        float width = tile.S.xPos - tile.W.xPos, depth = tile.N.yPos - tile.W.yPos;
        for (int x = 0; x < Side; x++)
        for (int y = 0; y < Side; y++)
        {
            float u = x / (float)Steps, v = y / (float)Steps;
            var smooth = surface.Evaluate(u, v);
            float blend = key.Rounding;
            var grade = Planar(u,v);
            float z = grade.X + blend * (smooth.X - grade.X);
            float zx = grade.Y + blend*(smooth.Y-grade.Y);
            float zy = grade.Z + blend*(smooth.Z-grade.Z);
            if (warpedTrail) {
                // Skid trail wheels follow the transport network's bilinear driving surface.
                z = Bilinear(w,s,e,n,u,v);
                zx = (s-w)*(1-v)+(e-n)*v;
                zy = (n-w)*(1-u)+(e-s)*u;
            }
            int k = x*Side+y;
            samples[k] = new(tile.W.xPos + width*u, tile.W.yPos + depth*v, z);
            sampleNormals[k] = new Vector3(-zx / width, -zy / depth, 1).Normalized();
        }

        Vector3 Planar(float u, float v)
        {
            float dx, dy, start;
            if (we && u >= v) { start = w; dx = s-w; dy = e-s; }
            else if (we) { start = w; dx = e-n; dy = n-w; }
            else if (u+v <= 1) { start = w; dx = s-w; dy = n-w; }
            else { start = s+n-e; dx = e-n; dy = e-s; }
            return new(start + u*dx + v*dy, dx, dy);
        }
        static float Bilinear(float a, float b, float c, float d, float u, float v) =>
            (1-v)*(a+(b-a)*u) + v*(d+(c-d)*u);
        var faces = new List<Face>();
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var indices = new int[Count];
        Array.Fill(indices, -1);
        var profile = surface.Direction;
        if (!warpedTrail && profile != RoundedLandPatch.Profile.General) RefineStrip(0,Steps);
        else if (we) { Refine(0, Corner, Last); Refine(0, Last, Steps); }
        else { Refine(0, Corner, Steps); Refine(Steps, Corner, Last); }

        var edges = new[] { Edge(0, Side), Edge(Corner, 1), Edge(Steps, Side), Edge(0, 1) };
        var faceLight = new float[faces.Count * 3];
        for (int f = 0; f < faces.Count; f++)
        {
            var (a,b,c) = faces[f];
            faceLight[3*f] = TileShading.Intensity(normals[a]); faceLight[3*f + 1] = TileShading.Intensity(normals[b]); faceLight[3*f + 2] = TileShading.Intensity(normals[c]);
        }
        return new(tile.Id, vertices.ToArray(), faces.ToArray(), edges, faceLight, normals.ToArray());

        bool PlaneContinues()
        {
            if (w+e != s+n) return false;
            float dx = s-w, dy = n-w;
            for (int u = 0; u < 4; u++)
            for (int v = 0; v < 4; v++)
                if (heights[i+u, j+v] != w + (u-1)*dx + (v-1)*dy) return false;
            return true;
        }

        int[] Edge(int start, int stride)
        {
            var result = new List<int>(Side);
            for (int k = 0; k < Side; k++)
                if (indices[start + k * stride] >= 0) result.Add(indices[start + k * stride]);
            return result.ToArray();
        }

        int Index(int p)
        {
            if (indices[p] >= 0) return indices[p];
            indices[p] = vertices.Count;
            vertices.Add(samples[p]);
            normals.Add(sampleNormals[p]);
            return indices[p];
        }

        // Join corresponding samples on opposite tile edges. A triangle never
        // spans several curved cross-sections, so light and elevation stay constant
        // along the crest. Use the same error test as the adjacent ordinary tile.
        void RefineStrip(int start,int end)
        {
            var (a,b) = Section(start);
            var (c,d) = Section(end);
            int cut = SplitEdge(a,c);
            if (cut >= 0) {
                int middle = start + Math.Max(Math.Abs(cut/Side-a/Side),Math.Abs(cut%Side-a%Side));
                RefineStrip(start,middle); RefineStrip(middle,end);
                return;
            }
            AddFace(a,b,c); AddFace(b,d,c);
        }

        (int,int) Section(int k)
        {
            return profile == RoundedLandPatch.Profile.X ? (Side*k,Side*k+Steps) : (k,Corner+k);
        }

        void AddFace(int a,int b,int c)
        {
            int winding = Cross(a,b,c);
            if (winding > 0) faces.Add(new(Index(a),Index(b),Index(c)));
            else if (winding < 0) faces.Add(new(Index(a),Index(c),Index(b)));
        }

        // A shared edge is split solely from its own samples, in canonical order on both
        // tiles. An interior residual introduces an interior vertex without splitting a neighbour.
        void Refine(int a, int b, int c)
        {
            int ab = SplitEdge(a, b), bc = SplitEdge(b, c), ca = SplitEdge(c, a);
            if (ab >= 0 && bc >= 0 && ca >= 0)
            {
                Refine(a, ab, ca); Refine(ab, b, bc); Refine(ca, bc, c); Refine(ab, bc, ca);
                return;
            }
            if (ab >= 0 && bc >= 0) { TwoEdges(a, b, c, ab, bc); return; }
            if (bc >= 0 && ca >= 0) { TwoEdges(b, c, a, bc, ca); return; }
            if (ca >= 0 && ab >= 0) { TwoEdges(c, a, b, ca, ab); return; }
            if (ab >= 0) { Refine(a, ab, c); Refine(ab, b, c); return; }
            if (bc >= 0) { Refine(b, bc, a); Refine(bc, c, a); return; }
            if (ca >= 0) { Refine(c, ca, b); Refine(ca, a, b); return; }
            int area = Cross(a, b, c);
            float worst = 1;
            int insert = -1;
            for (int p = 0; area > 2 && p < Count; p++)
            {
                int wa = Cross(b, c, p), wb = Cross(c, a, p), wc = area - wa - wb;
                if (wa <= 0 || wb <= 0 || wc <= 0) continue;
                float z = (wa * samples[a].Z + wb * samples[b].Z + wc * samples[c].Z) / area;
                float error = Excess(p, z, true);
                if (error > worst) { worst = error; insert = p; }
            }
            if (insert >= 0) { Refine(a,b,insert); Refine(b,c,insert); Refine(c,a,insert); }
            else faces.Add(new(Index(a), Index(b), Index(c)));
        }

        // Connect the two marked edges first, then use the shorter diagonal in the remaining quad.
        void TwoEdges(int a, int b, int c, int ab, int bc)
        {
            Refine(ab, b, bc);
            if ((samples[a].Xy - samples[bc].Xy).LengthSquared <= (samples[ab].Xy - samples[c].Xy).LengthSquared)
            { Refine(a, ab, bc); Refine(a, bc, c); }
            else { Refine(a, ab, c); Refine(ab, bc, c); }
        }

        int SplitEdge(int a, int b)
        {
            if (b < a) (a,b) = (b,a);
            int dx = b/Side - a/Side, dy = b%Side - a%Side;
            int span = Math.Max(dx, Math.Abs(dy));
            // A tile side is shared with a neighbour that may hold no water, so only the height decides there.
            bool inner = !(dx == 0 && a/Side % Steps == 0) && !(dy == 0 && a%Side % Steps == 0);
            float worst = 1;
            int split = -1;
            for (int n = 1; n < span; n++)
            {
                if (dx*n % span != 0 || dy*n % span != 0) continue;
                int p = a + Side*(dx*n/span) + dy*n/span;
                float z = samples[a].Z + (samples[b].Z - samples[a].Z) * n / span;
                float error = Excess(p, z, inner);
                if (error > worst) { worst = error; split = p; }
            }
            if (split >= 0 && dx % 2 == 0 && dy % 2 == 0) return (a + b) / 2;
            return split;
        }
        // Height error in tolerances. The shoreline is a contour of the bed, and on a gentle bank a small
        // height error moves it far sideways: near the water line the bed follows the lattice closely.
        float Excess(int p, float z, bool water)
        {
            float error = Math.Abs(samples[p].Z - z) / key.Tolerance;
            if (!water || shore is not Vector4 l) return error;
            float u = p / Side / (float)Steps, v = p % Side / (float)Steps;
            float south = l.X + u*(l.Y-l.X), north = l.W + u*(l.Z-l.W), level = south + v*(north-south);
            bool near = Math.Abs(samples[p].Z - level) < 4 * key.Tolerance || (samples[p].Z < level) != (z < level);
            return near ? 20 * error : error;
        }
        static int Cross(int a, int b, int c) =>
            (b/Side - a/Side)*(c%Side - a%Side) - (b%Side - a%Side)*(c/Side - a/Side);
    }

}
