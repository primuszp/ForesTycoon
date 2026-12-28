using System;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    internal sealed partial class Depot
    {
        internal const int Side = 3;
        internal const int LotSide = 2, Places = 4, MaxLots = 2;
        // Four 7.5 × 17 m spaces: a rig swings in from either side without touching its neighbour.
        internal const float BayWidth = .48f, BayDepth = 1.1f;
        // The hall stands behind its bays; a parking lot keeps the whole depth of its apron in front.
        internal static Vector3 LocalBay(int bay, bool lot = false) => new((bay - (Places - 1) / 2f) * BayWidth, lot ? .42f : .07f, 0);
        /// <summary>The hall this parking lot belongs to, or null for a hall.</summary>
        internal Depot Hall;
        internal Depot Site => Hall ?? this;
        internal bool Compact => Hall == null && Footprint?.Length == 4;
        /// <summary>The side of the gates: 1 + quarter turns, or 0 for the longest road.</summary>
        internal int Front;
        internal float YardAngle(TerrainMap map) =>
            Footprint == null ? 0 : map.FrontSide(Footprint, Front) * MathF.PI / 2;

        // A crossing can be traversed but can never be the start of a driveway.
        internal System.Collections.Generic.List<int> TruckDocks(TerrainMap map)
        {
            var docks = map.FindNetworkDocks(Footprint);
            docks.RemoveAll(map.IsRail);
            return docks;
        }

        internal Vector3 ParkingBay(TerrainMap map, int bay)
        {
            // Each bay opens directly onto the apron. The shed stays behind the trailers.
            var local = LocalBay(bay, Hall != null) * map.TileWidth;
            return Position + Vector3.TransformVector(local, Matrix4.CreateRotationZ(YardAngle(map))) + Vector3.UnitZ * .03f;
        }

        // Meet the approach before its route bends towards the logical home tile.
        // On a deep yard the path can contain several tiles inside the fence.
        internal double MachineGate(int[] path, bool returning)
        {
            int step = returning ? -1 : 1;
            int gate = returning ? path.Length - 2 : 1;
            while ((uint)(gate + step) < path.Length && Array.IndexOf(Footprint, path[gate]) >= 0)
                gate += step;
            return (uint)(gate + step) < path.Length ? gate + step * .5 : gate;
        }

        internal static bool RequiresReverse(Vehicle v, Vector3 centre, float facing, float tile)
        {
            var (road, heading) = RoadEnd(v, false);
            var along = new Vector3(MathF.Cos(heading), MathF.Sin(heading), 0);
            return TightExit(new(MathF.Cos(facing), MathF.Sin(facing), 0), along,
                Vector3.Dot(road - centre, along), tile);
        }

        private static bool TightExit(Vector3 outward, Vector3 along, float advance, float tile) =>
            Math.Abs(Vector3.Dot(outward, along)) < .1f && advance <= 1.25f * tile;

        // A sweep and its wheel animation must sample the very same approach, even
        // when the road driver hands over a tractor that is still in a bend.
        internal static Func<float, YardPose> TruckPath(Vehicle vehicle, TruckGeometry model, Vector3 centre,
            float yaw, float tile, bool parking)
        {
            var axle = centre + new Vector3(MathF.Cos(yaw), MathF.Sin(yaw), 0) * (model.Rear * model.RoadScale);
            if (vehicle == null) return _ => new(axle, yaw, 0, 0, 0);
            var (road, heading) = RoadEnd(vehicle, parking);
            var rig = vehicle.Kinematics;
            var profile = rig?.Profile ?? vehicle.Spec?.Geometry;
            float limit = profile?.Trailers is [var joint] ? (float)joint.MaxAngle : MathF.PI;
            float incoming = parking && rig?.Profile.Trailers.Length == 1
                ? (float)VehicleKinematics.Wrap(rig.Units[1].Yaw - rig.Units[0].Yaw) : 0;
            return progress => {
                var pose = Yard(axle, yaw, road, heading, tile, progress, parking);
                float bend = parking && progress < (float)DepotMove.Stop
                    ? incoming * (1 - TimberHandlingPose.Ease(progress / (float)DepotMove.Stop))
                    : pose.Articulation;
                return pose with { Articulation = Math.Clamp(bend, -limit, limit) };
            };
        }

        private static (Vector3 Road, float Heading) RoadEnd(Vehicle vehicle, bool parking)
        {
            var route = vehicle.RoadRoute;
            int index = parking && vehicle.Transit ? route.Last : 0;
            var road = route.LaneSample(index, parking && !vehicle.Transit ? 1 : 0);
            var direction = route.Sample(index + .01) - route.Sample(index);
            float heading = MathF.Atan2(direction.Y, direction.X);
            if (parking && vehicle.Kinematics is {} rig) {
                var unit = rig.Units[0];
                road.Xy = new Vector2((float)unit.Axle.X, (float)unit.Axle.Y) * Engine.WorldScale.MetresToWorld;
                heading = (float)unit.Yaw;
            }
            road.Z += .025f;
            return (road, heading);
        }

        internal readonly record struct YardPose(Vector3 Position, float Yaw, float Articulation, float Travel, float Curvature);

        // The guiding axle follows the same tangents in both gears. Pull past the bay, stop, then reverse.
        internal static YardPose Yard(Vector3 bay, float facing, Vector3 road, float heading, float tile, float progress, bool parking, bool truck = true)
        {
            Vector3 outward = new(MathF.Cos(facing), MathF.Sin(facing), 0);
            Vector3 along = new(MathF.Cos(heading), MathF.Sin(heading), 0);
            // A gate behind the bay cannot be reached by folding the tractor back across the row.
            // Pull clear along the road first, stop, then reverse straight to the gate.
            float advance = Vector3.Dot(road - bay, along);
            bool adjust = truck && !parking && TightExit(outward, along, advance, tile);
            // Leave room for the inside wheels of the steered tandem to follow the return arc.
            float pull = parking || adjust ? Math.Max(.25f * tile, (truck ? 1.5f : 1) * tile - advance) : 0;
            if (parking && progress <= (float)DepotMove.Reverse) {
                float distance = pull * TimberHandlingPose.Ease(progress / (float)DepotMove.Stop);
                return new(road + along * distance, heading, 0, distance, 0);
            }
            float t = TimberHandlingPose.Ease(parking ? (1 - progress) / (1 - (float)DepotMove.Reverse)
                : adjust ? progress / (1 - (float)DepotMove.Reverse) : progress);
            Vector3 end = road + along * pull;
            float arm = (end - bay).Length * .39f;
            Vector3 a = bay + outward * arm, b = end - along * arm;
            // A side-on exit needs room to pull straight out before steering across the other bays.
            float depth = Vector3.Dot(end - bay, outward), run = Vector3.Dot(end - bay, along);
            bool sideExit = Math.Abs(Vector3.Dot(outward, along)) < .1f && depth > .4f * tile && run > .5f * tile;
            if (sideExit) {
                a = bay + outward * (truck ? .9f * depth : depth + .5f * tile);
                b = end - along * ((truck ? .74f : .65f) * run);
            }
            // On an end-on approach align to the driveway while there is still apron to steer on.
            // End the S before the boundary, leaving an aligned run for the whole trailer.
            bool straightGate = truck && Vector3.Dot(outward, along) > .99f && depth > 1.6f * tile;
            Vector3 finish = end;
            float split = 1;
            if (straightGate) {
                finish = end - along * (depth - 1.32f * tile);
                a = bay + outward * (1.03f * tile);
                b = finish - along * (.36f * tile);
                // Match the speed at the cubic-to-straight join.
                float derivative = 3 * (finish - b).Length;
                split = derivative / (derivative + (end - finish).Length);
            }
            Vector3 At(float u)
            {
                if (u > split) return Vector3.Lerp(finish, end, (u - split) / (1 - split));
                u /= split;
                float v = 1 - u;
                return bay * (v * v * v) + a * (3 * v * v * u) + b * (3 * v * u * u) + finish * (u * u * u);
            }
            float q = Math.Min(1, t / split), s = 1 - q;
            Vector3 tangent = (a - bay) * (3 * s * s) + (b - a) * (6 * s * q) + (finish - b) * (3 * q * q);
            Vector3 second = t > split ? Vector3.Zero : (b - 2 * a + bay) * (6 * s) + (finish - 2 * b + a) * (6 * q);
            float yaw = MathF.Atan2(tangent.Y, tangent.X);
            float curve = Vector3.Cross(tangent, second).Z / Math.Max(.001f, MathF.Pow(tangent.Xy.Length, 3));
            // Integrate signed travel for wheel roll. A following axle cuts inside the turn at the hitch.
            float travel = parking ? pull : 0, start = parking ? 1 : 0;
            Vector3 previous = At(start);
            for (int i = 1; i <= 12; i++) {
                var next = At(start + (t - start) * i / 12);
                travel += (parking ? -1 : 1) * (next - previous).Length;
                previous = next;
            }
            if (adjust && t >= 1) {
                float distance = pull * TimberHandlingPose.Ease(1 - (1 - progress) / (float)DepotMove.Stop);
                return new(end - along * distance, heading, 0, travel - distance, 0);
            }
            float bend = Math.Clamp(-MathF.Atan(curve * tile * .48f), -.84f, .84f) * (4 * s * q);
            if ((straightGate || sideExit) && t > 0) {
                // Aim through the bay mouth until the rear axle clears its neighbour.
                Vector3 shift = At(t) - bay;
                float reach = Vector3.Dot(shift, outward);
                float tail = 11.1f * WorldScale.MetresToWorld;
                Vector3 chord = truck ? shift + outward * (tail - reach)
                    : (a - bay) * (3 * s * s) + (b - bay) * (3 * s * t) + (end - bay) * (t * t);
                float trailer = MathF.Atan2(chord.Y, chord.X);
                float straighten = straightGate ? (reach / tile - 1.05f) / .86f : (t - .60f) / .40f;
                trailer += (float)VehicleKinematics.Wrap(heading - trailer) * TimberHandlingPose.Ease(straighten);
                bend = Math.Clamp((float)VehicleKinematics.Wrap(trailer - yaw), -1.16f, 1.16f);
            }
            return new(At(t), yaw, bend, travel, curve * (4 * s * q));
        }
    }
}
