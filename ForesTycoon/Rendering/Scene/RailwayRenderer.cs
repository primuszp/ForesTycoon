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
    private ImportedSceneAsset engine, wagon, shed;
    private bool tried;
    private static readonly Color Iron = Color.FromArgb(51, 56, 58), Brass = Color.FromArgb(235, 169, 51);

    internal void Draw(Terrain terrain, ForestryLogistics logistics, GraphicsSettings settings)
    {
        int count = logistics.Railways.Count + logistics.UnfinishedTracks.Count;
        if (count == 0 && tracks.Count == 0) return;
        bool textured = settings.Enhanced && settings.Textures;
        if (textured && !tried)
        {
            engine = WorldContentRenderer.LoadLocal("locomotive_002.glb", .84f);
            wagon = WorldContentRenderer.LoadLocal("train_platform_001.glb", .773f);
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
        foreach (var line in logistics.AllTracks)
        {
            var (_, track, stations) = tracks[++i];
            stations?.DrawArray();
            if (showShed && line.From >= 0) shed.Draw(Matrix4.CreateScale(1, 1, 1.65f) * track.Shed, settings);
            if (!line.Complete) continue;
            var (front, rear) = track.Train(line.Position);
            if (RenderDevice.Visuals?.ShadowPass != true && !RenderDevice.Visibility.SphereVisible(
                (front.Row3.Xyz + rear.Row3.Xyz) * .5f, terrain.TileWidth * 1.15f)) continue;

            // Width chosen from the .83 m wheel offsets in both source models. Put the
            // bogie midpoint (slightly behind each mesh centre) on the sampled chord.
            if (textured && engine != null)
                engine.Draw(Matrix4.CreateScale(1, 1.98f, 1.45f) * Matrix4.CreateTranslation(.028f, 0, 0) * front, settings);
            if (textured && wagon != null)
                wagon.Draw(Matrix4.CreateScale(1, 1.98f, 1.45f) * Matrix4.CreateTranslation(.013f, 0, 0) * rear, settings);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
            {
                if (!textured || engine == null) StandIn(front, locomotive: true);
                if (!textured || wagon == null) StandIn(rear, locomotive: false);
                Couple(front, rear);
                Timber(rear, line.Cargo / RailLine.Capacity);
            });
        }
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

    private static void Timber(Matrix4 frame, float fill)
    {
        const float deck = .148f;
        for (int end = -1; end <= 1; end += 2)
        for (int side = -1; side <= 1; side += 2)
        {
            float x = end * .215f, y = side * .14f;
            Box(frame, new(x - .015f, y - .011f, .12f), new(x + .015f, y + .011f, .392f), Iron);
            Box(frame, new(x - .016f, y - .012f, .365f), new(x + .016f, y + .012f, .39f), Brass);
        }
        // Alternating rows of four and three, with the smaller load nestled in the row below.
        int count = (int)Math.Ceiling(14 * fill);
        for (int i = 0; i < count; i++)
        {
            int row = i / 7 * 2 + (i % 7 >= 4 ? 1 : 0);
            float y = (i % 7 < 4 ? i % 7 - 1.5f : i % 7 - 5) * .064f;
            float z = deck + .032f + row * .055f;
            float end = .32f - .009f * (i % 3);
            ForestMachineRenderer.RoundLog(frame, new(-end, y, z), new(end, y, z), .032f, i);
        }
    }

    private static void StandIn(Matrix4 frame, bool locomotive)
    {
        for (int end = -1; end <= 1; end += 2)
        for (int side = -1; side <= 1; side += 2)
        for (int axle = 0; axle < 2; axle++)
        {
            var wheel = Matrix4.CreateRotationX(-side * MathF.PI / 2)
                * Matrix4.CreateTranslation(end * (.165f + axle * .107f), side * (RailwayTrack.HalfGauge - .025f), .052f) * frame;
            Cylinder(wheel, Vector3.Zero, .052f, .053f, Iron);
            Cylinder(wheel, new(0, 0, .053f), .021f, .005f, Color.FromArgb(146, 151, 145));
        }
        Box(frame, new(-.36f, -.143f, .077f), new(.36f, .143f, .131f), Iron);
        Box(frame, new(-.36f, -.149f, .131f), new(.36f, .149f, .148f), locomotive ? Brass : Color.FromArgb(143, 104, 67));
        if (!locomotive) return;
        var red = Color.FromArgb(206, 61, 43);
        Box(frame, new(-.345f, -.124f, .148f), new(.358f, .124f, .26f), red);
        Box(frame, new(-.125f, -.153f, .148f), new(.105f, .153f, .29f), red);
        Box(frame, new(-.125f, -.154f, .29f), new(.105f, .154f, .374f), Color.FromArgb(64, 90, 100));
        Box(frame, new(-.146f, -.17f, .374f), new(.126f, .17f, .402f), Color.FromArgb(238, 222, 181));
        Box(frame, new(.226f, -.026f, .26f), new(.269f, .026f, .348f), Iron);
        for (int i = 0; i < 4; i++)
            Box(frame, new(-.313f + i * .04f, -.093f, .26f), new(-.288f + i * .04f, .093f, .268f), Iron);
        for (int side = -1; side <= 1; side += 2)
            Box(frame, new(.355f, side * .08f - .02f, .185f), new(.368f, side * .08f + .02f, .226f), Brass);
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
        shed?.Dispose();
    }
}
