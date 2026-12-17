using System;
using System.Collections.Generic;
using System.Drawing;
using OpenTK.Mathematics;
using static ForesTycoon.VehicleCargoGeometry;

namespace ForesTycoon;

/// <summary>Shared by the estate, its shadow pass and the editor's live scene.</summary>
internal sealed class RailwayRenderer : IDisposable
{
    private readonly List<(int[] Tiles, RailwayTrack Track, VertexBuffer Buffer)> tracks = new();
    // Trains ride a track built along their service route, which may run over several pieces.
    private readonly Dictionary<int[], RailwayTrack> routes = new();
    private readonly HashSet<int> crossings = new();
    private (ulong Surface, ulong Navigation, bool Curved, bool Shed) revision;
    private ImportedSceneAsset engine, wagon, shed;
    private bool tried;
    private static readonly Color Iron = Color.FromArgb(51, 56, 58), Brass = Color.FromArgb(235, 169, 51);

    internal void Draw(Terrain terrain, ForestryLogistics logistics, GraphicsSettings settings, double seconds = 0)
    {
        int count = logistics.Tracks.Count;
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
        if (revision != current || routes.Count > logistics.Railways.Count) routes.Clear();
        revision = current;
        crossings.Clear();
        int i = -1;
        foreach (var line in logistics.Tracks)
        {
            i++;
            if (i < tracks.Count && tracks[i].Tiles != line.Tiles) ClearTracks(i);
            if (i == tracks.Count)
            {
                var path = new RailwayTrack(terrain, line.Tiles);
                var buffer = new VertexBuffer(PrimitiveTopology.Triangles);
                try { buffer.SetData(path.Geometry(!showShed, line.From >= 0, line.To >= 0), retainCpuCopy: false); }
                catch { buffer.Dispose(); throw; }
                tracks.Add((line.Tiles, path, buffer));
            }
            var (_, track, mesh) = tracks[i];
            mesh.DrawArray();
            if (showShed && line.From >= 0) shed.Draw(Matrix4.CreateScale(1, 1, 1.65f) * track.Shed, settings);
            for (int t = 0; t < line.Tiles.Length; t++)
                if (terrain.Map.IsLevelCrossing(line.Tiles[t]) && crossings.Add(line.Tiles[t]))
                    Barriers(track.Crossing(t), logistics.BarrierClosure(line.Tiles[t]), seconds, terrain.TileWidth);
        }
        foreach (var line in logistics.Railways)
        {
            if (!routes.TryGetValue(line.Route, out var track)) routes[line.Route] = track = new RailwayTrack(terrain, line.Route);
            var (front, rear) = track.Train(line.Position);
            if (RenderDevice.Visuals?.ShadowPass != true && !RenderDevice.Visibility.SphereVisible(
                (front.Row3.Xyz + rear.Row3.Xyz) * .5f, terrain.TileWidth * 1.15f)) continue;

            // Width chosen from the .83 m wheel offsets in both source models. Put the
            // bogie midpoint (slightly behind each mesh centre) on the sampled chord.
            if (textured && engine != null)
                engine.Draw(Matrix4.CreateScale(1, 2.33f, 1.45f) * Matrix4.CreateTranslation(.028f, 0, 0) * front, settings);
            if (textured && wagon != null)
                wagon.Draw(Matrix4.CreateScale(1, 2.33f, 1.45f) * Matrix4.CreateTranslation(.013f, 0, 0) * rear, settings);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
            {
                if (!textured || engine == null) StandIn(front, locomotive: true);
                if (!textured || wagon == null) StandIn(rear, locomotive: false);
                Couple(front, rear);
                Timber(rear, line.Cargo / RailService.Capacity);
            });
        }
    }

    private static void Barriers(Matrix4 crossing, float closure, double seconds, float tileWidth)
    {
        if (RenderDevice.Visuals?.ShadowPass != true && !RenderDevice.Visibility.SphereVisible(crossing.Row3.Xyz, tileWidth * .8f)) return;
        var red = Color.FromArgb(206, 44, 36);
        var white = Color.FromArgb(240, 238, 230);
        bool flash = closure > 0, phase = seconds % 1 < .5;
        DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
        {
            // The road runs along Y. Each approach gets a post on its right-hand verge, diagonally opposite,
            // turned so the arm closes across that lane (+X locally) and the lights face the oncoming traffic (+Y).
            for (int s = -1; s <= 1; s += 2)
            {
                var post = Matrix4.CreateRotationZ(s > 0 ? MathF.PI : 0) * Matrix4.CreateTranslation(s * .4f, -s * .27f, 0) * crossing;
                Box(post, new(-.015f, -.015f, -.02f), new(.015f, .015f, .33f), white);
                Box(post, new(-.075f, .012f, .17f), new(.075f, .016f, .23f), Color.FromArgb(28, 28, 30));
                for (int lamp = -1; lamp <= 1; lamp += 2)
                    Box(post, new(lamp * .045f - .018f, .016f, .182f), new(lamp * .045f + .018f, .03f, .218f),
                        flash && phase == lamp < 0 ? Color.FromArgb(255, 52, 36) : Color.FromArgb(70, 24, 22));
                // St Andrew's cross: white boards edged red.
                for (int d = -1; d <= 1; d += 2)
                {
                    var board = Matrix4.CreateRotationY(d * MathF.PI / 4) * Matrix4.CreateTranslation(0, .016f, .285f) * post;
                    Box(board, new(-.062f, 0, -.012f), new(.062f, .005f, .012f), red);
                    Box(board, new(-.056f, .005f, -.007f), new(.056f, .007f, .007f), white);
                }
                // Hinged in front of the post: vertical when open, level across the lane when closed.
                var arm = Matrix4.CreateRotationY(-(1 - closure) * MathF.PI / 2) * Matrix4.CreateTranslation(0, .045f, .11f) * post;
                for (int k = 0; k < 5; k++)
                    Box(arm, new(.02f + k * .11f, -.012f, -.012f), new(.13f + k * .11f, .012f, .012f), k % 2 == 0 ? red : white);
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
            float x = end * .215f, y = side * .165f;
            Box(frame, new(x - .015f, y - .011f, .12f), new(x + .015f, y + .011f, .392f), Iron);
            Box(frame, new(x - .016f, y - .012f, .365f), new(x + .016f, y + .012f, .39f), Brass);
        }
        // Alternating rows of four and three, with the smaller load nestled in the row below.
        int count = (int)Math.Ceiling(14 * fill);
        for (int i = 0; i < count; i++)
        {
            int row = i / 7 * 2 + (i % 7 >= 4 ? 1 : 0);
            float y = (i % 7 < 4 ? i % 7 - 1.5f : i % 7 - 5) * .0755f;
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
        Box(frame, new(-.36f, -.169f, .077f), new(.36f, .169f, .131f), Iron);
        Box(frame, new(-.36f, -.176f, .131f), new(.36f, .176f, .148f), locomotive ? Brass : Color.FromArgb(143, 104, 67));
        if (!locomotive) return;
        var red = Color.FromArgb(206, 61, 43);
        Box(frame, new(-.345f, -.146f, .148f), new(.358f, .146f, .26f), red);
        Box(frame, new(-.125f, -.18f, .148f), new(.105f, .18f, .29f), red);
        Box(frame, new(-.125f, -.182f, .29f), new(.105f, .182f, .374f), Color.FromArgb(64, 90, 100));
        Box(frame, new(-.146f, -.2f, .374f), new(.126f, .2f, .402f), Color.FromArgb(238, 222, 181));
        Box(frame, new(.226f, -.031f, .26f), new(.269f, .031f, .348f), Iron);
        for (int i = 0; i < 4; i++)
            Box(frame, new(-.313f + i * .04f, -.11f, .26f), new(-.288f + i * .04f, .11f, .268f), Iron);
        for (int side = -1; side <= 1; side += 2)
            Box(frame, new(.355f, side * .094f - .024f, .185f), new(.368f, side * .094f + .024f, .226f), Brass);
    }

    private void ClearTracks(int first = 0)
    {
        for (int i = first; i < tracks.Count; i++) tracks[i].Buffer.Dispose();
        tracks.RemoveRange(first, tracks.Count - first);
        routes.Clear();
    }

    public void Dispose()
    {
        ClearTracks();
        engine?.Dispose();
        wagon?.Dispose();
        shed?.Dispose();
    }
}
