using System;
using System.Drawing;
using OpenTK.Mathematics;
using static ForesTycoon.VehicleCargoGeometry;

namespace ForesTycoon;

/// <summary>One centreline for the track mesh and the wheel contacts, measured along the rails.</summary>
internal sealed class RailwayTrack
{
    private const int Steps = 8;
    internal const float HalfGauge = .1f;
    // Outer width of the formation equals the road surface (Terrain.RoadSurfaceWidthFactor).
    internal const float HalfFormation = .31f;
    private readonly float tile;
    private readonly int lastTile;
    private readonly int[] route;
    private readonly Section[] sections;
    private readonly float[] distances;
    // Level crossings by tile index: flush rails in timber panels instead of ballast and sleepers.
    private readonly bool[] level;
    // A piece ending on a switch stops at the tile centre, open into the through track.
    private readonly bool switchStart, switchEnd;
    private readonly Matrix4 receivingDock;
    private readonly float landingGround, receivingGround;
    internal readonly Matrix4 Shed;
    private readonly record struct Section(Vector3 Head, Vector3 Left, Vector3 LeftToe, Vector3 RightToe);

    internal RailwayTrack(Terrain terrain, int[] tiles)
    {
        tile = Math.Min(terrain.TileWidth, terrain.TileHeight);
        route = tiles;
        lastTile = tiles.Length - 1;
        sections = new Section[tiles.Length * Steps + 1];
        distances = new float[sections.Length];
        level = Array.ConvertAll(tiles, terrain.Map.IsLevelCrossing);
        switchStart = terrain.Map.IsRailJunction(tiles[0]);
        switchEnd = terrain.Map.IsRailJunction(tiles[^1]);
        Vector3 Centre(int i)
        {
            terrain.Map.TryGetTileCenter(tiles[i], out var p);
            return p;
        }
        for (int i = 0; i < tiles.Length; i++)
        {
            var c = Centre(i);
            var bed = terrain.Map.HasRailBed(tiles[i]) ? terrain.Map.Tiles[tiles[i]] : null;
            Vector2 entry = i > 0 ? (c - Centre(i - 1)).Xy : (Centre(1) - c).Xy;
            Vector2 exit = i + 1 < tiles.Length ? (Centre(i + 1) - c).Xy : entry;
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
                        (p.X - bed.W.xPos) / terrain.TileWidth, (p.Y - bed.W.yPos) / terrain.TileHeight));
                    return new Vector3(p.X, p.Y, terrain.TryGetVisualGround(p.X, p.Y, out var z) ? z : c.Z);
                }
                // Keep both rails level on cross slopes. The ballast tapers down to the actual bank.
                float z = Math.Max(Ground(0).Z, Math.Max(Ground(.23f).Z, Ground(-.23f).Z));
                // Rails sink to the road deck on a crossing, easing down over the half tile before it.
                float near = level[i] ? 0 : Math.Min(i + 1 < tiles.Length && level[i + 1] ? 1 - t : 1,
                    i > 0 && level[i - 1] ? t : 1);
                var head = new Vector3(xy.X, xy.Y, z + (.068f - .058f * Math.Clamp(1 - 2 * near, 0, 1)) * tile);
                int k = i * Steps + j;
                sections[k] = new(head, left, Ground(.33f), Ground(-.33f));
                if (k > 0) distances[k] = distances[k - 1] + (head - sections[k - 1].Head).Length;
            }
        }
        Shed = Platform(Steps / 2);
        receivingDock = Platform(lastTile * Steps + Steps / 2);
        landingGround = terrain.Map.Tiles[tiles[0]].Low * terrain.Map.TileSizeM;
        receivingGround = terrain.Map.Tiles[tiles[^1]].Low * terrain.Map.TileSizeM;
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

    /// <summary>At the rail head in the middle of tile <paramref name="i"/>: X along the rails, Y along the crossing road.</summary>
    internal Matrix4 Crossing(int i) => Frame(sections[i * Steps + Steps / 2 - 1].Head, sections[i * Steps + Steps / 2 + 1].Head);

    internal (Matrix4 Engine, Matrix4 Wagon) Train(double position)
    {
        // The simulation's TrainGeometry places the train; this only maps its tile index onto the measured rails.
        // The locomotive pulls towards the mill and pushes the wagon back without flipping at either end.
        float centre = Along(TrainGeometry.Index(route, TrainGeometry.Centre(route, position)));
        Matrix4 Car(float offset, float halfBase) => Frame(Contact(centre + (offset - halfBase) * tile),
            Contact(centre + (offset + halfBase) * tile));
        var engine = Car(TrainGeometry.EngineOffset, TrainGeometry.EngineHalfBase);
        var wagon = Car(TrainGeometry.WagonOffset, TrainGeometry.WagonHalfBase);
        // Open the coupling on tight bends so the inner corners of the cars clear each other.
        float bend = 1 - Vector3.Dot(engine.Row0.Xyz, wagon.Row0.Xyz) / (tile * tile);
        if (bend > .001f)
        {
            engine = Car(TrainGeometry.EngineOffset + TrainGeometry.BendGap * bend, TrainGeometry.EngineHalfBase);
            wagon = Car(TrainGeometry.WagonOffset - TrainGeometry.BendGap * bend, TrainGeometry.WagonHalfBase);
        }
        return (engine, wagon);
    }

    // Distance along the rails to route index x: each tile's sections are spread evenly along it.
    private float Along(double x)
    {
        float k = (float)Math.Clamp((x + .5) * Steps, 0, sections.Length - 1);
        int i = Math.Min((int)k, sections.Length - 2);
        return distances[i] + (k - i) * (distances[i + 1] - distances[i]);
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

    internal Vertex[] Geometry(bool simpleShed = true, bool loading = true, bool receiving = true) => DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads, () =>
    {
        var up = Vector3.UnitZ * tile;
        var ballast = Color.FromArgb(153, 143, 125);
        var bank = Color.FromArgb(110, 102, 87);
        var web = Color.FromArgb(62, 59, 54);
        var steel = Color.FromArgb(220, 222, 211);
        var ballastShoulder = Color.FromArgb(132, 123, 108);
        var ballastFresh = Color.FromArgb(171, 163, 147);
        var plate = Color.FromArgb(48, 46, 43);
        var panel = Color.FromArgb(58, 47, 38);
        for (int i = 1; i < sections.Length; i++)
        {
            var a = sections[i - 1];
            var b = sections[i];
            if (switchStart && i <= Steps / 2 || switchEnd && i > sections.Length - 1 - Steps / 2) continue;
            void Strip(float y0, float z0, float y1, float z1, Color colour)
            {
                Quad(a.Head + a.Left * y0 + up * z0, b.Head + b.Left * y0 + up * z0,
                    b.Head + b.Left * y1 + up * z1, a.Head + a.Left * y1 + up * z1, colour);
            }
            if (level[(i - 1) / Steps])
            {
                // Timber panels between and beside the rails, flangeways left open; the road shows around them.
                Strip(-HalfGauge + .025f, -.003f, HalfGauge - .025f, -.003f, panel);
                for (int side = -1; side <= 1; side += 2)
                {
                    Strip(side * (HalfGauge + .015f), -.003f, side * (HalfGauge + .04f), -.003f, panel);
                    Strip(side * HalfGauge - .012f, 0, side * HalfGauge + .012f, 0, steel);
                }
                continue;
            }
            // Ballast bed: a flat crown between the sleepers' ends, then sloped shoulders a shade darker,
            // and the earth bank from the shoulder down to the toe.
            Strip(-.23f, -.045f, .23f, -.045f, ballast);
            Strip(.23f, -.045f, HalfFormation, -.072f, ballastShoulder);
            Strip(-HalfFormation, -.072f, -.23f, -.045f, ballastShoulder);
            // A faint grain on the crown: two lighter bands of fresh stone either side of the track.
            Strip(-.22f, -.0445f, -.16f, -.0445f, ballastFresh);
            Strip(.16f, -.0445f, .22f, -.0445f, ballastFresh);
            Quad(a.LeftToe, b.LeftToe, b.Head + b.Left * HalfFormation - up * .072f, a.Head + a.Left * HalfFormation - up * .072f, bank);
            Quad(a.RightToe, b.RightToe, b.Head - b.Left * HalfFormation - up * .072f, a.Head - a.Left * HalfFormation - up * .072f, bank);
            for (int side = -1; side <= 1; side += 2)
            {
                float y = HalfGauge * side;
                // Flat-bottom rail: foot flange on the sleepers, web, and a bright running head.
                Strip(y - .022f, -.0205f, y + .022f, -.0205f, web);
                Strip(y - .017f, -.042f, y - .012f, 0, web);
                Strip(y + .017f, -.042f, y + .012f, 0, web);
                Strip(y - .012f, 0, y + .012f, 0, steel);
            }
        }

        // Both ends of the line are closed: the bank, the ballast crown and each rail's section, so the hollow bed never shows.
        foreach (var end in new[] { sections[0], sections[^1] })
        {
            if (end == sections[0] ? switchStart : switchEnd) continue;
            Vector3 Cut(float y, float z) => end.Head + end.Left * y + up * z;
            Quad(end.LeftToe, Cut(HalfFormation, -.072f), Cut(-HalfFormation, -.072f), end.RightToe, bank);
            Quad(Cut(HalfFormation, -.072f), Cut(.23f, -.045f), Cut(-.23f, -.045f), Cut(-HalfFormation, -.072f), ballastShoulder);
            foreach (float y in new[] { -HalfGauge, HalfGauge })
            {
                Quad(Cut(y - .022f, -.0205f), Cut(y + .022f, -.0205f), Cut(y + .022f, -.045f), Cut(y - .022f, -.045f), web);
                Quad(Cut(y - .017f, -.042f), Cut(y + .017f, -.042f), Cut(y + .012f, 0), Cut(y - .012f, 0), web);
            }
        }

        int ties = (int)Math.Round(distances[^1] / (.1f * tile));
        for (int i = 0; i < ties; i++)
        {
            float d = distances[^1] * (i + .5f) / ties;
            int at = Array.BinarySearch(distances, d);
            int section = Math.Max(at < 0 ? ~at - 1 : at, 0);
            if (level[section / Steps] || switchStart && section < Steps / 2 || switchEnd && section >= sections.Length - 1 - Steps / 2) continue;
            var frame = Frame(Contact(d - tile * .025f), Contact(d + tile * .025f));
            Box(frame, new(-.023f, -.2f, -.052f), new(.023f, .2f, -.021f),
                i % 3 == 0 ? Color.FromArgb(100, 72, 53) : i % 3 == 1 ? Color.FromArgb(84, 61, 47) : Color.FromArgb(92, 68, 50));
            // Tie plates under both rails.
            foreach (float y in new[] { -HalfGauge, HalfGauge })
                Box(frame, new(-.02f, y - .03f, -.0215f), new(.02f, y + .03f, -.0195f), plate);
            // A white distance post with a black cap on the shoulder every forty sleepers.
            if (i % 40 == 20)
            {
                Box(frame, new(-.008f, .27f, -.07f), new(.008f, .286f, .06f), Color.FromArgb(236, 234, 226));
                Box(frame, new(-.009f, .269f, .045f), new(.009f, .287f, .062f), Color.FromArgb(30, 30, 32));
            }
        }
        if (loading) Deck(Shed, landingGround);
        if (simpleShed && loading)
        {
            Box(Shed, new(-.29f, -.084f, 0), new(.29f, .084f, .12f), Color.FromArgb(201, 193, 159));
            Gable(Shed, new(-.31f, -.10f, .12f), new(.31f, .10f, .185f), Color.FromArgb(52, 104, 78));
            Box(Shed, new(-.084f, -.086f, 0), new(.084f, -.08f, .106f), web);
        }
        if (!receiving) return;
        Deck(receivingDock, receivingGround);
        // A red and white stop board at the receiving dock.
        Box(receivingDock, new(.26f, -.02f, 0), new(.28f, 0, .282f), web);
        Box(receivingDock, new(.20f, -.036f, .196f), new(.34f, -.012f, .286f), Color.FromArgb(211, 59, 39));
        Box(receivingDock, new(.215f, -.04f, .23f), new(.325f, -.01f, .25f), Color.FromArgb(242, 232, 199));

        void Deck(Matrix4 frame, float ground)
        {
            float foot = (ground - frame.Row3.Z) / tile - .02f;
            Box(frame, new(-.39f, -.108f, foot), new(.39f, .108f, -.034f), Color.FromArgb(110, 97, 80));
            Box(frame, new(-.405f, -.12f, -.038f), new(.405f, .12f, 0), Color.FromArgb(184, 164, 129));
            Box(frame, new(-.405f, -.122f, -.03f), new(.405f, -.104f, .003f), Color.FromArgb(232, 172, 65));
        }
        static void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color colour)
        {
            DynamicPrimitiveBatch.Color4(colour);
            DynamicPrimitiveBatch.Vertex3(a); DynamicPrimitiveBatch.Vertex3(b);
            DynamicPrimitiveBatch.Vertex3(c); DynamicPrimitiveBatch.Vertex3(d);
        }
    });
}
