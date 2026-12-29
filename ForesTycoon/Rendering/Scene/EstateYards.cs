using System;
using System.Collections.Generic;
using System.Drawing;
using OpenTK.Mathematics;

namespace ForesTycoon.Rendering
{
    /// <summary>
    /// The ground and borders of every building plot. A yard is as good as the best road at its gates: bare earth and rails,
    /// gravel and white rails, or slabs with a kerb and hedges. Each yard is built once and drawn from the GPU.
    /// </summary>
    internal sealed class EstateYards : IDisposable
    {
        internal enum Plot { Hall, Lot, Office, Plant }

        /// <summary>Widths beyond the running surface, in tiles; roads and yards share them so one edge runs round both.</summary>
        internal const float Kerb = .032f, Outline = .046f;
        private const float Inset = .1f, FenceInset = .045f, Gatepost = .075f, Reach = FenceInset + .03f;

        private sealed class Yard : IDisposable
        {
            internal readonly VertexBuffer Edge = new(PrimitiveTopology.Triangles), Ground = new(PrimitiveTopology.Triangles), Apron = new(PrimitiveTopology.Triangles), Marks = new(PrimitiveTopology.Triangles), Props = new(PrimitiveTopology.Triangles);
            internal (RoadPaving Paving, ulong Version, bool Working) State;
            internal Vector3 Centre;
            internal float Radius;
            internal bool Ready;
            internal int Seen;
            public void Dispose() { Edge.Dispose(); Ground.Dispose(); Apron.Dispose(); Marks.Dispose(); Props.Dispose(); }
        }

        private readonly Dictionary<int, Yard> yards = new();
        private readonly List<int> gone = new();
        private int frame;
        internal int Rebuilds { get; private set; }

        internal static Color KerbColor(RoadPaving paving) => paving switch
        {
            RoadPaving.Asphalt or RoadPaving.Public => Color.FromArgb(214, 206, 187), RoadPaving.Macadam or RoadPaving.NarrowAsphalt => Color.FromArgb(134, 122, 99), _ => Color.FromArgb(101, 76, 47)
        };
        internal static readonly Color OutlineColor = Color.FromArgb(74, 82, 42);
        private static readonly Color Slab = Color.FromArgb(166, 158, 142);

        internal void DrawGround(Terrain terrain, ForestryLogistics logistics)
        {
            Prepare(terrain, logistics);
            using var blend = RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false);
            foreach (var yard in yards.Values) {
                if (!RenderDevice.ObjectVisible(yard.Centre, yard.Radius)) continue;
                ForestMachineRenderer.SetKind(SurfaceKind.RoadShoulder);
                yard.Edge.DrawArray();
                ForestMachineRenderer.SetKind(yard.State.Paving switch {
                    RoadPaving.Asphalt => SurfaceKind.Structure, RoadPaving.Macadam => SurfaceKind.Macadam, _ => SurfaceKind.Track });
                yard.Ground.DrawArray();
                if (yard.State.Paving == RoadPaving.Asphalt) ForestMachineRenderer.SetKind(SurfaceKind.Road);
                yard.Apron.DrawArray();
                ForestMachineRenderer.SetKind(SurfaceKind.Structure);
                yard.Marks.DrawArray();
            }
        }

        internal void DrawProps()
        {
            ForestMachineRenderer.SetKind(SurfaceKind.Structure);
            foreach (var yard in yards.Values)
                if (yard.Props.VertexCount > 0 && RenderDevice.ObjectVisible(yard.Centre, yard.Radius)) yard.Props.DrawArray();
        }

        private void Prepare(Terrain terrain, ForestryLogistics logistics)
        {
            frame++; Rebuilds = 0;
            if (logistics != null) {
                foreach (var depot in logistics.Depots) if (depot.Footprint != null) Visit(depot.Footprint, depot.Hall != null ? Plot.Lot : Plot.Hall, depot.Compact ? null : depot, true);
                foreach (var office in logistics.Offices) Visit(office.Footprint, Plot.Office, null, true);
                foreach (var mill in logistics.Mills) if (mill.Footprint != null) Visit(mill.Footprint, Plot.Plant, null, mill.Works is not { Operational: false });
            }
            foreach (var (id, yard) in yards) if (yard.Seen != frame) { yard.Dispose(); gone.Add(id); }
            foreach (int id in gone) yards.Remove(id);
            gone.Clear();

            void Visit(int[] cells, Plot plot, Depot depot, bool working)
            {
                if (cells.Length == 0) return;
                if (!yards.TryGetValue(cells[0], out var yard)) yards.Add(cells[0], yard = new());
                yard.Seen = frame;
                // A building site has a bare yard until the plant works.
                var state = (working ? terrain.Map.YardPaving(cells) : RoadPaving.Dirt, terrain.Map.NavigationVersion, working);
                if (yard.Ready && yard.State == state) return;
                var shape = new Shape(terrain.Map, cells, plot, state.Item1);
                yard.Edge.SetData(shape.Edge(), false);
                yard.Ground.SetData(shape.Ground(), false);
                yard.Apron.SetData(shape.Apron(), false);
                yard.Marks.SetData(shape.Marks(depot), false);
                yard.Props.SetData(working ? shape.Props(depot) : [], false);
                yard.State = state; yard.Ready = true;
                yard.Centre = shape.At(shape.N * .5f, shape.N * .5f, 0); yard.Radius = shape.Tile * (shape.N * .75f + .6f);
                Rebuilds++;
            }
        }

        public void Dispose() { foreach (var yard in yards.Values) yard.Dispose(); yards.Clear(); }

        /// <summary>One plot in tiles from its first corner; a side counts as in <see cref="TerrainMap.FrontSide"/>.</summary>
        internal sealed class Shape
        {
            private readonly TerrainMap map;
            private readonly int[] cells;
            private readonly Plot plot;
            private readonly RoadPaving paving;
            private readonly Vector3 origin;
            private readonly List<(int Side, int Along, int Road, float Half)> gates = new();
            private readonly List<(int Side, float From, float To, int Road, float Half)> aprons = new();
            internal int N { get; }
            internal float Tile { get; }
            internal int Gates => gates.Count;
            internal int Aprons => aprons.Count;

            internal Shape(TerrainMap map, int[] cells, Plot plot, RoadPaving paving)
            {
                this.map = map; this.cells = cells; this.plot = plot; this.paving = paving;
                N = (int)Math.Round(Math.Sqrt(cells.Length)); Tile = map.TileWidth;
                var first = TileOf(cells[0]);
                origin = new(first.W.xPos, first.W.yPos, first.W.zPos);
                for (int side = 0; side < 4; side++)
                    for (int along = 0; along < N; along++)
                        if (Outer(side, along) is var road && road >= 0 && map.IsGate(Cell(side, along), road))
                            gates.Add((side, along, road, (map.IsRoadTile(road) ? map.PavedWidth(road, centre: false) : TerrainMap.SurfaceWidth(RoadPaving.Dirt)) / Tile * .5f));
                // Two gates side by side leave no room for a verge: the plot opens to the road along both.
                for (int i = 1; i < gates.Count; i++) {
                    var (a, b) = (gates[i - 1], gates[i]);
                    if (a.Side == b.Side && b.Along == a.Along + 1 && Beside(a.Side, a.Road) && Beside(b.Side, b.Road) && map.AreNetworkNeighbours(a.Road, b.Road))
                        aprons.Add((a.Side, a.Along + .5f, b.Along + .5f, a.Road, Math.Min(a.Half, b.Half)));
                }
            }

            // A level road along this side of the plot: its verge can carry an apron, flowers or a lamp.
            private bool Beside(int side, int road)
            {
                if (road < 0 || !map.IsRoadTile(road) || map.IsRail(road)) return false;
                var along = side % 2 == 0 ? RoadEdge.SE | RoadEdge.NW : RoadEdge.WS | RoadEdge.EN;
                if ((map.GetNetworkEdges(road) & along) == 0) return false;
                map.GetSurfaceCorners(TileOf(road), out var w, out var s, out var e, out var n);
                return Level(w) && Level(s) && Level(e) && Level(n);
                bool Level(Vector3 corner) => Math.Abs(corner.Z - origin.Z) < .05f;
            }

            private Tile TileOf(int id) => map.GetTile(id / map.Settings.TileRows, id % map.Settings.TileRows);
            private int Cell(int side, int along) => side switch { 0 => cells[along], 1 => cells[along * N + N - 1], 2 => cells[(N - 1) * N + along], _ => cells[along * N] };
            private int Outer(int side, int along)
            {
                int size = map.Settings.TileRows, cell = Cell(side, along), u = cell / size, v = cell % size;
                (u, v) = side switch { 0 => (u, v - 1), 1 => (u + 1, v), 2 => (u, v + 1), _ => (u - 1, v) };
                return map.CheckTile(u, v) ? u * size + v : -1;
            }

            /// <summary>A place along a side, <paramref name="depth"/> tiles into the plot.</summary>
            private Vector2 On(int side, float along, float depth) => side switch
            { 0 => new(along, depth), 1 => new(N - depth, along), 2 => new(along, N - depth), _ => new(depth, along) };
            internal Vector3 At(float x, float y, float z) => new(origin.X + x * Tile, origin.Y + y * Tile, origin.Z + z);

            /// <summary>The kerb and its outline, below the paved ground: the same bands as along a road.</summary>
            internal Vertex[] Edge() => DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads, () => {
                Layer(Outline, OutlineColor); Layer(Kerb, KerbColor(paving));
            });
            internal Vertex[] Ground() => DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads, () =>
                Layer(0, paving == RoadPaving.Asphalt ? Slab : Terrain.RoadBaseColor(paving)));

            // The plot grown by a band: a rounded square and a mouth at each gate that leaves the border as wide as the road.
            private void Layer(float band, Color colour)
            {
                const int steps = 12;
                const float overlap = .02f, seam = .004f;
                DynamicPrimitiveBatch.Color4(colour);
                float far = N - Inset;
                Vector2 middle = new(N * .5f), first = default, last = default;
                for (int corner = 0; corner < 4; corner++) {
                    float radius = CornerRadius(corner);
                    var centre = new Vector2(corner is 1 or 2 ? far - radius : Inset + radius, corner >= 2 ? far - radius : Inset + radius);
                    for (int i = 0; i <= steps; i++) {
                        var (sin, cos) = MathF.SinCos((corner + 2 + (float)i / steps) * MathF.PI / 2);
                        var point = centre + new Vector2(cos, sin) * (radius + band);
                        if (corner == 0 && i == 0) first = point; else Quad(middle, last, point, middle);
                        last = point;
                    }
                }
                Quad(middle, last, first, middle);
                foreach (var gate in gates) {
                    float x = gate.Along + .5f, reach = Flare(gate.Half), wide = gate.Half + band, depth = -seam;
                    for (int i = 0; i <= steps + 1; i++) {
                        var (sin, cos) = MathF.SinCos(Math.Min(i, steps) * MathF.PI / 2 / steps);
                        float nextWide = gate.Half + reach - Math.Max(0, reach - band) * cos, nextDepth = i > steps ? Inset + overlap : (Inset - band) * sin;
                        Quad(On(gate.Side, x - wide, depth), On(gate.Side, x + wide, depth), On(gate.Side, x + nextWide, nextDepth), On(gate.Side, x - nextWide, nextDepth));
                        wide = nextWide; depth = nextDepth;
                    }
                }
                foreach (var apron in aprons)
                    Quad(On(apron.Side, apron.From, -seam), On(apron.Side, apron.To, -seam), On(apron.Side, apron.To, Inset + overlap), On(apron.Side, apron.From, Inset + overlap));
            }
            private static float Flare(float half) => Math.Clamp(.5f - half - Inset, 0, Inset);
            // Corners run from the first cell towards side 0's far end. One beside a gate is tighter, so that the mouth starts on a straight edge.
            private float CornerRadius(int corner)
            {
                float radius = paving == RoadPaving.Asphalt ? .1f : .24f;
                foreach (var gate in gates) {
                    bool near = gate.Along == 0 && corner == (gate.Side switch { 0 => 0, 1 => 1, 2 => 3, _ => 0 });
                    bool end = gate.Along == N - 1 && corner == (gate.Side switch { 0 => 1, 1 => 2, 2 => 2, _ => 3 });
                    if (near || end) radius = Math.Min(radius, Math.Max(0, .5f - gate.Half - Flare(gate.Half) - Inset));
                }
                return radius;
            }

            private static float Smooth(float from, float to, float x) { x = Math.Clamp((x - from) / (to - from), 0, 1); return x * x * (3 - 2 * x); }
            // Over the verge between two gates, up to the near edge of the road, whose own surface stays on view.
            internal Vertex[] Apron() => DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads, () => {
                DynamicPrimitiveBatch.Color4(Terrain.RoadBaseColor(paving));
                foreach (var apron in aprons) {
                    float reach = .5f - apron.Half + .02f;
                    Quad(On(apron.Side, apron.From, 0), On(apron.Side, apron.To, 0), On(apron.Side, apron.To, -reach), On(apron.Side, apron.From, -reach));
                }
            });
            private void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float z = .012f)
            {
                DynamicPrimitiveBatch.Vertex3(At(a.X, a.Y, z)); DynamicPrimitiveBatch.Vertex3(At(b.X, b.Y, z));
                DynamicPrimitiveBatch.Vertex3(At(c.X, c.Y, z)); DynamicPrimitiveBatch.Vertex3(At(d.X, d.Y, z));
            }

            // Slab joints, wheel paths from the gates and painted parking places.
            internal Vertex[] Marks(Depot depot) => DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads, () => {
                if (paving == RoadPaving.Asphalt) {
                    DynamicPrimitiveBatch.Color4(Color.FromArgb(150, 128, 120, 105));
                    float from = Inset + .01f, to = N - Inset - .01f;
                    for (float at = .5f; at < N; at += .5f) {
                        Quad(new(at - .006f, from), new(at + .006f, from), new(at + .006f, to), new(at - .006f, to), .014f);
                        Quad(new(from, at - .006f), new(to, at - .006f), new(to, at + .006f), new(from, at + .006f), .014f);
                    }
                }
                var rut = paving switch { RoadPaving.Asphalt => Color.FromArgb(46, 96, 88, 76), RoadPaving.Macadam => Color.FromArgb(80, 122, 107, 80), _ => Color.FromArgb(130, 94, 69, 43) };
                foreach (var gate in gates) {
                    float x = gate.Along + .5f, end = plot is Plot.Hall or Plot.Lot ? N * .5f : .45f;
                    float bend = plot is Plot.Hall or Plot.Lot ? Math.Clamp(N * .5f - x, -.3f, .3f) : 0;
                    DynamicPrimitiveBatch.Color4(rut);
                    foreach (float track in new[] { -.075f, .075f })
                        for (int i = 0; i < 8; i++) {
                            float a = x + bend * Smooth(0, 1, i / 8f) + track, b = x + bend * Smooth(0, 1, (i + 1) / 8f) + track;
                            Quad(On(gate.Side, a - .02f, end * i / 8), On(gate.Side, a + .02f, end * i / 8), On(gate.Side, b + .02f, end * (i + 1) / 8), On(gate.Side, b - .02f, end * (i + 1) / 8), .015f);
                        }
                }
                if (depot == null || paving != RoadPaving.Asphalt) return;
                DynamicPrimitiveBatch.Color4(Color.FromArgb(244, 240, 226));
                foreach (float x in Dividers()) {
                    float bay = Depot.LocalBay(0, plot == Plot.Lot).Y;
                    Quad(Local(x - .012f, bay - .5f), Local(x + .012f, bay - .5f), Local(x + .012f, bay + .5f), Local(x - .012f, bay + .5f), .016f);
                }
                Vector2 Local(float x, float y) => Turned(depot, x, y);
            });
            // The edge of a small lot already bounds its outer bays.
            private IEnumerable<float> Dividers()
            {
                for (int i = 0; i <= Depot.Places; i++)
                    if ((i - Depot.Places / 2f) * Depot.BayWidth is var x && Math.Abs(x) < N * .5f - Inset) yield return x;
            }
            // The parking bays' own frame: x along the front, y away from it.
            private Vector2 Turned(Depot depot, float x, float y)
            {
                var (sin, cos) = MathF.SinCos(depot.YardAngle(map));
                return new(N * .5f + x * cos - y * sin, N * .5f + x * sin + y * cos);
            }

            internal Vertex[] Props(Depot depot) => DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads, () => {
                const float metre = WorldScale.MetresToWorld;
                bool rich = paving == RoadPaving.Asphalt;
                Color? white = paving == RoadPaving.Macadam ? Color.FromArgb(232, 227, 212) : null;
                var borders = Borders();
                foreach (var (side, from, to) in borders) {
                    Vector2 a = On(side, from, FenceInset), b = On(side, to, FenceInset);
                    if (rich) {
                        // A corner piece turns the hedge in one body; the straight run starts where its metre long leg ends.
                        var leg = Vector2.Normalize(b - a) * (metre / Tile);
                        bool first = Corner(a, leg), last = Corner(b, -leg);
                        Stretch("yard-hedge", first ? a + leg : a, last ? b - leg : b);
                        continue;
                    }
                    int bays = Math.Max(1, (int)Math.Round((to - from) / .3f));
                    for (int i = 0; i <= bays; i++) Stand("yard-post", Vector2.Lerp(a, b, (float)i / bays), tint: white);
                    Stretch("yard-rail", a, b, white);
                }
                if (depot != null) {
                    float back = Depot.LocalBay(0, plot == Plot.Lot).Y + Depot.BayDepth / 2;
                    // Low logs end at the back of the bays: a rig swings in over the open front.
                    if (!rich) foreach (float x in Dividers()) Stretch("yard-log", Turned(depot, x, back - .3f), Turned(depot, x, back));
                    if (paving != RoadPaving.Dirt)
                        for (int i = 0; i < Depot.Places; i++) {
                            float x = Depot.LocalBay(i).X;
                            Stretch("yard-log", Turned(depot, x - .13f, back), Turned(depot, x + .13f, back), rich ? Color.FromArgb(220, 168, 54) : null);
                        }
                    float corner = N * .5f - .19f;
                    Stand("yard-shrub", Turned(depot, -corner, corner));
                    if (plot == Plot.Lot) Stand("yard-shrub", Turned(depot, corner, corner));
                }
                if (!rich || plot == Plot.Plant) return;
                foreach (var gate in gates)
                    foreach (float x in new[] { gate.Along + .5f - gate.Half - Gatepost, gate.Along + .5f + gate.Half + Gatepost })
                        if (x > .02f && x < N - .02f) Stand("yard-gatepost", On(gate.Side, x, FenceInset));
                bool lamp = false;
                foreach (int side in GateSides())
                    for (int along = 0; along < N; along++) {
                        int road = Outer(side, along);
                        if (IsGate(side, along) || !Beside(side, road) || TerrainMap.CountEdges(map.GetVisibleArms(road)) != 2) continue;
                        float turn = side * MathF.PI / 2;
                        Stand("yard-flowers", On(side, along + .5f, -.11f), turn);
                        if (!lamp) Stand("yard-lamp", On(side, along + .72f, -.11f), turn - MathF.PI / 2);
                        lamp = true;
                    }

                // Each corner is met by two runs; the one whose left hand holds the other places the piece.
                bool Corner(Vector2 at, Vector2 leg)
                {
                    foreach (var (side, from, to) in borders)
                        foreach (var (end, other) in new[] { (from, to), (to, from) }) {
                            if ((On(side, end, FenceInset) - at).Length > .001f) continue;
                            float turn = Vector2.PerpDot(leg, On(side, other, FenceInset) - at);
                            if (Math.Abs(turn) < .001f) continue;
                            if (turn > 0) Stand("yard-hedge-corner", at, MathF.Atan2(leg.Y, leg.X));
                            return true;
                        }
                    return false;
                }
                Matrix4 Place(Vector2 at) => Matrix4.CreateTranslation(At(at.X, at.Y, .01f));
                void Stand(string model, Vector2 at, float turn = 0, Color? tint = null) =>
                    ModelParts.Put(Matrix4.CreateScale(metre) * Matrix4.CreateRotationZ(turn) * Place(at), model, tint: tint);
                void Stretch(string model, Vector2 a, Vector2 b, Color? tint = null) =>
                    ModelParts.Put(Matrix4.CreateScale((b - a).Length * Tile, metre, metre) * Matrix4.CreateRotationZ(MathF.Atan2(b.Y - a.Y, b.X - a.X)) * Place(a), model, tint: tint);
            });

            private bool IsGate(int side, int along) => gates.Exists(gate => gate.Side == side && gate.Along == along);
            private IEnumerable<int> GateSides() { for (int side = 0; side < 4; side++) if (gates.Exists(gate => gate.Side == side)) yield return side; }

            /// <summary>
            /// The fenced stretches: never across a gate, towards another building or along a railway. Bare yards and plants
            /// stay open along the whole side of their gates. Beside another building a fence runs on until it meets that one's.
            /// </summary>
            internal List<(int Side, float From, float To)> Borders()
            {
                var result = new List<(int Side, float From, float To)>();
                for (int side = 0; side < 4; side++) {
                    if ((paving == RoadPaving.Dirt || plot == Plot.Plant) && gates.Exists(gate => gate.Side == side)) continue;
                    int corner = side is 0 or 3 ? 0 : N - 1;
                    float from = Built(Outer(side % 2 == 0 ? 3 : 0, corner)) ? -Reach : FenceInset;
                    for (int along = 0; along < N; along++) {
                        int outer = Outer(side, along);
                        if (Blocked(outer)) {
                            float reach = Built(outer) ? Reach : 0;
                            if (along > 0 && !Blocked(Outer(side, along - 1))) Close(along + reach);
                            from = along + 1 - reach; continue;
                        }
                        int gate = gates.FindIndex(g => g.Side == side && g.Along == along);
                        if (gate < 0) continue;
                        float half = gates[gate].Half + (paving == RoadPaving.Asphalt && plot != Plot.Plant ? Gatepost : .11f);
                        Close(along + .5f - half); from = along + .5f + half;
                    }
                    if (!Blocked(Outer(side, N - 1))) Close(Built(Outer(side % 2 == 0 ? 1 : 2, corner)) ? N + Reach : N - FenceInset);
                    void Close(float to) { if (to - from > .08f) result.Add((side, from, to)); }
                }
                return result;
                bool Built(int outer) => outer >= 0 && map.IsBuildingTile(outer);
                bool Blocked(int outer) => Built(outer) || outer >= 0 && map.IsRail(outer);
            }
        }
    }
}
