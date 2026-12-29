using System;
using System.Collections.Generic;
using System.Drawing;
using OpenTK.Mathematics;

namespace ForesTycoon;

partial class Terrain
{
    // Both the full estate and inspection views use the same render and picking geometry.
    private sealed class ReliefChunk : IDisposable
    {
        internal TerrainStudyMesh Mesh;
        internal ulong MapRevision, SurfaceRevision, NavigationRevision;
        internal float Tolerance;
        internal bool Curved;
        internal float[] WaterDepths;
        internal readonly Dictionary<int, ShoreWaterMesh> Water = new();
        internal readonly VertexBuffer Land = new(PrimitiveTopology.Triangles);
        internal readonly VertexBuffer Grid = new(PrimitiveTopology.Lines);
        internal readonly VertexBuffer Sides = new(PrimitiveTopology.Triangles);
        public void Dispose() { Land.Dispose(); Grid.Dispose(); Sides.Dispose(); }
    }
    private readonly Dictionary<TerrainChunk, ReliefChunk> reliefChunks = new();
    private readonly List<TerrainChunk> dropRelief = new();
    internal bool HasReliefGeometry => reliefChunks.Count != 0;
    internal bool CurvedEstate { get; private set; }
    private readonly Dictionary<int, TerrainStudyMesh.Patch> contactPatches = new();
    private (ulong Surface, ulong Navigation) contactVersion;

    internal void SetCurvedEstate(bool enabled)
    {
        if (CurvedEstate != enabled) SimulationWork.Complete(SetCurvedEstateWork(enabled));
    }

    internal IEnumerable<int> SetCurvedEstateWork(bool enabled)
    {
        if (CurvedEstate == enabled) yield break;
        CurvedEstate = enabled;
        ReleaseRelief();
        contactPatches.Clear();
        // Keep the resident forest on screen while the regular streaming queue re-anchors its roots.
        // Cancelling the in-flight builder prevents a mixture of two ground generations in a chunk.
        CancelForestBuild();
        foreach (var g in individualForestChunks.Values) g.TerrainVersion = ulong.MaxValue;
        fogSources.Clear();
        fogSourceOrder.Clear();
        foreach (var g in trailGeometry.Values) g.Ready = false;
        foreach (int unit in DisposePlantationsWork()) yield return unit;
        foreach (var g in staticTerrain.Values) g.DecorVersion = ulong.MaxValue;
        skirtDirty = true;
    }

    // Keep roots, ground contacts and the shadow caster on the same adaptive surface at every zoom.
    // The full estate uses a fixed world-space error; inspection can vary it with screen scale.
    private float EstateTolerance => tileSizeM * .022f;
    internal void PrepareEstateRelief(bool trim) => PrepareRelief(true, 0, trim, EstateTolerance);

    private TerrainStudyMesh.Patch ContactPatch(Tile tile)
    {
        if (reliefChunks.TryGetValue(chunkIndex.GetByTile(tile.Id), out var c) && c.Curved &&
            c.Mesh != null && c.MapRevision == map.SurfaceVersion && c.NavigationRevision == map.NavigationVersion && c.Tolerance == EstateTolerance)
            return c.Mesh.At(tile);
        // Off-camera forest streaming, rim samples and props crossing a chunk boundary.
        var version = (map.SurfaceVersion, map.NavigationVersion);
        if (contactVersion != version || contactPatches.Count >= 256) {
            contactPatches.Clear();
            contactVersion = version;
        }
        if (!contactPatches.TryGetValue(tile.Id, out var patch))
            contactPatches[tile.Id] = patch = new TerrainStudyMesh(map, tile.W.U, tile.W.V, 1, 1, EstateTolerance).Tiles[0];
        return patch;
    }

    internal bool TryGetVisualGround(double x, double y, out float z, bool driving = false)
    {
        if (!CurvedEstate) return map.TryGetSurfaceZ(x, y, out z);
        if (!map.TryGetTileCoordinates(x, y, out int u, out int v, out double fx, out double fy)) { z = 0; return false; }
        var tile = map.GetTile(u, v);
        if (driving && map.IsRoadTile(tile.Id) && map.HasRailBed(tile.Id)) return map.TryGetDrivingSurfaceZ(x, y, out z);
        z = TerrainStudyMesh.HeightAt(ContactPatch(tile), tile.W.xPos + (float)fx*tileSizeH, tile.W.yPos + (float)fy*tileSizeV);
        if (driving && map.IsRoadTile(tile.Id)) z += DrapeLift;
        return true;
    }

    internal bool TryGetVisualDrivingSurface(double x, double y, out float z) =>
        CurvedEstate ? TryGetVisualGround(x, y, out z, driving: true) : map.TryGetDrivingSurfaceZ(x, y, out z);

    private void ContactPoint(Tile tile, float u, float v, out float x, out float y, out float z)
    {
        if (!CurvedEstate) {
            var point = map.GroundPoint(tile,u,v);
            x = point.X; y = point.Y; z = point.Z;
            return;
        }
        x = tile.W.xPos+tileSizeH*u;
        y = tile.W.yPos+tileSizeV*v;
        if (u >= 0 && u <= 1 && v >= 0 && v <= 1)
            z = TerrainStudyMesh.HeightAt(ContactPatch(tile), x, y);
        else if (!TryGetVisualGround(x, y, out z)) SurfacePoint(tile,u,v,out x,out y,out z);
    }

    // Between two samples a rounded crest rises above the chord of the pieces laid on it.
    private float DrapeLift => tileSizeM * .02f;

    /// <summary>Lays what <paramref name="emit"/> draws on the flat tile W S E N over the rounded ground, its lifts
    /// included unless it is the carriageway itself (<paramref name="surface"/>).</summary>
    private void Draped(Tile tile, Vector3 W, Vector3 S, Vector3 E, Vector3 N, Action emit, bool surface = false)
    {
        if (!CurvedEstate || map.IsRail(tile.Id)) { emit(); return; }
        var patch = ContactPatch(tile);
        DynamicPrimitiveBatch.Warped(emit, p => {
            float u = (p.X - W.X) / tileSizeH, v = (p.Y - W.Y) / tileSizeV;
            return new(p.X, p.Y, TerrainStudyMesh.LatticeHeight(patch, u, v) + DrapeLift + (surface ? 0 : p.Z - TileUV(W, S, E, N, u, v).Z));
        }, patch.Normals.Length == 0 ? float.PositiveInfinity : Math.Min(tileSizeH, tileSizeV) / 8f);
    }

    internal void ReleaseRelief()
    {
        foreach (var c in reliefChunks.Values) c.Dispose();
        reliefChunks.Clear();
    }

    private Vector4? RestingWater(Tile tile) => HasDynamicWater(tile) ? WaterLevels(tile)
        : CanRenderFallbackRiver(tile) ? new Vector4(tile.Low*tileSizeM+RiverWaterHeight) : null;

    private void PrepareRelief(bool curved, float pixelsPerUnit, bool trim = true, float? worldTolerance = null)
    {
        // All visible chunks use the same error tier, including both sides of their shared edges.
        float tolerance = worldTolerance ?? (curved ? Math.Max(EstateTolerance,
            MathF.Pow(2, MathF.Floor(MathF.Log2(.75f / Math.Max(.01f, pixelsPerUnit))))) : 0);
        if (trim) {
            dropRelief.Clear();
            foreach (var c in reliefChunks.Keys)
                if (!visibleChunkSet.Contains(c)) dropRelief.Add(c);
            foreach (var c in dropRelief) { reliefChunks[c].Dispose(); reliefChunks.Remove(c); }
        }

        foreach (var chunk in visibleChunks)
        {
            if (!reliefChunks.TryGetValue(chunk, out var cached)) reliefChunks.Add(chunk, cached = new());
            if (cached.Mesh != null && cached.MapRevision == map.SurfaceVersion && cached.SurfaceRevision == chunk.SurfaceVersion
                && cached.NavigationRevision == map.NavigationVersion && cached.Tolerance == tolerance && cached.Curved == curved
                && (!curved || ReferenceEquals(cached.WaterDepths,nodeWaterDepth))) continue;
            Tile first = tiles[chunk.TileIds[0]], last = tiles[chunk.TileIds[^1]];
            var mesh = TerrainStudyMesh.Refresh(map, first.W.U, first.W.V, last.W.V-first.W.V+1,
                curved ? 1 : 0, tolerance, cached.Mesh, last.W.U-first.W.U+1, curved ? RestingWater : null);
            bool waterChanged = false;
            if (curved && (mesh != cached.Mesh || !ReferenceEquals(cached.WaterDepths,nodeWaterDepth))) {
                foreach (var patch in mesh.Tiles) {
                    var tile = tiles[patch.TileId];
                    if (RestingWater(tile) is not Vector4 levels) { waterChanged |= cached.Water.Remove(tile.Id); continue; }
                    if (cached.Water.TryGetValue(tile.Id,out var previous) && previous.Bed == patch && previous.Levels == levels) continue;
                    float deep = data.IsBorderTile(tile) ? float.PositiveInfinity : MinimumWaterDepth+1.35f;
                    cached.Water[tile.Id] = new ShoreWaterMesh(patch,tile,levels,deep);
                    waterChanged = true;
                }
                cached.WaterDepths = nodeWaterDepth;
            }
            if (mesh != cached.Mesh || cached.SurfaceRevision != chunk.SurfaceVersion || waterChanged)
                UploadRelief(cached, mesh, curved);
            if (CurvedEstate && cached.Mesh != null && mesh != cached.Mesh) {
                chunk.MarkDirty(ChunkDirtyFlags.Props);
                if (staticTerrain.TryGetValue(chunk, out var decor)) { decor.DecorVersion = ulong.MaxValue; decor.HerbsMayLag = true; }
                if (first.W.U == 0 || first.W.V == 0 || last.E.U == settings.TileColumns || last.E.V == settings.TileRows) skirtDirty = true;
            }
            cached.Mesh = mesh;
            cached.MapRevision = map.SurfaceVersion;
            cached.NavigationRevision = map.NavigationVersion;
            cached.SurfaceRevision = chunk.SurfaceVersion;
            cached.Tolerance = tolerance;
            cached.Curved = curved;
        }
    }

    internal void DrawReliefLand(bool raw = false)
    {
        foreach (var chunk in visibleChunks) reliefChunks[chunk].Land.DrawArray(useGeometryShader: !raw);
    }

    private void EmitReliefTile(Tile tile)
    {
        var patch = reliefChunks[chunkIndex.GetByTile(tile.Id)].Mesh.At(tile);
        foreach (var f in patch.Faces) {
            DynamicPrimitiveBatch.Vertex3(patch.Points[f.A]);
            DynamicPrimitiveBatch.Vertex3(patch.Points[f.B]);
            DynamicPrimitiveBatch.Vertex3(patch.Points[f.C]);
        }
    }

    private void UploadRelief(ReliefChunk target, TerrainStudyMesh mesh, bool curved)
    {
        var ground = new List<Vertex>(); var grid = new List<Vertex>(); var sides = new List<Vertex>();
        uint edgeInk = ColorToUInt(GridLineColor);
        foreach (var patch in mesh.Tiles)
        {
            var tile = tiles[patch.TileId];
            var p = patch.Points;
            bool road = Graded(tile.Id);
            var material = !map.HasTransportSurfaces ? TileSurfaceMaterial.Grass : GetTileSurfaceMaterial(tile);
            if (curved || (!road && !IsBank(tile)))
            {
                var w = CornerColor(tile.W); var s = CornerColor(tile.S); var e = CornerColor(tile.E); var n = CornerColor(tile.N);
                if (curved) { w = Contour(w, tile.W); s = Contour(s, tile.S); e = Contour(e, tile.E); n = Contour(n, tile.N); }
                // Exposed soil belongs to the verge facing the road. Paint it on the
                // rounded bank itself so material changes cannot alter the hill's silhouette.
                Vector4 bank = default;
                if (!road && material != TileSurfaceMaterial.Grass) {
                    int x = tile.W.U, y = tile.W.V;
                    bank = new(RoadAt(x,y-1),RoadAt(x+1,y),RoadAt(x,y+1),RoadAt(x-1,y));
                }
                bool raised = road && map.HasEarthwork(tile);
                for (int i = 0; i < patch.Faces.Length; i++)
                {
                    var (a,b,c) = patch.Faces[i];
                    Vector3 faceNormal = patch.Normals.Length == 0 ? Vector3.Cross(p[b]-p[a], p[c]-p[a]).Normalized() : default;
                    Add(a, 0); Add(b, 1); Add(c, 2);
                    void Add(int index, int corner)
                    {
                        var v = p[index];
                        float u = (v.X-tile.W.xPos)/tileSizeH, t = (v.Y-tile.W.yPos)/tileSizeV;
                        var colour = Mix(Mix(w,s,u), Mix(n,e,u),t);
                        if (raised) colour = RoadFoundationColor;
                        else if (bank != Vector4.Zero) {
                            float soil = Math.Max(Math.Max(bank.X*(1-t),bank.Z*t), Math.Max(bank.Y*u,bank.W*(1-u)));
                            colour = Mix(colour,RoadFoundationSlopeColor,.78f*soil*soil);
                        }
                        ground.Add(new(v, patch.Normals.Length == 0 ? faceNormal : patch.Normals[index],
                            ColorToUInt(Lit(colour, patch.Light[3*i+corner]))));
                    }
                }
            }

            var edges = GridEdges(tile, curved);
            if (curved && target.Water.TryGetValue(tile.Id,out var water)) {
                foreach (var dry in water.DryEdges) {
                    if ((edges & (RoadEdge)(1 << dry.Side)) == 0) continue;
                    var a = water.Points[dry.A]; var b = water.Points[dry.B];
                    grid.Add(new(a.Position-Vector3.UnitZ*a.Depth,Vector3.UnitZ,edgeInk));
                    grid.Add(new(b.Position-Vector3.UnitZ*b.Depth,Vector3.UnitZ,edgeInk));
                }
                edges = RoadEdge.None;
            }
            for (int side = 0; side < 4; side++)
            {
                bool rim = side switch { 0 => tile.W.V == 0, 1 => tile.E.U == settings.TileColumns,
                    2 => tile.E.V == settings.TileRows, _ => tile.W.U == 0 };
                bool line = (edges & (RoadEdge)(1 << side)) != 0;
                var edge = patch.Edges[side];
                for (int j = 1; j < edge.Length; j++)
                {
                    var a = p[edge[j-1]]; var b = p[edge[j]];
                    if (line) { grid.Add(new(a, Vector3.UnitZ, edgeInk)); grid.Add(new(b, Vector3.UnitZ, edgeInk)); }
                    if (!rim || CurvedEstate) continue;
                    if (side == 2 || side == 3) (a,b) = (b,a);
                    var ab = new Vector3(a.X,a.Y,PlinthBase); var bb = new Vector3(b.X,b.Y,PlinthBase);
                    var normal = Vector3.Cross(ab-a,bb-a).Normalized();
                    var va = new Vertex(a, normal, ColorToUInt(PlainEarth)); var vb = new Vertex(b, normal, va.Color);
                    var lowA = new Vertex(ab, normal, ColorToUInt(BedrockDeep)); var lowB = new Vertex(bb, normal, lowA.Color);
                    sides.Add(va); sides.Add(lowA); sides.Add(lowB); sides.Add(va); sides.Add(lowB); sides.Add(vb);
                }
            }
        }
        target.Land.SetData(ground.ToArray(), retainCpuCopy:false);
        target.Grid.SetData(grid.ToArray(), retainCpuCopy:false);
        target.Sides.SetData(sides.ToArray(), retainCpuCopy:false);
        float RoadAt(int u,int v) => checkTile(u,v) && Graded(getTileByCoords(u,v).Id) ? 1f : 0f;
        // The rounded relief has earthworks only along the railway.
        bool Graded(int id) => curved ? map.IsRail(id) : map.HasTransportSurface(id);
    }

    // Hollows gather water and read darker and lusher; crests dry out and catch the light. It gives the
    // rounded relief a painted form at any sun angle, from the four-neighbour Laplacian of the node levels.
    private Color Contour(Color colour, Node node)
    {
        int sum = 0, count = 0;
        Visit(-1, 0); Visit(1, 0); Visit(0, -1); Visit(0, 1);
        if (count == 0) return colour;
        // One level of step already reads as a full crest or foot.
        float t = Math.Clamp((node.W * count - sum) / (float)count * 4, -1, 1);
        float light = 1 + .08f * t;
        return Color.FromArgb(255, Byte(colour.R * light * (1 + .05f * t)), Byte(colour.G * light * (1 - .03f * t)),
            Byte(colour.B * light * (1 - .05f * t)));

        void Visit(int du, int dv)
        {
            int u = node.U + du, v = node.V + dv;
            if (u < 0 || v < 0 || u >= settings.NodeColumns || v >= settings.NodeRows) return;
            sum += map.GetNode(u, v).W; count++;
        }
    }

    internal void DrawRelief(RenderContext context, bool curved, bool grid)
    {
        var visuals = RenderDevice.Visuals;
        PrepareRelief(curved, context.PixelsPerWorldUnit);
        visuals.Kind = curved ? SurfaceKind.CurvedGround : SurfaceKind.Ground;
        foreach (var c in reliefChunks.Values) c.Land.DrawArray();
        visuals.Kind = SurfaceKind.Skirt;
        foreach (var c in reliefChunks.Values) c.Sides.DrawArray();
        visuals.Kind = SurfaceKind.Ground;
        if (!curved) DrawFoundationTerrainSurfaces();
        visuals.Kind = SurfaceKind.Water;
        DrawWater(context, grid, curved); DrawWaterWalls(context, curved); DrawRivers(context, grid, curved);
        visuals.Kind = SurfaceKind.Road;
        DrawRoadFoundations(curved);
        if (grid)
        {
            visuals.Kind = SurfaceKind.Plain;
            using var state = RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false);
            RenderDevice.UseScreenLineShader(DioramaScale.TileGridPixels, new Vector4(.10f,.15f,.05f,.55f), .0004f);
            foreach (var c in reliefChunks.Values) c.Grid.DrawArray(useGeometryShader:false);
        }
        using (RenderDevice.CreateStateScope().DepthWrite(false).PolygonOffset(-3, -4))
        {
            visuals.Kind = SurfaceKind.Road; DrawRoads();
            visuals.Kind = SurfaceKind.Plain;
            if (context.ShowTileHighlight)
            {
                var tile = map.HoveredTile;
                if (tile != null && reliefChunks.ContainsKey(chunkIndex.GetByTile(tile.Id)))
                {
                    using var tint = RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false);
                    DynamicPrimitiveBatch.Draw(PrimitiveTopology.Triangles, () => {
                        DynamicPrimitiveBatch.Color4(SelectionStyle.Fill(SelectionStyle.Amber, 64));
                        EmitReliefTile(tile);
                    });
                }
                else DrawHoveredTile();
            }
        }
        visuals.Kind = SurfaceKind.Plain;
        DrawParcelGround();
        if (context.ShowNodeMarker) DrawNodeMarker(context.NodeMarkerRadius);
    }

    internal bool PickRelief(Vector3 near, Vector3 far, out Vector3 hit)
    {
        var direction = far - near;
        float best = float.MaxValue;
        Tile owner = null;
        foreach (var (chunk,c) in reliefChunks)
        {
            if (!TerrainMap.SegmentIntersectsBox(near,direction,chunk.Min,chunk.Max)) continue;
            foreach (var patch in c.Mesh.Tiles)
            {
                var tile = tiles[patch.TileId];
                var min = new Vector3(tile.W.xPos, tile.W.yPos, chunk.Min.Z);
                var max = new Vector3(tile.E.xPos, tile.E.yPos, chunk.Max.Z);
                if (!TerrainMap.SegmentIntersectsBox(near, direction, min, max)) continue;
                foreach (var f in patch.Faces)
                {
                    if (TerrainMap.RayTriangle(near, direction, patch.Points[f.A], patch.Points[f.B], patch.Points[f.C], out float t) && t < best)
                    {
                        best = t;
                        owner = tile;
                    }
                }
            }
        }
        map.SetRenderedHover(owner);
        hit = owner != null ? near + direction*best : default;
        return owner != null;
    }
}
