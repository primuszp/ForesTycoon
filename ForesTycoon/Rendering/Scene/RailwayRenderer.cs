using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using OpenTK.Mathematics;
using static ForesTycoon.VehicleCargoGeometry;

namespace ForesTycoon;

/// <summary>Shared by the estate, its shadow pass and the editor's live scene.</summary>
internal sealed class RailwayRenderer : IDisposable
{
    // Per line: the route the train runs and its stations. The track itself is one mesh for the whole network.
    private readonly List<(int[] Tiles, RailwayTrack Track, VertexBuffer Stations)> tracks = new();
    private VertexBuffer network;
    private (ulong Surface, ulong Navigation, bool Curved, bool Shed) revision;
    private RailCar engine, wagon, ownEngine, ownWagon;
    private ImportedSceneAsset shed;
    private readonly HashSet<int> crossings = new();
    private bool tried;
    private static readonly Color Iron = Color.FromArgb(51, 56, 58);

    internal void Draw(Terrain terrain, ForestryLogistics logistics, GraphicsSettings settings, double seconds = 0)
    {
        int count = logistics.Railways.Count + logistics.UnfinishedTracks.Count;
        if (count == 0 && tracks.Count == 0) return;
        bool textured = settings.Enhanced && settings.Textures;
        if (textured && !tried)
        {
            engine = Bought("locomotive_002.glb");
            wagon = Bought("train_platform_003.glb");
            shed = WorldContentRenderer.LoadLocal("building_004.glb", .61f);
            tried = true;
        }
        bool showShed = textured && shed != null;
        var current = (terrain.Map.SurfaceVersion, terrain.Map.NavigationVersion, terrain.CurvedEstate, showShed);
        if (revision != current || count < tracks.Count) ClearTracks();
        revision = current;
        int i = -1;
        foreach (var line in logistics.AllTracks)
        {
            i++;
            if (i < tracks.Count && tracks[i].Tiles != line.Tiles) ClearTracks(i);
            if (i < tracks.Count) continue;
            var path = new RailwayTrack(terrain, line.Tiles);
            tracks.Add((line.Tiles, path, Upload(path.Geometry(!showShed, line.From >= 0, line.To >= 0))));
        }
        if (network == null && tracks.Count > 0) network = Upload(NetworkGeometry(terrain, tracks.ConvertAll(t => t.Tiles)));
        network?.DrawArray();
        i = -1;
        crossings.Clear();
        foreach (var line in logistics.AllTracks)
        {
            var (_, track, stations) = tracks[++i];
            for (int t = 0; t < line.Tiles.Length; t++)
                if (terrain.Map.IsRoadTile(line.Tiles[t]) && crossings.Add(line.Tiles[t]))
                    Barriers(track.Crossing(t), logistics.BarrierClosure(line.Tiles[t]), seconds, terrain.TileWidth);
            stations?.DrawArray();
            if (showShed && line.From >= 0) shed.Draw(Matrix4.CreateScale(1, 1, 1.65f) * track.Shed, settings);
            if (!line.Complete) continue;
            var (front, rear) = track.Train(line.Position);
            if (RenderDevice.Visuals?.ShadowPass != true && !RenderDevice.Visibility.SphereVisible(
                (front.Body.Row3.Xyz + rear.Body.Row3.Xyz) * .5f, terrain.TileWidth * 1.15f)) continue;

            ((textured ? engine : null) ?? (ownEngine ??= Own("rail-engine"))).Draw(front, settings);
            ((textured ? wagon : null) ?? (ownWagon ??= Own("rail-wagon"))).Draw(rear, settings);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
            {
                Couple(front.Body, rear.Body);
                Timber(rear.Body, line.Cargo / RailLine.Capacity, line.Grades.Total.MeanDiameter);
            });
        }
    }

    private static readonly Matrix4 Axis = Matrix4.CreateRotationX(MathF.PI / 2);
    private static RailCar Own(string model) => new(ModelParts.PathOf(model), Axis);

    // The bought cars are 5.17 hundredths of a tile to the metre, widened so that their wheels stand on the game's rails.
    private static RailCar Bought(string file)
    {
        string path = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Licensed", file);
        if (!System.IO.File.Exists(path)) return null;
        try { return new(path, Axis * Matrix4.CreateScale(.0517f, .0517f * 1.98f, .0517f * 1.45f)); }
        catch (Exception e) when (e is System.IO.IOException or System.IO.InvalidDataException or NotSupportedException)
        {
            System.Diagnostics.Trace.WriteLine($"Skipping optional model {file}: {e.Message}");
            return null;
        }
    }

    private static void Barriers(Matrix4 crossing, float closure, double seconds, float tileWidth)
    {
        if (RenderDevice.Visuals?.ShadowPass != true && !RenderDevice.Visibility.SphereVisible(crossing.Row3.Xyz, tileWidth * .8f)) return;
        bool flash = closure > 0, phase = seconds % 1 < .5;
        DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
        {
            // The road runs along Y. Each approach gets a post on its right-hand verge, diagonally opposite,
            // turned so the arm closes across that lane (+X locally) and the lights face the oncoming traffic (+Y).
            for (int s = -1; s <= 1; s += 2)
            {
                var post = Matrix4.CreateRotationZ(s > 0 ? MathF.PI : 0) * Matrix4.CreateTranslation(s * .4f, -s * .27f, 0) * crossing;
                ModelParts.Put(post, "rail-barrier", "post");
                for (int lamp = -1; lamp <= 1; lamp += 2)
                    ModelParts.Put(Matrix4.CreateTranslation(lamp * .045f, .024f, .2f) * post, "rail-barrier", "lamp",
                        flash && phase == lamp < 0 ? Color.FromArgb(255, 52, 36) : Color.FromArgb(70, 24, 22));
                // Hinged in front of the post: vertical when open, level across the lane when closed.
                ModelParts.Put(Matrix4.CreateRotationY(-(1 - closure) * MathF.PI / 2) * Matrix4.CreateTranslation(0, .045f, .11f) * post, "rail-barrier", "arm");
            }
        });
    }

    private static VertexBuffer Upload(Vertex[] vertices)
    {
        if (vertices.Length == 0) return null;
        var buffer = new VertexBuffer(PrimitiveTopology.Triangles);
        try { buffer.SetData(vertices, retainCpuCopy: false); }
        catch { buffer.Dispose(); throw; }
        return buffer;
    }

    /// <summary>
    /// Every track tile once, laid between the neighbours it is joined to, so lines that share or meet at a tile
    /// share one bed and one set of sleepers there. A tile a branch leaves from becomes a switch.
    /// </summary>
    internal static Vertex[] NetworkGeometry(Terrain terrain, IEnumerable<int[]> paths)
    {
        var links = new Dictionary<int, List<int>>();
        var moves = new Dictionary<int, List<(int From, int To)>>();
        void Link(int a, int b)
        {
            if (!links.TryGetValue(a, out var list)) links[a] = list = new(2);
            if (!list.Contains(b)) list.Add(b);
        }
        foreach (var path in paths)
            for (int i = 1; i < path.Length; i++)
            {
                Link(path[i - 1], path[i]);
                Link(path[i], path[i - 1]);
                if (i + 1 == path.Length) continue;
                // The way a train runs through the tile: a switch tile has two, the straight and the branch.
                if (!moves.TryGetValue(path[i], out var through)) moves[path[i]] = through = new(1);
                if (!through.Contains((path[i - 1], path[i + 1])) && !through.Contains((path[i + 1], path[i - 1])))
                    through.Add((path[i - 1], path[i + 1]));
            }
        return DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads, () =>
        {
            foreach (var (tile, joined) in links)
            {
                if (!moves.TryGetValue(tile, out var through))
                {
                    // Track ends: one per neighbour, closed on the far side.
                    foreach (int next in joined) RailwayTrack.Piece(terrain, tile, next, -1).Body(closeStart: true, closeEnd: false, tile);
                    continue;
                }
                // The straight road through a switch is the main track; the curve is the branch.
                int main = Math.Max(0, through.FindIndex(m => m.From + m.To == 2 * tile));
                var track = RailwayTrack.Piece(terrain, tile, through[main].From, through[main].To);
                if (through.Count == 1)
                {
                    // A level crossing fills its tile; the ballast either side ends closed against it.
                    var map = terrain.Map;
                    bool crossing = map.IsRoadTile(tile);
                    track.Body(crossing || map.IsRoadTile(through[0].From), crossing || map.IsRoadTile(through[0].To), tile, road: crossing ? .5f : 0);
                    continue;
                }
                var branches = through.Where((_, i) => i != main).Select(m => RailwayTrack.Piece(terrain, tile, m.From, m.To)).ToList();
                RailwayTrack.Switch(track, branches, tile);
            }
        });
    }

    private static void Couple(Matrix4 engine, Matrix4 wagon)
    {
        var a = Vector3.TransformPosition(new(.31f, 0, .084f), wagon);
        var b = Vector3.TransformPosition(new(-.315f, 0, .084f), engine);
        var left = Vector3.Cross(Vector3.UnitZ, b - a).Normalized() * engine.Row1.Xyz.Length;
        var frame = new Matrix4(new Vector4(b - a, 0), new Vector4(left, 0), engine.Row2, new Vector4(a, 1));
        Box(frame, new(0, -.024f, -.017f), new(1, .024f, .017f), Iron);
    }

    private static void Timber(Matrix4 frame, float fill, float diameter)
    {
        const float deck = .148f;
        // Alternating rows of four and three, with the smaller load nestled in the row below.
        int count = (int)Math.Ceiling(14 * fill);
        float size = LogBundle.Size(diameter * WorldScale.MetresToWorld * .5f / (.032f * frame.Row1.Xyz.Length), out int bundle);
        for (int i = 0; i < count; i++)
        {
            int row = i / 7 * 2 + (i % 7 >= 4 ? 1 : 0);
            float y = (i % 7 < 4 ? i % 7 - 1.5f : i % 7 - 5) * .064f;
            float z = deck + .032f + row * .055f;
            float end = .302f - .009f * (i % 3); // inside the end walls
            for (int piece = 0; piece < bundle; piece++) {
                var o = LogBundle.Offset(bundle, piece) * .032f;
                ForestMachineRenderer.RoundLog(frame, new(-end, y + o.Y, z + o.Z), new(end, y + o.Y, z + o.Z), .032f * size, i + piece);
            }
        }
    }

    private void ClearTracks(int first = 0)
    {
        for (int i = first; i < tracks.Count; i++) tracks[i].Stations?.Dispose();
        tracks.RemoveRange(first, tracks.Count - first);
        network?.Dispose();
        network = null;
    }

    public void Dispose()
    {
        ClearTracks();
        engine?.Dispose();
        wagon?.Dispose();
        ownEngine?.Dispose();
        ownWagon?.Dispose();
        shed?.Dispose();
    }
}
