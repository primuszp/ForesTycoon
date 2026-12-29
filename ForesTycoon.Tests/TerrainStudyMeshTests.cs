using OpenTK.Mathematics;

namespace ForesTycoon.Tests;

public class TerrainStudyMeshTests
{
    // Only rails grade themselves; a road follows the ground (RoadOnAPlanarSlopeFollowsTheGroundAndAvoidsEveryOtherTile).
    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    public void AGradedLineAndItsBanksMeetAcrossChunkBoundaries(float rounding)
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, v) => v <= 8 ? 5 : 4);
        var deck = map.GetTile(8,8);
        var bank = map.GetTile(8,9);
        TerrainStudyMesh Patch(Tile t, TerrainStudyMesh? previous = null) =>
            TerrainStudyMesh.Refresh(map, t.W.U, t.W.V, 1, rounding, .02f, previous);
        var before = Patch(bank);
        map.BuildRailBed([120,136,152]);
        var top = Patch(deck).At(deck);
        var slope = Patch(bank, before);
        Assert.NotSame(before, slope);
        float x = (deck.W.xPos + deck.S.xPos) / 2f;
        float level = 5 * map.TileSizeM, toe = 4 * map.TileSizeM;
        for (int i = 0; i <= 8; i++) {
            float edge = deck.N.xPos + (deck.E.xPos - deck.N.xPos) * i / 8f;
            Assert.Equal(level, TerrainStudyMesh.HeightAt(top, edge, deck.N.yPos), 4);
            Assert.Equal(level, TerrainStudyMesh.HeightAt(slope.At(bank), edge, bank.W.yPos), 4);
        }
        Assert.Equal(toe, TerrainStudyMesh.HeightAt(slope.At(bank), x, bank.N.yPos), 4);
        float y = (bank.W.yPos + bank.N.yPos) / 2f;
        float middle = TerrainStudyMesh.HeightAt(slope.At(bank), x, y);
        Assert.True(middle > toe && middle < level);
        using var terrain = new Terrain(map, deferGeometry: true);
        terrain.SetCurvedEstate(rounding > 0);
        Assert.Equal(middle, terrain.SelectionPoint(bank.Id, .5f, .5f).Z, 4);
    }

    private static TerrainStudyMesh Build(TerrainMap map, TerrainStudyMesh? previous = null) =>
        new(map, 0, 0, map.Settings.TileRows, .65f, .07f, previous);

    [Fact]
    public void BanksDoNotTiltNewOrExistingBuildingPads()
    {
        static TerrainMap Map() => new(TerrainSettings.Default.WithNodeSize(17, 42), (_, v) => v <= 8 ? 5 : 4);
        var map = Map();
        Assert.True(map.TryGetSawmillFootprint(137, out var pad, out _));
        map.SetBuildingFootprint(pad);
        Assert.Equal(136, map.FirstInvalidRailTile([136,152]));
        // A road follows the ground beside the pad instead of banking against it.
        Assert.NotEmpty(map.BuildRoadTilePath(136,152));
        Assert.False(map.HasEarthwork(map.Tiles[136]));
        map = Map();
        map.BuildRailBed([136,152]);
        Assert.False(map.TryGetSawmillFootprint(137, out _, out _));
    }

    [Fact]
    public void CurvedTilesKeepSharedCornersAndIdenticalAdaptiveEdgePolylines()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(10, 23));
        var fine = Build(map);
        int size = map.Settings.TileRows;
        for (int k = 0; k < fine.Tiles.Count; k++)
        {
            var tile = fine.Tiles[k];
            var cell = map.Tiles[k];
            Assert.Equal(cell.Id, tile.TileId);
            Assert.InRange(tile.Faces.Length, 2, 512);
            Assert.All(tile.Points, p => Assert.InRange(p.Z, (float)cell.Shape.Min * map.Settings.HeightScale,
                (float)cell.Shape.Max * map.Settings.HeightScale));
            foreach (var n in new[] { cell.W, cell.S, cell.N, cell.E })
                Assert.Contains(new Vector3(n.xPos, n.yPos, n.zPos), tile.Points);
            if (k % size < size - 1) Assert.Equal(Edge(tile, 2), Edge(fine.Tiles[k+1], 0));
            if (k / size < size - 1) Assert.Equal(Edge(tile, 1), Edge(fine.Tiles[k+size], 3));

            // Every interior edge has two incident faces, even when adjoining triangles use different resolutions.
            var uses = new Dictionary<(int, int), int>();
            float area = 0;
            foreach (var (a,b,c) in tile.Faces)
            {
                float twiceArea = Vector3.Cross(tile.Points[b] - tile.Points[a], tile.Points[c] - tile.Points[a]).Z;
                Assert.True(twiceArea > 0);
                area += twiceArea * .5f;
                Count(a,b); Count(b,c); Count(c,a);
            }
            Assert.Equal((float)map.Settings.TileWidth * map.Settings.TileHeight, area);
            foreach (var edge in tile.Edges)
                for (int j = 1; j < edge.Length; j++) Count(edge[j-1], edge[j]);
            Assert.All(uses.Values, n => Assert.Equal(2, n));
            void Count(int a, int b)
            {
                var key = (Math.Min(a,b), Math.Max(a,b));
                uses[key] = uses.GetValueOrDefault(key) + 1;
            }
        }
        static Vector3[] Edge(TerrainStudyMesh.Patch patch, int side) => patch.Edges[side].Select(i => patch.Points[i]).ToArray();
    }

    [Fact]
    public void StraightRidgesAndValleysKeepTheirProfileAlongTheContour()
    {
        foreach (var (dx,dy) in new[] { (1,0),(0,1),(1,1),(1,-1) })
        foreach (int relief in new[] { -1,1 })
        {
            var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17,42),(u,v) =>
                4 + relief*Math.Max(0,2-Math.Abs((u-8)*dx+(v-8)*dy)));
            foreach (float tolerance in new[] { .04f,.20f }) {
                var mesh = new TerrainStudyMesh(map,0,0,16,1,tolerance);
                foreach (float offset in new[] { 0f,.25f,.6f,1.3f }) {
                    float? reference = null;
                    for (int k=-24;k<=24;k++) {
                        float scale = dx*dx+dy*dy;
                        float u = 8+dx*offset/scale-dy*k/8f, v = 8+dy*offset/scale+dx*k/8f;
                        var tile = map.GetTile((int)u,(int)v);
                        float z = TerrainStudyMesh.HeightAt(mesh.At(tile), tile.W.xPos+(u-tile.W.U)*map.TileWidth,
                            tile.W.yPos+(v-tile.W.V)*map.TileHeight);
                        reference ??= z;
                        // Axial ridges are exact extrusions. A diagonal ridge is the shared C1 tensor surface
                        // (no crease at its tile edges), which undulates along the crest by at most 0.3 level.
                        float allowed = dx != 0 && dy != 0 ? .3f*map.Settings.HeightScale : 1e-4f;
                        Assert.InRange(Math.Abs(z-reference.Value),0,allowed);
                        if (offset == 0 && (dx == 0 || dy == 0)) Assert.Equal((float)(4+2*relief)*map.Settings.HeightScale,z,4);
                    }
                }
            }
        }
    }

    [Fact]
    public void TwoEditsBuildARoundedSummitWithASharedHorizontalTangent()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(9, 42), (_,_) => 3);
        var peak = map.GetNode(4,4);
        map.EditElevationAtNode(peak.Id,1,0,1);
        map.EditElevationAtNode(peak.Id,1,0,1);
        var mesh = new TerrainStudyMesh(map,0,0,8,1,.04f);
        foreach (var t in new[] {map.GetTile(3,3),map.GetTile(3,4),map.GetTile(4,3),map.GetTile(4,4)})
        {
            var patch = mesh.Tiles[t.Id];
            var summit = new Vector3(peak.xPos, peak.yPos, peak.zPos);
            int k = Array.IndexOf(patch.Points, summit);
            Assert.Equal(Vector3.UnitZ, patch.Normals[k]);
            // Measure the actual triangles on the two axial ridges, including the first chord of the silhouette.
            foreach (var edge in patch.Edges.Where(side => side.Contains(k)))
            {
                var next = patch.Points[edge[0] == k ? edge[1] : edge[^2]];
                float chord = (peak.zPos-next.Z) / (next-summit).Xy.Length;
                float classical = map.Settings.HeightScale / (float)map.Settings.TileWidth;
                Assert.InRange(chord, .01f, .6f * classical);
            }
        }
    }

    [Fact]
    public void SavedRaisedCarriagewayHasABankInTheFacetedReliefAndLiesOnTheRoundedLand()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(8, 24), (_,_) => 3);
        Assert.NotEmpty(map.BuildRoadTilePath(map.GetTile(2,3),map.GetTile(4,3)));
        // A saved road has its own designed elevation, independently of the ground below.
        var saved = map.Capture();
        map.Restore(saved with { RoadHeights = saved.RoadHeights.Select(h => h with { Height = 4 }).ToArray() });
        var road = map.GetTile(3,3);
        var foot = map.GetTile(3,2);
        foreach (float curvature in new[] { 0f,1f }) {
            var mesh = new TerrainStudyMesh(map,0,0,7,curvature,.04f);
            float x = (road.W.xPos+road.S.xPos)*.5f, y = road.W.yPos;
            float deck = curvature == 0 ? 8f : 6f;
            Assert.Equal(deck,TerrainStudyMesh.HeightAt(mesh.At(road),x,y));
            Assert.Equal(deck,TerrainStudyMesh.HeightAt(mesh.At(foot),x,y));
            Assert.Equal(6f,TerrainStudyMesh.HeightAt(mesh.At(foot),x,foot.W.yPos));
        }
    }

    [Fact]
    public void BuildingPadStaysLevelAndProtectsEveryNodeBesideACurvedHill()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(10, 42), (_,_) => 3);
        var hill = map.GetNode(4,4);
        map.EditElevationAtNode(hill.Id,1,0,1);
        map.EditElevationAtNode(hill.Id,1,0,1);
        Assert.False(map.TryGetSawmillFootprint(map.GetTile(3,3).Id,out _,out _));
        Assert.True(map.TryGetSawmillFootprint(map.GetTile(6,3).Id,out var pad,out var position));
        map.SetBuildingFootprint(pad);
        foreach (float curvature in new[] { 0f,1f }) {
            var mesh = new TerrainStudyMesh(map,0,0,9,curvature,.04f);
            foreach (int id in pad) {
                var cell = map.Tiles[id];
                Assert.All(mesh.At(cell).Points, p => Assert.Equal(position.Z,p.Z));
                foreach (var node in new[] { cell.W,cell.S,cell.E,cell.N })
                    Assert.False(map.TryPreviewElevationStep(node.Id,1,out _));
            }
        }
    }

    [Fact]
    public void RailGradeIsSharedAcrossGenerationsAndMeasuresEarthworkAtBothShoulders()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(9,42), (_,_) => 3);
        var a = map.GetTile(0,3); var b = map.GetTile(7,3);
        map.SetBuildingFootprint(new[] { a.Id });
        var peak = map.GetNode(4,4);
        map.EditElevationAtNode(peak.Id,1,0,1);
        map.EditElevationAtNode(peak.Id,1,0,1);
        foreach (float curvature in new[] { 0f,1f }) {
            var mesh = new TerrainStudyMesh(map,0,0,8,curvature,.04f);
            var rail = new RailAlignmentStudy(map,mesh,a,b,1.5f);
            Assert.Equal(0f,rail.GradePermille);
            Assert.True(rail.CrossesInfrastructure);
            Assert.InRange(rail.MaxFill,1.499f,1.501f);
            Assert.True(rail.MaxCut>0);
            Assert.All(rail.Stations, s => Assert.Equal(6+1.5f*WorldScale.MetresToWorld,s.Grade.Z,4));
            var reversed = new RailAlignmentStudy(map,mesh,b,a,1.5f);
            Assert.Equal(rail.MaxCut,reversed.MaxCut,3);
            Assert.Equal(rail.MaxFill,reversed.MaxFill,3);
            Assert.Contains(rail.Stations,s => s.RightGround > s.Ground+.01f);
        }
    }

    [Fact]
    public void RailSurveyReversesGradeOnAUniformRampWithoutCreatingEarthwork()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(6,23),(u,_) => 1+u);
        var a = map.GetTile(0,2); var b = map.GetTile(4,2);
        var mesh = new TerrainStudyMesh(map,0,0,5,1,.04f);
        var uphill = new RailAlignmentStudy(map,mesh,a,b,0);
        var downhill = new RailAlignmentStudy(map,mesh,b,a,0);
        Assert.Equal(1000f*map.TileSizeM/map.TileWidth,uphill.GradePermille,3);
        Assert.Equal(-uphill.GradePermille,downhill.GradePermille,3);
        Assert.InRange(uphill.MaxCut,0,.001f);
        Assert.InRange(uphill.MaxFill,0,.001f);
    }

    [Fact]
    public void RoadAndEarthworkHoldTheirGradeAndReleaseItAfterRemoval()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(9, 42), (_,v) => v is 1 or 2 ? 4 : 3);
        var original = Make(null);
        var start = map.GetTile(0,1); var end = map.GetTile(7,1);
        Assert.Equal(8, map.BuildRoadTilePath(start,end).Length);
        var withRoad = Make(original);
        var bank = map.GetTile(3,2);
        Assert.Equal(TileSurfaceMaterial.Foundation,map.GetTileSurfaceMaterial(bank));
        var road = map.GetTile(3,1);
        Assert.Equal(2,withRoad.At(road).Faces.Length);
        Assert.All(withRoad.At(road).Points, p => Assert.Equal(road.W.zPos,p.Z));
        Assert.True(withRoad.At(bank).Faces.Length > 2);
        Assert.Equal(original.At(bank).Points,withRoad.At(bank).Points);
        foreach (int i in withRoad.At(bank).Edges[0]) {
            var point = withRoad.At(bank).Points[i];
            Assert.Equal(point.Z,TerrainStudyMesh.HeightAt(withRoad.At(road),point.X,point.Y));
        }
        Assert.False(map.TryPreviewElevationStep(start.W.Id, 1, out _));
        Assert.Equal(8, map.RemoveRoadTilePath(start,end).Length);
        var restored = Make(withRoad);
        Assert.Equal(original.Tiles[bank.Id].Points,restored.Tiles[bank.Id].Points);
        Assert.Equal(original.TriangleCount,restored.TriangleCount);
        TerrainStudyMesh Make(TerrainStudyMesh? previous) => TerrainStudyMesh.Refresh(map,0,0,8,1,.04f,previous);
    }

    [Fact]
    public void WaterStopsAtTheRenderedBedAndKeepsOneSurfaceAcrossTheTileSeam()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(9,42),
            (u,v) => Math.Min(3,1+Math.Max(0,Math.Max(Math.Abs(u-4)-1,Math.Abs(v-4)))));
        var mesh = new TerrainStudyMesh(map,0,0,8,1,.04f);
        var tile = map.GetTile(3,4);
        var next = map.GetTile(4,4);
        float level = map.Hydrology.RestWaterLevel(tile.W);
        Assert.Equal(2.5f,level);
        var water = new ShoreWaterMesh(mesh.At(tile),tile,new(level));
        var adjacent = new ShoreWaterMesh(mesh.At(next),next,new(level));
        Assert.NotEmpty(water.DryEdges);
        Assert.NotEmpty(water.Triangles);
        foreach (int i in water.Triangles)
        {
            var sample = water.Points[i];
            var p = sample.Position;
            Assert.Equal(level,p.Z);
            Assert.InRange(Math.Abs(p.Z-TerrainStudyMesh.HeightAt(mesh.At(tile),p.X,p.Y)-sample.Depth),0,.0001f);
            Assert.True(sample.Depth >= 0);
        }
        Assert.Contains(water.Points,p => p.Depth == 0 && p.UV.Y > 0 && p.UV.Y < 1);
        var left = water.Edges.Where(e => e.Side == 1).Select(e => (water.Points[e.A].Position,water.Points[e.B].Position));
        var right = adjacent.Edges.Where(e => e.Side == 3).Select(e => (adjacent.Points[e.A].Position,adjacent.Points[e.B].Position));
        Assert.NotEmpty(left);
        Assert.Equal(left,right);
        Assert.True(mesh.At(tile).Faces.Length > 2);
        var deep = new ShoreWaterMesh(mesh.At(tile),tile,new(12),1.4f);
        Assert.Equal(4,deep.Points.Length);
        Assert.Equal(6,deep.Triangles.Length);
    }

    [Fact]
    public void FlatAndConstantGradeUseTwoTrianglesIncludingMapBoundaries()
    {
        var settings = TerrainSettings.Default.WithNodeSize(7, 42);
        foreach (bool ramp in new[] { false, true })
        {
            var map = new TerrainMap(settings, (x, _) => ramp ? x : 2);
            var mesh = Build(map);
            Assert.All(mesh.Tiles, t => { Assert.Equal(2, t.Faces.Length); Assert.Equal(4, t.Points.Length); });
            Assert.Equal(72, mesh.TriangleCount);
        }
    }

    [Fact]
    public void TerraceHasRoundedShoulderAndLevelBuildableTop()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(6, 12), (u, _) => 2 + Math.Min(u, 2));
        var mesh = Build(map);
        var ramp = mesh.Tiles[6];
        var corner = map.Tiles[6].W;
        Assert.Contains(ramp.Points, p => p.Z > corner.zPos + (p.X - corner.xPos) * map.Settings.HeightScale / map.Settings.TileWidth + .05f);
        Assert.Equal(2, mesh.Tiles[11].Faces.Length);
        Assert.All(mesh.Tiles[11].Points, p => Assert.Equal(8f, p.Z));
        Assert.All(new TerrainStudyMesh(map, 0, 0, 5, 0, .07f).Tiles, t => Assert.Equal(2, t.Faces.Length));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void CornerEditsMatchPreviewCascadeAndOnlyRebuildTheirNeighbourhood(int direction)
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 7), (_, _) => 3);
        var original = Build(map);
        var mutable = original;
        var center = map.GetNode(8, 8);
        for (int edit = 0; edit < 2; edit++)
        {
            var old = map.Nodes.Select(n => n.W).ToArray();
            Assert.True(map.TryPreviewElevationStep(center.Id, direction, out var planned));
            Assert.Equal(edit == 0 ? 1 : 5, planned.Count);
            Assert.Equal(old, map.Nodes.Select(n => n.W));
            var changed = map.EditElevationAtNode(center.Id, direction, 0, 1);
            Assert.Equal(edit == 0 ? 4 : 12, changed.Length);
            foreach (var n in map.Nodes) Assert.Equal(planned.GetValueOrDefault(n.Id, old[n.Id]), n.W);
            var next = Build(map, mutable);
            Assert.InRange(next.RebuiltTiles, 4, 36);
            Assert.Same(original.Tiles[0].Faces, next.Tiles[0].Faces);
            var fresh = Build(map);
            Assert.Equal(fresh.TriangleCount, next.TriangleCount);
            for (int i = 0; i < next.Tiles.Count; i++)
            {
                Assert.Equal(fresh.Tiles[i].Faces, next.Tiles[i].Faces);
                Assert.Equal(fresh.Tiles[i].Light, next.Tiles[i].Light);
            }
            mutable = next;
        }
    }

    [Fact]
    public void RemoteEditsReuseTheWholePatchWhileChangesJustOutsideItsEdgeRebuildTheHalo()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(25, 2), (_, _) => 2);
        var mesh = BuildPatch(null);
        map.EditElevationAtNode(map.GetNode(18,18).Id, 1, 0, 1);
        Assert.Same(mesh, BuildPatch(mesh));
        map.EditElevationAtNode(map.GetNode(7,9).Id, 1, 0, 1);
        var updated = BuildPatch(mesh);
        Assert.NotSame(mesh, updated);
        Assert.InRange(updated.RebuiltTiles, 1, 4);
        TerrainStudyMesh BuildPatch(TerrainStudyMesh? previous) =>
            TerrainStudyMesh.Refresh(map, 8, 8, 5, .65f, .07f, previous);
    }

    [Fact]
    public void PreviewRefusesLimitsAndBlockedCascadeWithoutTouchingHeights()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(8, 7), (_, _) => 0);
        int id = map.GetNode(3,3).Id;
        Assert.False(map.TryPreviewElevationStep(id, -1, out var denied));
        Assert.Empty(denied);
        map.EditElevationAtNode(id, 1, 0, 1);
        map.GroundReserved = tile => tile == map.GetTile(4,3).Id;
        Assert.False(map.TryPreviewElevationStep(id, 1, out denied));
        Assert.Empty(denied);
        Assert.Empty(map.EditElevationAtNode(id, 1, 0, 1));
        Assert.Equal(1, map.Nodes[id].W);
    }

    [Fact]
    public void WaterRefinesTheShoreInsideTilesButKeepsTheirSharedEdges()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(12, 23), (u, v) => u >= 4 && u <= 7 && v >= 4 && v <= 7 ? 2 : 3);
        var level = new Vector4(2.25f * map.Settings.HeightScale);
        float tolerance = map.Settings.TileWidth * .022f;
        var dry = new TerrainStudyMesh(map, 0, 0, 11, 1, tolerance);
        var wet = new TerrainStudyMesh(map, 0, 0, 11, 1, tolerance, water: _ => level);
        int Shore(TerrainStudyMesh mesh) => mesh.Tiles.Sum(p =>
            new ShoreWaterMesh(p, map.Tiles[p.TileId], level).Points.Count(s => s.Depth == 0));

        Assert.True(Shore(wet) > 1.5 * Shore(dry));
        for (int k = 0; k < dry.Tiles.Count; k++)
            for (int side = 0; side < 4; side++)
                Assert.Equal(dry.Tiles[k].Edges[side].Select(i => dry.Tiles[k].Points[i]),
                    wet.Tiles[k].Edges[side].Select(i => wet.Tiles[k].Points[i]));
    }
}
