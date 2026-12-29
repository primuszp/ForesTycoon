using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using OpenTK.Mathematics;
using static ForesTycoon.VehicleCargoGeometry;

namespace ForesTycoon;

/// <summary>One centreline for the track mesh and the wheel contacts, measured along the rails.</summary>
internal sealed class RailwayTrack
{
    private const int Steps = 8;
    internal const float HalfGauge = .085f;
    // Cross section in rail model units. Only the length of the alignment depends on the map grid.
    private const float Lift = WorldScale.RailHeadHeight / DioramaScale.RailUnit;
    private const float Crown = .26f, CrownZ = -.045f, Shoulder = .33f, ShoulderZ = -.08f, Toe = .5f;
    private const float tile = DioramaScale.RailUnit;
    private readonly float halfCell;
    private readonly int lastTile;
    private readonly Section[] sections;
    private readonly float[] distances;
    private readonly Matrix4 receivingDock;
    private readonly float landingGround, receivingGround;
    internal readonly Matrix4 Shed;
    private readonly record struct Section(Vector3 Head, Vector3 Left, Vector3 LeftToe, Vector3 RightToe);

    /// <param name="planned">Bed corner heights of a track not built yet, so its preview is the track it will be.</param>
    internal RailwayTrack(Terrain terrain, int[] tiles, Dictionary<int, int> planned = null)
        : this(terrain, Pieces(terrain, tiles), planned) { }

    /// <summary>
    /// One tile of the network: the rails come in from neighbour <paramref name="from"/> and go on to <paramref name="to"/>.
    /// With <paramref name="to"/> = -1 the tile is a free end and runs straight to its far edge.
    /// </summary>
    internal static RailwayTrack Piece(Terrain terrain, int tileId, int from, int to)
    {
        Vector2 c = Centre(terrain, tileId).Xy;
        Vector2 entry = to < 0 ? Centre(terrain, from).Xy - c : c - Centre(terrain, from).Xy;
        return new(terrain, [(tileId, entry, to < 0 ? entry : Centre(terrain, to).Xy - c)], null);
    }

    private static Vector3 Centre(Terrain terrain, int tileId)
    {
        terrain.Map.TryGetTileCenter(tileId, out var p);
        return p;
    }

    private static (int Tile, Vector2 Entry, Vector2 Exit)[] Pieces(Terrain terrain, int[] tiles)
    {
        var pieces = new (int, Vector2, Vector2)[tiles.Length];
        for (int i = 0; i < tiles.Length; i++)
        {
            var c = Centre(terrain, tiles[i]).Xy;
            Vector2 entry = i > 0 ? c - Centre(terrain, tiles[i - 1]).Xy : Centre(terrain, tiles[1]).Xy - c;
            pieces[i] = (tiles[i], entry, i + 1 < tiles.Length ? Centre(terrain, tiles[i + 1]).Xy - c : entry);
        }
        return pieces;
    }

    private RailwayTrack(Terrain terrain, (int Tile, Vector2 Entry, Vector2 Exit)[] pieces, Dictionary<int, int> planned)
    {
        halfCell = Math.Min(terrain.TileWidth, terrain.TileHeight) * .5f;
        lastTile = pieces.Length - 1;
        sections = new Section[pieces.Length * Steps + 1];
        distances = new float[sections.Length];
        for (int i = 0; i < pieces.Length; i++)
        {
            var (id, entry, exit) = pieces[i];
            var c = Centre(terrain, id);
            var bed = planned != null || terrain.Map.HasRailBed(id) ? terrain.Map.Tiles[id] : null;
            for (int j = i == 0 ? 0 : 1; j <= Steps; j++)
            {
                // A quarter ellipse is tangent to the adjoining straights at both tile edges.
                float t = (float)j / Steps;
                var (sin, cos) = MathF.SinCos(t * MathF.PI / 2);
                var xy = entry == exit ? c.Xy + entry * (t - .5f) :
                    c.Xy + (entry * (sin - 1) + exit * (1 - cos)) * .5f;
                var forward = (entry * cos + exit * sin).Normalized();
                var left = new Vector3(-forward.Y, forward.X, 0) * tile;
                Vector3 Ground(float side)
                {
                    var p = xy + left.Xy * side;
                    // At a free end the outer edge belongs to this bed, even if the next tile is lower.
                    if (bed != null) return new(p.X, p.Y, terrain.Map.LockedSurfaceZ(bed,
                        (p.X - bed.W.xPos) / terrain.TileWidth, (p.Y - bed.W.yPos) / terrain.TileHeight, planned));
                    return new Vector3(p.X, p.Y, terrain.TryGetVisualGround(p.X, p.Y, out var z) ? z : c.Z);
                }
                // Keep both rails level on cross slopes. The ballast tapers down to the actual bank.
                float z = Math.Max(Ground(0).Z, Math.Max(Ground(.16f).Z, Ground(-.16f).Z));
                var head = new Vector3(xy.X, xy.Y, z + Lift * tile);
                int k = i * Steps + j;
                sections[k] = new(head, left, Ground(Toe), Ground(-Toe));
                if (k > 0) distances[k] = distances[k - 1] + (head - sections[k - 1].Head).Length;
            }
        }
        Shed = Platform(Steps / 2);
        receivingDock = Platform(lastTile * Steps + Steps / 2);
        landingGround = terrain.Map.Tiles[pieces[0].Tile].Low * terrain.Map.TileSizeM;
        receivingGround = terrain.Map.Tiles[pieces[^1].Tile].Low * terrain.Map.TileSizeM;
    }

    private Vector3 Contact(float distance)
    {
        int i = Array.BinarySearch(distances, Math.Clamp(distance, 0, distances[^1]));
        if (i >= 0) return sections[i].Head;
        i = ~i;
        return Vector3.Lerp(sections[i - 1].Head, sections[i].Head,
            (distance - distances[i - 1]) / (distances[i] - distances[i - 1]));
    }

    private Matrix4 Frame(Vector3 rear, Vector3 front)
    {
        var forward = (front - rear).Normalized();
        var left = Vector3.Cross(Vector3.UnitZ, forward).Normalized();
        return new Matrix4(new Vector4(forward * tile, 0), new Vector4(left * tile, 0),
            new Vector4(Vector3.Cross(forward, left) * tile, 0), new Vector4((front + rear) * .5f, 1));
    }

    /// <summary>At the rail heads in the middle of tile <paramref name="i"/>: X along the rails, Y along the crossing road.</summary>
    internal Matrix4 Crossing(int i) => Frame(sections[i * Steps + Steps / 2 - 1].Head, sections[i * Steps + Steps / 2 + 1].Head);

    /// <summary>A car on the rails: its body, its front and rear bogie at their pivots, and how far along the line its middle is.</summary>
    internal readonly record struct CarPose(Matrix4 Body, Matrix4 Front, Matrix4 Rear, float Distance, float Stretch);

    /// <param name="stretch">How many times longer the cars are than the game's own, which the spacing below was made for.</param>
    internal (CarPose Engine, CarPose Wagon) Train(double position, float stretch = 1)
    {
        // The wagon loads beside the platform in the middle of the first tile; the far end keeps room for the overhang. The locomotive pulls
        // towards the mill and pushes the wagon back without flipping at either end.
        float progress = (float)Math.Clamp(position / lastTile, 0, 1);
        // On very short lines use the shorter pair: clamping both axles to one rail end gives a bogie no heading.
        float start = halfCell + (.46f * stretch + .42f * (stretch - 1)) * tile;
        float finish = Math.Max(halfCell + .41f * stretch * tile, .92f * stretch * tile);
        float travel = distances[^1] - start - finish;
        if (stretch > 1 && travel <= 0) return Train(position);
        float centre = start + progress * travel;
        // The body spans its two pivots; each bogie follows the rail between its own two axles.
        CarPose Car(float offset, float halfBase)
        {
            float middle = centre + offset * stretch * tile, axle = .054f * tile;
            halfBase *= stretch;
            Matrix4 Bogie(float at) => Frame(Contact(at - axle), Contact(at + axle));
            return new(Frame(Contact(middle - halfBase * tile), Contact(middle + halfBase * tile)),
                Bogie(middle + halfBase * tile), Bogie(middle - halfBase * tile), middle, stretch);
        }
        var engine = Car(.41f, .24f);
        var wagon = Car(-.46f, .22f);
        // Open the coupling on tight bends so the inner corners of the cars clear each other.
        float bend = 1 - Vector3.Dot(engine.Body.Row0.Xyz, wagon.Body.Row0.Xyz) / (tile * tile);
        if (bend > .001f)
        {
            engine = Car(.41f + .085f * bend, .24f);
            wagon = Car(-.46f - .085f * bend, .22f);
        }
        return (engine, wagon);
    }

    // Both terminals stay inside their own end tile, clear of the rolling stock.
    private Matrix4 Platform(int i)
    {
        var (head, left, _, _) = sections[i];
        // The opening camera looks towards (-X, +Y). Put the shed on the far shoulder.
        if (left.Y < left.X) left = -left;
        var centre = head + left * .36f + Vector3.UnitZ * (.115f * tile);
        var axis = Vector3.Cross(left, Vector3.UnitZ);
        return Frame(centre - axis, centre + axis);
    }

    /// <summary>Sleeper frames, a tenth of a rail model unit apart along the rails, square to the track on curves and grades.</summary>
    internal IEnumerable<Matrix4> Ties()
    {
        int ties = (int)Math.Round(distances[^1] / (.1f * tile));
        for (int i = 0; i < ties; i++)
        {
            float d = distances[^1] * (i + .5f) / ties;
            yield return Frame(Contact(d - tile * .025f), Contact(d + tile * .025f));
        }
    }

    /// <summary>The planned track as flat see-through quads in the open batch: the built track's bed, sleepers and rails.</summary>
    internal void Ghost(Color bed, Color sleeper, Color rail)
    {
        var up = Vector3.UnitZ * tile;
        void Strip(float y0, float y1, float z, Color colour)
        {
            DynamicPrimitiveBatch.Color4(colour);
            for (int i = 1; i < sections.Length; i++)
            {
                var a = sections[i - 1];
                var b = sections[i];
                DynamicPrimitiveBatch.Vertex3(a.Head + a.Left * y0 + up * z); DynamicPrimitiveBatch.Vertex3(b.Head + b.Left * y0 + up * z);
                DynamicPrimitiveBatch.Vertex3(b.Head + b.Left * y1 + up * z); DynamicPrimitiveBatch.Vertex3(a.Head + a.Left * y1 + up * z);
            }
        }
        Strip(-Shoulder, Shoulder, CrownZ, bed);
        DynamicPrimitiveBatch.Color4(sleeper);
        foreach (var frame in Ties())
        {
            foreach (var (x, y) in new[] { (-.023f, -.152f), (-.023f, .152f), (.023f, .152f), (.023f, -.152f) })
                DynamicPrimitiveBatch.Vertex3(Vector3.TransformPosition(new(x, y, -.021f), frame));
        }
        Strip(-HalfGauge - .012f, -HalfGauge + .012f, 0, rail);
        Strip(HalfGauge - .012f, HalfGauge + .012f, 0, rail);
    }

    /// <summary>
    /// A switch tile: the straight keeps its plain sleepers, and the branch's rails run over them until the branch is clear of
    /// them. From there the branch has its own sleepers, square to itself, each cut to the stretch clear of the straight's
    /// rails and sleepers. The point machine sits on a long timber at the toe, on the straight side. Each branch lies a hair
    /// lower so the two ballast beds do not flicker, and rises to the next tile's bed where it leaves the switch.
    /// </summary>
    internal static void Switch(RailwayTrack main, IReadOnlyList<RailwayTrack> branches, int seed)
    {
        const float half = .152f, gap = .015f;
        var timbers = main.Ties().ToList();
        main.Body(false, false, seed);
        // A point clear of the straight's rails and of every timber, with a little gap.
        bool Clear(Vector3 p)
        {
            if (main.Distance(p) < (HalfGauge + gap) * tile) return false;
            foreach (var frame in timbers)
            {
                var d = p - frame.Row3.Xyz;
                float along = Vector3.Dot(d, frame.Row0.Xyz) / (tile * tile);
                float side = Vector3.Dot(d, frame.Row1.Xyz) / (tile * tile);
                if (Math.Abs(along) < .046f + gap && Math.Abs(side) < half + gap) return false;
            }
            return true;
        }
        foreach (var branch in branches)
        {
            // Each branch sleeper keeps its longest clear stretch.
            branch.Body(false, false, seed + 1, under: main, tieSpan: frame =>
            {
                (float From, float To) best = (0, 0);
                float start = float.NaN;
                for (float y = -half; y <= half + .001f; y += .01f)
                {
                    bool clear = y <= half && Clear(frame.Row3.Xyz + frame.Row1.Xyz * y);
                    if (clear && float.IsNaN(start)) start = y;
                    if ((!clear || y + .01f > half + .001f) && !float.IsNaN(start))
                    {
                        float end = clear ? y : y - .01f;
                        if (end - start > best.To - best.From) best = (start, end);
                        start = float.NaN;
                    }
                }
                return best.To - best.From >= .2f ? best : null;
            });
            // The toe is the branch end still on the straight; the machine goes on the side away from the branch.
            var (toe, far) = main.Distance(branch.sections[0].Head) < main.Distance(branch.sections[^1].Head)
                ? (branch.sections[0].Head, branch.sections[^1].Head) : (branch.sections[^1].Head, branch.sections[0].Head);
            var ties = timbers;
            if (ties.Count < 3) continue;
            var timber = ties.OrderBy(t => (t.Row3.Xyz - toe).LengthSquared).Skip(1).First();
            float side = -Math.Sign(Vector3.Dot(far - toe, timber.Row1.Xyz));
            float a = side * half, b = side * .36f;
            // Bedded into the shoulder, which falls away under it.
            Box(timber, new(-.023f, Math.Min(a, b), -.095f), new(.023f, Math.Max(a, b), -.021f), Color.FromArgb(92, 68, 50));
            var machine = (side < 0 ? Matrix4.CreateRotationZ(MathF.PI) : Matrix4.Identity) * timber;
            ModelParts.Put(Matrix4.CreateTranslation(0, .3f, 0) * machine, "rail-point-machine", "case");
            ModelParts.Put(Matrix4.CreateScale(1, 5.5f, 1) * Matrix4.CreateTranslation(0, .2f, 0) * machine, "rail-point-machine", "rod");
        }
    }

    // Horizontal distance from the centreline.
    private float Distance(Vector3 point)
    {
        float best = float.MaxValue;
        for (int i = 1; i < sections.Length; i++)
        {
            Vector2 a = sections[i - 1].Head.Xy, b = sections[i].Head.Xy, p = point.Xy, ab = b - a;
            float t = Math.Clamp(Vector2.Dot(p - a, ab) / Math.Max(ab.LengthSquared, 1e-12f), 0, 1);
            best = Math.Min(best, (p - (a + ab * t)).Length);
        }
        return best;
    }

    /// <summary>
    /// The track itself into the open batch: ballast bed and banks, rails and sleepers, closed at the ends asked for.
    /// <paramref name="seed"/> varies the sleepers' timber and places a distance post on every fourth piece.
    /// <paramref name="under"/> is the straight this branch's bed lies a hair below; <paramref name="tieSpan"/> gives each sleeper's ends across the
    /// track, or null to leave it out.
    /// </summary>
    // The deck modules include the rails, real flange gaps, and both approaches.
    private void CrossingDeck(float width)
    {
        const float metre = WorldScale.MetresToWorld;
        var frame = Matrix4.CreateScale(metre / tile) * Crossing(0);
        float metres = width / metre;
        int count = (int)Math.Ceiling(metres);
        float span = metres / count;
        for (int i = 0; i < count; i++)
            ModelParts.Put(Matrix4.CreateScale(span, 1, 1) * Matrix4.CreateTranslation((i + .5f) * span - metres / 2, 0, 0) * frame,
                "rail-crossing", "deck");
        bool twoLanes = width > TerrainMap.CrownWidth(RoadPaving.Macadam) * 1.01f;
        if (twoLanes) {
            float offset = .86f * WorldScale.LaneWidth / metre;
            foreach (int side in new[]{-1, 1})
                ModelParts.Put(Matrix4.CreateTranslation(side * offset, 0, .004f) * frame, "rail-crossing", "edge");
        }
        const float stop = 5.4f;
        float Height(float y) => (WorldScale.CrossingRise(y * metre) - WorldScale.RailHeadHeight) / metre;
        float slope = MathF.Atan((Height(stop + .14f) - Height(stop - .14f)) / .28f);
        foreach (int side in new[]{-1, 1}) {
            var marking = Matrix4.CreateScale(twoLanes ? 3f : 1.5f, 1, 1) * Matrix4.CreateRotationX(-slope)
                * Matrix4.CreateTranslation(0, -stop, Height(stop) + .008f) * Matrix4.CreateRotationZ(side > 0 ? 0 : MathF.PI);
            ModelParts.Put(marking * frame, "rail-crossing", "stop");
        }
    }

    /// <param name="road">Half the crossing width in rail model units.</param>
    internal void Body(bool closeStart, bool closeEnd, int seed = 0, RailwayTrack under = null, Func<Matrix4, (float From, float To)?> tieSpan = null,
        float road = 0)
    {
        var middle = sections[sections.Length / 2].Head;
        var along = (sections[^1].Head - sections[0].Head).Xy.Normalized();
        float Offset(Vector3 p) => MathF.Abs(Vector2.Dot((p - middle).Xy, along)) - road * tile;
        bool OnRoad(Vector3 p) => road > 0 && Offset(p) <= 0;
        if (road > 0) CrossingDeck(2 * road * tile);
        var up = Vector3.UnitZ * tile;
        // An end away from the straight meets the next tile's bed: sunk there, the ground would show through the step.
        Vector3 Drop(int i) => under == null || (i == 0 || i == sections.Length - 1) && under.Distance(sections[i].Head) > Shoulder * tile
            ? Vector3.Zero : up * .003f;
        var ballast = Color.FromArgb(153, 143, 125);
        var bank = Color.FromArgb(110, 102, 87);
        var web = Color.FromArgb(62, 59, 54);
        var steel = Color.FromArgb(220, 222, 211);
        var ballastShoulder = Color.FromArgb(132, 123, 108);
        var ballastFresh = Color.FromArgb(171, 163, 147);
        for (int i = 1; i < sections.Length; i++)
        {
            var a = sections[i - 1];
            var b = sections[i];
            Vector3 dropA = Drop(i - 1), dropB = Drop(i);
            // Only the bed sinks: rails and sleepers keep their height, so a branch's rails meet the next tile's without a step.
            void Strip(float y0, float z0, float y1, float z1, Color colour, bool sunk = true)
            {
                Vector3 da = sunk ? dropA : Vector3.Zero, db = sunk ? dropB : Vector3.Zero;
                Quad(a.Head + a.Left * y0 + up * z0 - da, b.Head + b.Left * y0 + up * z0 - db,
                    b.Head + b.Left * y1 + up * z1 - db, a.Head + a.Left * y1 + up * z1 - da, colour);
            }
            if (road > 0) {
                // Clip both ends at the actual panel edge, not the nearest eighth of a tile.
                float x = Offset(a.Head), y = Offset(b.Head);
                if (x <= 0 && y <= 0) continue;
                if (x < 0 || y < 0) {
                    float t = x / (x - y);
                    var cut = new Section(Vector3.Lerp(a.Head, b.Head, t), a.Left,
                        Vector3.Lerp(a.LeftToe, b.LeftToe, t), Vector3.Lerp(a.RightToe, b.RightToe, t));
                    Close(cut);
                    if (x < 0) a = cut; else b = cut;
                }
            }
            // Ballast bed: a flat crown between the sleepers' ends, then sloped shoulders a shade darker,
            // and the earth bank from the shoulder down to the toe.
            Strip(-Crown, CrownZ, Crown, CrownZ, ballast);
            Strip(Crown, CrownZ, Shoulder, ShoulderZ, ballastShoulder);
            Strip(-Shoulder, ShoulderZ, -Crown, CrownZ, ballastShoulder);
            // A faint grain on the crown: two lighter bands of fresh stone either side of the track.
            Strip(-.15f, -.0445f, -.11f, -.0445f, ballastFresh);
            Strip(.11f, -.0445f, .15f, -.0445f, ballastFresh);
            Quad(a.LeftToe, b.LeftToe, b.Head + b.Left * Shoulder + up * ShoulderZ - dropB, a.Head + a.Left * Shoulder + up * ShoulderZ - dropA, bank);
            Quad(a.RightToe, b.RightToe, b.Head - b.Left * Shoulder + up * ShoulderZ - dropB, a.Head - a.Left * Shoulder + up * ShoulderZ - dropA, bank);
            Rails();
            void Rails()
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    float y = HalfGauge * side;
                    // Flat-bottom rail: foot flange on the sleepers, web, and a bright running head.
                    Strip(y - .022f, -.0205f, y + .022f, -.0205f, web, false);
                    Strip(y - .017f, -.042f, y - .012f, 0, web, false);
                    Strip(y + .017f, -.042f, y + .012f, 0, web, false);
                    Strip(y - .012f, 0, y + .012f, 0, steel, false);
                }
            }
        }

        // A free end is closed: the bank, the ballast crown and each rail's section, so the hollow bed never shows.
        if (closeStart) Close(sections[0]);
        if (closeEnd) Close(sections[^1]);
        void Close(Section end)
        {
            Vector3 Cut(float y, float z) => end.Head + end.Left * y + up * z;
            Quad(end.LeftToe, Cut(Shoulder, ShoulderZ), Cut(-Shoulder, ShoulderZ), end.RightToe, bank);
            Quad(Cut(Shoulder, ShoulderZ), Cut(Crown, CrownZ), Cut(-Crown, CrownZ), Cut(-Shoulder, ShoulderZ), ballastShoulder);
            foreach (float y in new[] { -HalfGauge, HalfGauge })
            {
                Quad(Cut(y - .022f, -.0205f), Cut(y + .022f, -.0205f), Cut(y + .022f, -.045f), Cut(y - .022f, -.045f), web);
                Quad(Cut(y - .017f, -.042f), Cut(y + .017f, -.042f), Cut(y + .012f, 0), Cut(y - .012f, 0), web);
            }
        }

        var ties = new List<Matrix4>(Ties());
        for (int n = 0; n < ties.Count; n++)
        {
            var frame = ties[n];
            if (OnRoad(frame.Row3.Xyz) || (tieSpan == null ? (-.152f, .152f) : tieSpan(frame)) is not (float from, float to)) continue;
            int timber = (n + seed) % 3;
            ModelParts.Put(Matrix4.CreateScale(1, (to - from) / .304f, 1) * Matrix4.CreateTranslation(0, (from + to) * .5f, 0) * frame, "rail-sleeper", "timber",
                timber == 0 ? Color.FromArgb(100, 72, 53) : timber == 1 ? Color.FromArgb(84, 61, 47) : Color.FromArgb(92, 68, 50));
            ModelParts.Put(frame, "rail-sleeper", "plates");
            // A white distance post with a black cap on the shoulder of every fourth piece.
            if (seed % 4 == 0 && n == ties.Count / 2) ModelParts.Put(Matrix4.CreateTranslation(0, .198f, 0) * frame, "rail-distance-post");
        }
    }

    /// <summary>The line's two stations: the loading deck with its shed, and the receiving dock with its stop board.</summary>
    internal Vertex[] Geometry(bool simpleShed = true, bool loading = true, bool receiving = true) => DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads, () =>
    {
        if (loading) Deck(Shed, landingGround);
        if (simpleShed && loading) ModelParts.Put(Shed, "rail-shed");
        if (!receiving) return;
        Deck(receivingDock, receivingGround);
        ModelParts.Put(Matrix4.CreateRotationZ(MathF.PI) * Matrix4.CreateTranslation(.27f, -.01f, 0) * receivingDock, "rail-stop");

        void Deck(Matrix4 frame, float ground)
        {
            ModelParts.Put(frame, "rail-platform", "deck");
            float foot = (ground - frame.Row3.Z) / tile - .02f;
            // The foundation, one hundredth high in the file, reaches down to the ground.
            ModelParts.Put(Matrix4.CreateScale(1, 1, (-.034f - foot) / .01f) * Matrix4.CreateTranslation(0, 0, -.034f) * frame, "rail-platform", "foot");
        }
    });

    private static void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color colour)
    {
        DynamicPrimitiveBatch.Color4(colour);
        DynamicPrimitiveBatch.Vertex3(a); DynamicPrimitiveBatch.Vertex3(b);
        DynamicPrimitiveBatch.Vertex3(c); DynamicPrimitiveBatch.Vertex3(d);
    }
}
