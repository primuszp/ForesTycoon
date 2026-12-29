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
    private RailCar engine, wagon, gondola, tank, ownEngine, ownWagon;
    private (ForesTycoon.Rules.SceneModelBinding From, RailCar Car) boundEngine, boundWagon;
    private ImportedSceneAsset shed;
    private readonly HashSet<int> crossings = new();
    private bool tried;
    private static readonly Color Iron = Color.FromArgb(51, 56, 58);

    internal void Draw(Terrain terrain, ForestryLogistics logistics, GraphicsSettings settings, double seconds = 0, ForesTycoon.Rules.PresentationProfile profile = null, float alpha = 1)
    {
        int count = logistics.Railways.Count + logistics.UnfinishedTracks.Count;
        if (count == 0 && tracks.Count == 0) return;
        bool textured = settings.Enhanced && settings.Textures;
        if (textured && !tried)
        {
            engine = Bought("Assets/Licensed/locomotive_002.glb");
            wagon = Bought("Assets/Licensed/train_platform_003.glb");
            gondola = Bought("Assets/Licensed/gondola_car_001.glb");
            tank = Bought("Assets/Licensed/tank_001.glb");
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
                    Barriers(track.Crossing(t), logistics.ShownBarrier(line.Tiles[t], alpha), logistics.CrossingClosed(line.Tiles[t]),
                        seconds, terrain.TileWidth, terrain.Map.GetRoadPaving(line.Tiles[t]));
            stations?.DrawArray();
            if (showShed && line.From >= 0) shed.Draw(Matrix4.CreateScale(1, 1, 1.65f) * track.Shed, settings);
            if (!line.Complete) continue;
            var locomotive = Bound(ref boundEngine, profile, ForesTycoon.Rules.SceneModels.RailEngine) ?? (textured ? engine : null);
            var car = Bound(ref boundWagon, profile, ForesTycoon.Rules.SceneModels.RailWagon);
            var bulk = !textured || line.Timber > .001 || car != null ? null
                : line.Supply switch { IndustrySupply.Coal or IndustrySupply.Kaolin => gondola, IndustrySupply.Chemicals => tank, _ => null };
            car ??= bulk ?? (textured ? wagon : null);
            float requested = locomotive != null || car != null ? BoughtStretch : 1;
            var (from, to, amount) = line.ShownPosition.At(alpha);
            var (front, rear) = track.Train(line.ShownPosition.Published ? from + (to - from) * amount : line.Motion.At(alpha), requested);
            if (line.WagonSpring is { } spring)
                rear = rear with { Body = rear.Body * Matrix4.CreateTranslation(0, 0, (float)spring.Offset * WorldScale.MetresToWorld) };
            float stretch = front.Stretch;
            if (!RenderDevice.ObjectVisible(
                (front.Body.Row3.Xyz + rear.Body.Row3.Xyz) * .5f, terrain.TileWidth * 1.15f * stretch)) continue;

            if (stretch != requested) locomotive = car = bulk = null;
            (locomotive ?? (ownEngine ??= Own("rail-engine"))).Draw(front, settings);
            (car ?? (ownWagon ??= Own("rail-wagon"))).Draw(rear, settings);
            // The load moves with the wagon.
            ForestMachineRenderer.SetKind(SurfaceKind.Vehicle);
            float capacity = logistics.TrainCapacity(line);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
            {
                // The coupling and the load were laid out on the game's own cars: they grow with the bought ones.
                var grown = stretch == 1 ? Matrix4.Identity : Matrix4.CreateScale(stretch, 1, stretch / 1.45f);
                Matrix4 deck = grown * rear.Body;
                Couple(grown * front.Body, deck);
                Timber(deck, Math.Min(1, line.Timber / capacity), line.Grades.Total.MeanDiameter);
                if (bulk == null && line.Supply is { } goods) Pallets(deck, -.33f, .33f, .125f, .148f, .16f, line.Cargo / capacity, Tint(goods));
            });
            ForestMachineRenderer.SetKind(SurfaceKind.Structure);
        }
    }

    private static readonly Matrix4 Axis = Matrix4.CreateRotationX(MathF.PI / 2);
    private static RailCar Own(string model) => new(ModelParts.PathOf(model), Axis);

    // The bought cars keep their own proportions: one scale in every direction, the one that puts their wheels on the
    // game's rails. That makes them 1.98 times longer than the game's own cars, for which the train was first spaced.
    internal const float BoughtStretch = 1.98f, BoughtScale = .0517f * BoughtStretch;
    private static RailCar Bought(string file, float scale = 1)
    {
        string path = ContentFiles.Find(file);
        if (!System.IO.File.Exists(path)) return null;
        try
        {
            // The game's own cars name their bogies and are already in tiles.
            bool own = Array.Exists(MachineModelFile.Bones(file), n => n?.StartsWith("bogie") == true);
            return new(path, Axis * (own ? Matrix4.CreateScale(scale) : Matrix4.CreateScale(BoughtScale * scale)));
        }
        catch (Exception e) when (e is System.IO.IOException or System.IO.InvalidDataException or NotSupportedException or System.Text.Json.JsonException)
        {
            System.Diagnostics.Trace.WriteLine($"Skipping optional model {file}: {e.Message}");
            return null;
        }
    }

    private static RailCar Bound(ref (ForesTycoon.Rules.SceneModelBinding From, RailCar Car) slot, ForesTycoon.Rules.PresentationProfile profile, string role)
    {
        var binding = profile?.SceneModels.GetValueOrDefault(role);
        if (binding != slot.From)
        {
            slot.Car?.Dispose();
            slot = (binding, binding == null ? null : Bought(binding.File, (float)binding.Scale));
        }
        return slot.Car;
    }

    // Looking from the road: two alternating red lamps and one flashing white lamp below.
    internal static int? LitLamp(bool closed, double seconds) =>
        closed ? (seconds % 1 < .5 ? -1 : 1) : seconds % 1 < .5 ? 0 : null;

    private static void Barriers(Matrix4 crossing, float closure, bool closed, double seconds, float tileWidth, RoadPaving paving)
    {
        if (!RenderDevice.ObjectVisible(crossing.Row3.Xyz, tileWidth * .8f)) return;
        const float metre = WorldScale.MetresToWorld;
        const float setback = 3.6f;
        float verge = TerrainMap.CrownWidth(paving) / (2 * metre) + .36f;
        float z = (WorldScale.CrossingRise(setback * metre) - WorldScale.RailHeadHeight) / metre;
        var metric = Matrix4.CreateScale(metre / DioramaScale.RailUnit) * crossing;
        var lit = LitLamp(closed || closure > 0, seconds);
        DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
        {
            for (int s = -1; s <= 1; s += 2)
            {
                var post = Matrix4.CreateRotationZ(s > 0 ? MathF.PI : 0)
                    * Matrix4.CreateTranslation(s * verge, -s * setback, z) * metric;
                ModelParts.Put(post, "rail-barrier", "post");
                for (int lamp = -1; lamp <= 1; lamp++) {
                    var colour = lamp == 0 ? lit == 0 ? Color.White : Color.FromArgb(56, 63, 64)
                        : lit == lamp ? Color.FromArgb(255, 40, 25) : Color.FromArgb(73, 21, 21);
                    ModelParts.Put(Matrix4.CreateTranslation(lamp * .212f, .231f, lamp == 0 ? 1.86f : 2.2f) * post,
                        "rail-barrier", "lamp", colour);
                }
                // Stop short of the centreline so a vehicle already crossing can escape.
                float angle = (1 - closure) * -MathF.PI * .48f;
                ModelParts.Put(Matrix4.CreateScale(verge - .08f, 1, 1) * Matrix4.CreateRotationY(angle) *
                    Matrix4.CreateTranslation(0, -.30f, 1.05f) * post, "rail-barrier", "arm");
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
                    track.Body(crossing || map.IsRoadTile(through[0].From), crossing || map.IsRoadTile(through[0].To), tile, road: crossing ? TerrainMap.CrownWidth(map.GetRoadPaving(tile)) / (2 * DioramaScale.RailUnit) : 0);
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
        const float nominal = .032f;
        float ratio = diameter > 0 ? diameter * WorldScale.MetresToWorld * .5f / (nominal * frame.Row1.Xyz.Length) : 1;
        int count = (int)Math.Ceiling(LogBundle.Trunks(14, ratio, out float size) * fill);
        for (int i = 0; i < count; i++)
        {
            var at = LogBundle.Packed(8 * nominal, nominal * size, i);
            float end = .302f - .009f * (i % 3); // inside the end walls
            ForestMachineRenderer.RoundLog(frame, new(-end, at.X, deck + at.Y), new(end, at.X, deck + at.Y), nominal * size, i);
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
        engine?.Dispose(); boundEngine.Car?.Dispose(); boundWagon.Car?.Dispose(); boundEngine = boundWagon = default;
        wagon?.Dispose(); gondola?.Dispose(); tank?.Dispose();
        ownEngine?.Dispose();
        ownWagon?.Dispose();
        shed?.Dispose();
    }
}
