using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>A straight trial formation between two tile centres. Both terrain generations use
/// the same designed grade; the cut and fill are measured against each generation's own faces.</summary>
internal sealed class RailAlignmentStudy
{
    internal readonly record struct Station(Vector3 Grade, float Ground, float LeftGround, float RightGround);
    internal readonly List<Station> Stations = new();
    internal readonly Vector2 HalfBed;
    internal readonly float GradePermille;
    internal float MaxCut { get; private set; }
    internal float MaxFill { get; private set; }
    internal bool CrossesInfrastructure { get; private set; }
    internal bool CrossesWater { get; private set; }

    internal RailAlignmentStudy(TerrainMap map, TerrainStudyMesh mesh, Tile from, Tile to, float offsetMetres)
    {
        var a = Endpoint(from);
        var b = Endpoint(to);
        Vector2 direction = b.Xy - a.Xy;
        if (direction.LengthSquared == 0) throw new ArgumentException("Distinct rail endpoints required.");
        float length = direction.Length;
        GradePermille = 1000 * (b.Z-a.Z) / length;
        HalfBed = new Vector2(-direction.Y, direction.X) / length *
            Math.Min(2 * WorldScale.MetresToWorld, .4f * Math.Min(map.TileWidth, map.TileHeight));
        var distances = new SortedSet<float> { 0, 1 };
        // A straight line on one triangle has linear height. Its extrema are at the ends or
        // at intersections with triangle edges. Include the centreline and both shoulders.
        foreach (var tile in mesh.Tiles)
        foreach (var face in tile.Faces) {
            Edge(tile.Points[face.A].Xy, tile.Points[face.B].Xy);
            Edge(tile.Points[face.B].Xy, tile.Points[face.C].Xy);
            Edge(tile.Points[face.C].Xy, tile.Points[face.A].Xy);
        }
        float previous = -1;
        foreach (float t in distances) {
            // Samples inside each interval also catch occupied tiles when the line runs on a seam.
            if (previous >= 0 && t-previous > 1e-5f) Sample((previous+t)*.5f);
            Sample(t);
            previous = t;
        }

        Vector3 Endpoint(Tile tile) => new((tile.W.xPos + tile.E.xPos)*.5f, (tile.W.yPos + tile.E.yPos)*.5f,
            (tile.W.zPos + tile.S.zPos + tile.E.zPos + tile.N.zPos)*.25f + offsetMetres*WorldScale.MetresToWorld);
        void Edge(Vector2 start, Vector2 end) {
            var edge = end-start;
            float den = Cross(direction,edge);
            if (Math.Abs(den) < 1e-7f) return;
            for (int side = -1; side <= 1; side++) {
                var delta = start-a.Xy-side*HalfBed;
                float t = Cross(delta,edge)/den, u = Cross(delta,direction)/den;
                if (t > 0 && t < 1 && u >= 0 && u <= 1) distances.Add(t);
            }
        }
        static float Cross(Vector2 u, Vector2 v) => u.X*v.Y-u.Y*v.X;
        void Sample(float t) {
            var grade = Vector3.Lerp(a,b,t);
            float Ground(Vector2 point) {
                if (!map.TryGetTileCoordinates(point.X,point.Y,out int u,out int v,out _,out _))
                    throw new InvalidOperationException("Rail sample outside terrain.");
                var tile = map.GetTile(u,v);
                CrossesInfrastructure |= map.IsNetworkTile(tile.Id) || map.IsBuildingTile(tile.Id);
                CrossesWater |= !map.IsDryForestFloor(tile.Id);
                float z = TerrainStudyMesh.HeightAt(mesh.At(tile),point.X,point.Y);
                MaxCut = Math.Max(MaxCut,(z-grade.Z)/WorldScale.MetresToWorld);
                MaxFill = Math.Max(MaxFill,(grade.Z-z)/WorldScale.MetresToWorld);
                return z;
            }
            Stations.Add(new(grade,Ground(grade.Xy),Ground(grade.Xy-HalfBed),Ground(grade.Xy+HalfBed)));
        }
    }
}
