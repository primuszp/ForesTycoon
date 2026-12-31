using System;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    // Road foundations keep their heights after terrain edits. Resurfacing can change the lanes.
    sealed partial class VehicleRoadRoute
    {
        private readonly Vector3[] centers;
        private readonly Vector2[] gradients;
        private readonly int[] bendStart, bendEnd;
        private readonly Func<int, PlanPoint> centreAt;
        private readonly Func<int, bool> cornerAt;
        public int Last => centers.Length - 1;
        public float TileLength { get; }
        /// <summary>Forest roads are gravel until road building offers surface types.</summary>
        internal RoadSurface Surface { get; init; } = RoadSurface.Gravel;
        /// <summary>Tiles with a single lane, where a truck drives in the middle.</summary>
        internal bool[] SingleLane { get; set; }
        /// <summary>Tiles of a receiving lane: one-way, so a truck drives in the middle and always stops on the same line.</summary>
        private bool[] oneWay;

        internal System.Collections.Generic.IEnumerable<int> RefreshLanesWork(TerrainMap map, int[] route)
        {
            SingleLane ??= new bool[route.Length];
            oneWay = Array.Exists(route, map.IsLaneTile) ? Array.ConvertAll(route, map.IsLaneTile) : null;
            for (int i = 0; i < route.Length; i++) {
                yield return 1;
                SingleLane[i] = !map.IsRoadTile(route[i]) || !map.GetRoadPaving(route[i]).TwoLanes() && !map.HasPassingWidth(route[i]);
            }
        }

        /// <summary>Captures the frozen road geometry of <paramref name="route"/> from the map.</summary>
        internal static VehicleRoadRoute Create(TerrainMap map, int[] route)
        {
            var result = new WorkResult<VehicleRoadRoute>();
            SimulationWork.Complete(CreateWork(map, route, result));
            return result.Value;
        }

        internal static System.Collections.Generic.IEnumerable<int> CreateWork(TerrainMap map, int[] route, WorkResult<VehicleRoadRoute> result)
        {
            var centers = new Vector3[route.Length];
            var gradients = new Vector2[route.Length];
            bool shifted = false;
            for (int i = 0; i < route.Length; i++)
            {
                yield return 1;
                if (i > 0 && !map.AreNetworkNeighbours(route[i - 1], route[i]))
                    throw new ArgumentException("Vehicle route contains disconnected network tiles.", nameof(route));
                if (!map.TryGetNetworkSurface(route[i], out centers[i], out gradients[i]))
                    throw new ArgumentException("Vehicle route contains a missing road tile.", nameof(route));
                var shift = map.LaneShift(route[i]);
                shifted |= shift != default;
                centers[i].Xy += shift;
            }
            // Beside a stand the first two centres do not measure a tile.
            result.Value = new VehicleRoadRoute(centers, gradients, shifted ? map.TileWidth : 0);
            foreach (int unit in result.Value.RefreshLanesWork(map, route)) yield return unit;
        }

        public VehicleRoadRoute(Vector3[] centers, Vector2[] gradients, float tileLength = 0)
        {
            if (centers == null || centers.Length < 1 || gradients?.Length != centers.Length)
                throw new ArgumentException("Road geometry needs matching centers and gradients.");
            this.centers = (Vector3[])centers.Clone();
            this.gradients = (Vector2[])gradients.Clone();
            TileLength = centers.Length == 1 ? 1 : tileLength > 0 ? tileLength : (centers[1] - centers[0]).Xy.Length;
            if (TileLength < 0.001f) throw new ArgumentException("Road centers must be distinct.");
            bendStart = new int[centers.Length];
            bendEnd = new int[centers.Length];
            centreAt = Centre;
            cornerAt = IsCorner;
            int previous = -1;
            for (int i = 1; i < Last; i++) {
                if (Vector2.Dot((centers[i] - centers[i - 1]).Xy.Normalized(),
                    (centers[i + 1] - centers[i]).Xy.Normalized()) >= .5f) continue;
                // Two bends without room to pass in between have one entrance per direction.
                bendStart[i] = previous > 0 && i - previous < 2 * VehicleSystem.BendClearance ? bendStart[previous] : i;
                bendEnd[bendStart[i]] = i;
                previous = i;
            }
        }

        public Vector3 Sample(double directedPosition)
        {
            if (Last == 0) return centers[0] + new Vector3((float)directedPosition * TileLength, 0, (float)directedPosition * TileLength * gradients[0].X);
            // Extend the terminal road plane for axle sampling, without extending travel.
            int i = Math.Clamp((int)Math.Floor(directedPosition + 0.5), 0, Last);
            float t = (float)(directedPosition - i + 0.5);
            Vector3 c = centers[i];
            Vector3 previous = i > 0 ? centers[i - 1] : c * 2 - centers[1];
            Vector3 next = i < Last ? centers[i + 1] : c * 2 - centers[Last - 1];
            Vector3 entry = (previous + c) * 0.5f, exit = (c + next) * 0.5f;
            Vector3 p;
            if (IsCorner(i))
            {
                Vector3 pivot = entry + exit - c;
                float angle = t * MathF.PI * 0.5f;
                p = pivot + (entry - pivot) * MathF.Cos(angle) + (exit - pivot) * MathF.Sin(angle);
            }
            else p = Vector3.Lerp(entry, exit, t);
            p.Z = c.Z + gradients[i].X * (p.X - c.X) + gradients[i].Y * (p.Y - c.Y);
            return p;
        }

        internal int BendDepth(int i, int sign)
        {
            int start = bendStart[i];
            if (start == 0) return 0;
            return sign > 0 ? i - start : bendEnd[start] - i;
        }

        private PlanPoint Centre(int i) => new(centers[i].X, centers[i].Y);

        internal Vector3 LaneSample(double d, long leg, double passing = 0, double meeting = 0, double turnRadius = 0, double swing = 0)
        {
            var p = Sample(d);
            if (Last == 0) return p;
            // Keep the approach lane until the final straight tile before a right turn.
            // Swinging out sooner puts the cab mirrors into traffic leaving the previous dock.
            int nearest = (int)Math.Round(d);
            double blend = 1, outer = 0;
            for (int i = nearest - 2; i <= nearest + 2; i++)
                if (IsCorner(i)) {
                    // A short single-lane bend needs the full crown in either direction, even next to a dock.
                    bool narrow = SingleLane != null && (SingleLane[i] || SingleLane[i-1] || SingleLane[i+1]);
                    bool left = TurnsLeft(i);
                    if (narrow || left != ((leg & 1) == 0)) {
                        double lane = MachineGuide.LaneBlend(d - i, turnRadius / TileLength);
                        blend = Math.Min(blend, lane);
                        // The single-lane bend is reserved for the whole rig. Take
                        // its outside edge so the trailing bogie can cut inside.
                        if (narrow) outer += (left ? 1 : -1) * (1 - lane) * swing;
                    }
                }
            Vector3 tangent;
            if (turnRadius > TileLength * .5 && (IsCorner(nearest) || IsCorner(nearest - 1) || IsCorner(nearest + 1))) {
                var (point, yaw) = MachineGuide.Sample(centreAt, centers.Length, d, turnRadius, cornerAt);
                p.X = (float)point.X;
                p.Y = (float)point.Y;
                tangent = new((float)Math.Cos(yaw), (float)Math.Sin(yaw), 0);
            } else tangent = Sample(d + .01) - Sample(d - .01);
            if (blend == 0 && outer == 0) return p;
            tangent *= WorldScale.LaneOffset / Math.Max(1e-6f, tangent.Xy.Length);
            // On a single lane the truck keeps to the middle. It takes its own side where it meets other traffic,
            // using the shoulder, and at both ends of its way, where the bay decides where it stands.
            double own = 1;
            if (SingleLane != null) {
                int i = Math.Clamp((int)Math.Floor(d), 0, Last), j = Math.Min(i + 1, Last);
                double a = SingleLane[i] ? 1 : 0, b = SingleLane[j] ? 1 : 0, t = Math.Clamp(d - i, 0, 1);
                double open = Math.Clamp((Math.Min(d, Last - d) - 2.5) / 2, 0, 1);
                own = 1 - (a + (b - a) * t * t * (3 - 2 * t)) * open * open * (3 - 2 * open) * (1 - Math.Clamp(meeting, 0, 1));
            }
            if (oneWay != null) {
                int i = Math.Clamp((int)Math.Floor(d), 0, Last), j = Math.Min(i + 1, Last);
                double a = oneWay[i] ? 1 : 0, b = oneWay[j] ? 1 : 0, t = Math.Clamp(d - i, 0, 1);
                own *= 1 - (a + (b - a) * t * t * (3 - 2 * t));
            }
            float right = (float)(blend * (own * (1 - passing) - passing)) * ((leg & 1) == 0 ? 1 : -1);
            // The bay fixes both end poses even with a corner one tile away.
            double apron = Math.Clamp(Math.Min(d, Last - d), 0, 1);
            right += (float)(Math.Clamp(outer, -swing, swing) * apron * apron * (3 - 2 * apron) / WorldScale.LaneOffset);
            p.X += tangent.Y * right;
            p.Y -= tangent.X * right;
            return p;
        }

        /// <summary>Whether a corner bends left when driven from the first tile towards the last.</summary>
        private bool TurnsLeft(int i)
        {
            Vector2 a = (centers[i] - centers[i - 1]).Xy, b = (centers[i + 1] - centers[i]).Xy;
            return a.X * b.Y - a.Y * b.X > 0;
        }

        /// <summary>The lane point <paramref name="behind"/> tiles behind a truck; before the start of its leg the road is extended.</summary>
        internal Vector3 LaneBehind(double position, double behind, double passing = 0, double meeting = 0)
        {
            double d = Directed(position, Last, out int sign);
            return LaneSample(d - sign * behind, sign > 0 ? 0 : 1, passing, meeting);
        }

        public bool IsCorner(int i) => i > 0 && i < Last && bendStart[i] != 0;

        public static double Directed(double position, int last, out int sign)
        {
            if (last == 0) { sign = 1; return 0; }
            double cycle = position % (last * 2.0);
            if (cycle < 0) cycle += last * 2.0;
            sign = cycle < last ? 1 : -1;
            return sign > 0 ? cycle : last * 2.0 - cycle;
        }

        public void GetPose(double position, out Vector3 center, out Vector3 forward, out Vector3 left, out Vector3 up, float wheelbase = 1.9f, float axleMidpoint = 0)
        {
            double d = Directed(position, Last, out int sign);
            double halfWheelbase = wheelbase * 0.5 / TileLength;
            Vector3 rear = SmoothSample(d - sign * halfWheelbase);
            Vector3 front = SmoothSample(d + sign * halfWheelbase);
            forward = (front - rear).Normalized();
            left = new Vector3(-forward.Y, forward.X, 0).Normalized();
            int i = Math.Clamp((int)Math.Floor(d + 0.5), 0, Last);
            left.Z = gradients[i].X * left.X + gradients[i].Y * left.Y;
            up = Vector3.Cross(forward, left).Normalized();
            left = Vector3.Cross(up, forward).Normalized();
            center = (rear+front)*0.5f-forward*axleMidpoint;
            center.Z = (rear.Z + front.Z) * 0.5f-forward.Z*axleMidpoint;
            center += up * 0.025f;
        }

        /// <summary>Road point <paramref name="distance"/> world units behind <paramref name="position"/>, against the travel direction.</summary>
        internal Vector3 PointBehind(double position, float distance)
        {
            double d = Directed(position, Last, out int sign);
            return SmoothSample(d - sign * distance / TileLength);
        }

        private Vector3 SmoothSample(double d)
        {
            Vector3 p=Sample(d);
            int tile=Math.Clamp((int)Math.Floor(d+0.5),0,Last);
            double local=d-tile;
            int adjacent=local<0?tile-1:tile+1;
            if(adjacent<0 || adjacent>Last)return p;
            float weight=0.5f*(1-Math.Clamp((0.5f-MathF.Abs((float)local))/0.18f,0,1));
            weight=weight*weight*(3-2*weight);
            float other=centers[adjacent].Z+Vector2.Dot(gradients[adjacent],p.Xy-centers[adjacent].Xy);
            p.Z=p.Z*(1-weight)+other*weight;
            return p;
        }
        internal float Curvature(double position,float anticipation=0)
        {
            double d=Directed(position,Last,out int sign);
            d=Math.Clamp(d+sign*anticipation/TileLength,0,Last);
            const double step=0.12;
            Vector2 a=(Sample(d)-Sample(d-sign*step)).Xy;
            Vector2 b=(Sample(d+sign*step)-Sample(d)).Xy;
            float length=(a.Length+b.Length)*0.5f;
            if(length<0.001f)return 0;
            a.Normalize();b.Normalize();
            return MathF.Atan2(a.X*b.Y-a.Y*b.X,Vector2.Dot(a,b))/length;
        }
        internal float BodyCurvature(double position, float wheelbase)
        {
            // Match steering to the axle-spanning body orientation, rather than the
            // discontinuous curvature of a point crossing a straight/circle boundary.
            double directed = Directed(position, Last, out int sign);
            const double step = 0.025;
            double a = Math.Clamp(directed - step, 0, Last - 0.0001);
            double b = Math.Clamp(directed + step, 0, Last - 0.0001);
            GetPose(a, out Vector3 ca, out Vector3 fa, out _, out _, wheelbase);
            GetPose(b, out Vector3 cb, out Vector3 fb, out _, out _, wheelbase);
            Vector2 first = fa.Xy.Normalized(), second = fb.Xy.Normalized();
            float distance = (cb-ca).Xy.Length;
            return distance < 0.001f ? 0 : sign * MathF.Atan2(first.X*second.Y-first.Y*second.X,
                Vector2.Dot(first,second)) / distance;
        }

        internal float Roughness(double position,float wheelbase)
        {
            double d=Directed(position,Last,out _);
            double step=Math.Max(0.08,wheelbase*0.45/TileLength);
            Vector3 a=SmoothSample(d-step), b=SmoothSample(d), c=SmoothSample(d+step);
            float bend=MathF.Abs(a.Z-2*b.Z+c.Z);
            int i=Math.Clamp((int)Math.Floor(d+0.5),0,Last);
            float gradientChange=0;
            if(i>0)gradientChange=Math.Max(gradientChange,(gradients[i]-gradients[i-1]).Length);
            if(i<Last)gradientChange=Math.Max(gradientChange,(gradients[i]-gradients[i+1]).Length);
            return Math.Clamp(bend*1.4f+gradientChange*0.6f,0,1);
        }

        /// <summary>Road grade along the direction of travel (rise/run, positive uphill).</summary>
        internal float Grade(double position)
        {
            double d = Directed(position, Last, out int sign);
            Vector3 tangent = Sample(Math.Clamp(d + sign * 0.02, 0, Last)) - Sample(Math.Clamp(d - sign * 0.02, 0, Last));
            return tangent.Z / Math.Max(0.001f, tangent.Xy.Length) * (tangent.Xy.Length > 0 ? 1 : 0);
        }

        // Back-propagate the next arc's speed to the current position using the available braking distance.
        internal double BendLimit(double position, double targetMetres, TruckSpec spec)
        {
            double at = Directed(position, Last, out int sign);
            double scale = TileLength / WorldScale.MetresToWorld;
            double braking = Math.Min(spec.Braking, spec.ComfortableBraking);
            int i = (int)Math.Floor(at + .5);
            for (; (uint)i <= (uint)Last; i += sign) {
                double remaining = Math.Max(0, sign * (i - at) - .5) * scale;
                double approach = 2 * braking * remaining;
                if (approach >= targetMetres * targetMetres) break;
                if (!IsCorner(i)) continue;
                double curvature = Math.Abs(Curvature(i)) * WorldScale.MetresToWorld;
                if (curvature > 0) targetMetres = Math.Min(targetMetres, Math.Sqrt(spec.LateralAcceleration / curvature + approach));
            }
            return targetMetres;
        }

        /// <summary>
        /// Speed the driver aims for: cruise, slower in corners and when descending (more so when loaded).
        /// Climbing speed is not chosen here: the vehicle dynamics decide how fast the engine can pull.
        /// </summary>
        public double TargetSpeed(double position, double cruise, float load, ForesTycoon.Rules.VehicleRuleProgram rules = null)
        {
            double d = Directed(position, Last, out int sign);
            double grade = Grade(position);
            int tile = (int)Math.Floor(d + 0.5);
            return (rules ?? ForesTycoon.Rules.VehicleRuleProgram.Default).Evaluate(ForesTycoon.Rules.VehicleResponse.RouteSpeed,
                [cruise, grade, load, IsCorner(tile) || IsCorner(tile + sign) ? 1 : 0]);
        }
    }
}
