using System;
using OpenTK.Mathematics;

namespace ForesTycoon.Effects
{
    enum WorldEffectKind
    {
        TerrainChanged,
        RoadChanged,
        VehicleSpawned,
        TreePlanted,
        ForestHarvested,
        ForestryRejected,
        /// <summary>A building, depot or industrial plot was placed.</summary>
        StructurePlaced,
        /// <summary>Road builders along the planned stroke; <see cref="WorldEffect.Heading"/> is the road's direction there (unit length on the map) with its rise in Z.</summary>
        RoadWorks
    }

    // Distances along the ordered road stroke, in tiles. Fresh holds indices of previously unpaved ground.
    internal sealed record RoadWork(int[] Tiles, int[] Fresh)
    {
        internal float Last => Tiles.Length - 1;
        private readonly record struct Sample(float At, RigState State);
        private Sample[] blade, truck;
        private TerrainMap terrain;
        private ForestryLogistics logistics;

        internal void Bind(TerrainMap map, ForestryLogistics fleet)
        {
            terrain = map;
            logistics = fleet;
            blade = truck = null;
        }

        // The build clock compresses the physical trips. Road grading and rendering
        // read the same positions, even when the game skips frames.
        internal double Duration => Math.Min(WorldEffectSystem.RoadWorksSeconds, 1.15 + .28 * Tiles.Length);
        private float Lead => Math.Max(1.25f, Tiles.Length * .17f) / Math.Max(.5f, Last);
        private float Clock(bool dozer, float progress) => progress * (1 + Lead) - (dozer ? 0 : Lead);
        internal float Progress(bool dozer, float traversal) => (traversal + (dozer ? 0 : Lead)) / (1 + Lead);

        internal (float Dozer, float Tipper) Positions(float progress) =>
            (Position(true, progress), Position(false, progress));

        private float Position(bool dozer, float progress)
        {
            float clock = Clock(dozer, progress);
            if (clock < 0 || clock > 1 || terrain == null || logistics == null) return (clock - .5f) * Math.Max(.5f, Last) + Last * .5f;
            var (from, to, alpha) = Frames(dozer, clock);
            return from.At + (to.At - from.At) * alpha;
        }

        internal VehicleKinematics Rig(bool dozer, float progress)
        {
            float clock = Clock(dozer, progress);
            if (clock < 0 || clock > 1 || terrain == null || logistics == null) return null;
            var (from, to, alpha) = Frames(dozer, clock);
            return VehicleKinematics.FromPresentation(to.State).Interpolated(from.State, alpha);
        }

        private (Sample From, Sample To, float Alpha) Frames(bool dozer, float clock)
        {
            var samples = dozer ? blade ??= Drive(true) : truck ??= Drive(false);
            float at = (samples.Length - 1) * clock;
            int i = Math.Min((int)at, samples.Length - 2);
            return (samples[i], samples[i + 1], at - i);
        }

        private Sample[] Drive(bool dozer)
        {
            const double dt = .16;
            var profile = dozer ? VehicleGeometryProfiles.Dozer : VehicleGeometryProfiles.Tipper;
            var spec = logistics.Tuning.Truck;
            double tile = logistics.TileMetres, distance = Math.Max(.5f, Last) * tile;
            float origin = Last == 0 ? -.25f : 0;
            var direction = Last == 0 ? TimberFrames.NetworkHeading(terrain, Tiles[0], Vector2.UnitX) : default;
            double tare = dozer ? 18000 : spec.EmptyMass, mass = dozer ? tare : tare + 10000;
            double braking = dozer ? 1.8 : spec.Braking;
            PlanPoint Point(int i) => MachineGuide.Tile(terrain, Tiles[i]);
            (PlanPoint Axle, double Yaw) Guide(double metres)
            {
                double position = origin + (metres - (dozer ? 0 : profile.FrontLength * .5)) / tile;
                if (Last > 0) return MachineGuide.Sample(Point, Tiles.Length, position);
                var along = new PlanPoint(direction.X, direction.Y);
                return (Point(0) + along * (position * tile), Math.Atan2(along.Y, along.X));
            }
            var first = Guide(0);
            var rig = new VehicleKinematics(profile, first.Axle, first.Yaw);
            var motion = new Engine.RouteMotion();
            rig.UpdateSuspension(terrain, rig.Units[0], dt, tare, mass, null, 0);
            var result = new System.Collections.Generic.List<Sample> { new(origin, rig.CapturePresentation()) };
            while (motion.Position < distance) {
                double position = motion.Position / tile;
                int index = Math.Min((int)position, Tiles.Length - 1);
                terrain.TryGetRoadTileCenter(Tiles[index], out var a);
                terrain.TryGetRoadTileCenter(Tiles[Math.Min(index + 1, Tiles.Length - 1)], out var b);
                float grade = (b.Z - a.Z) / terrain.TileWidth;
                float grip = 1 - (float)rig.DriveSlip;
                double target = MachineGuide.ApproachSpeed(Tiles, Point, position, tile, tile,
                    (dozer ? 3.2 : 6) * grip, braking, dt, 1 - tare / mass, null);
                double acceleration = .85 * grip;
                if (!dozer) {
                    var (speed, _) = VehicleDynamics.Step(spec, (float)mass, (float)motion.Speed, (float)target,
                        grade, RoadSurface.Dirt, 0, (float)dt, grip);
                    acceleration = Math.Clamp((speed - motion.Speed) / dt, .1, 1.8);
                }
                double ds = motion.Step(target, distance - motion.Position, acceleration, braking, dt);
                if (ds <= 0) break;
                motion.Position += ds;
                var before = rig.Units[0];
                var (goal, yaw) = Guide(motion.Position);
                rig.Follow(goal, yaw, ds * 1.5, dt, Guide(motion.Position + profile.PreviewDistance(motion.Speed)).Axle);
                rig.UpdateSuspension(terrain, before, dt, tare, mass, logistics.GroundTrafficability, .65);
                result.Add(new(origin + (float)(motion.Position / tile), rig.CapturePresentation()));
            }
            return result.ToArray();
        }
    }

    readonly struct WorldEffect
    {
        public WorldEffect(WorldEffectKind kind, Vector3 position, double lifetimeSeconds)
        {
            Kind = kind;
            Position = position;
            Timeline = new AnimationTimeline(lifetimeSeconds);
        }

        public WorldEffectKind Kind { get; }
        public Vector3 Position { get; }
        public AnimationTimeline Timeline { get; }
        public Vector3 Heading { get; init; }
        internal RoadWork Road { get; init; }
        public double LifetimeSeconds => Timeline.DurationSeconds;
        public double AgeSeconds => Timeline.ElapsedSeconds;
        public bool IsExpired => Timeline.IsComplete;
        public float Progress => Timeline.SampleProgress(1f);

        public WorldEffect Advance(double deltaSeconds) => new WorldEffect(Kind, Position, Timeline.Advance(deltaSeconds)) { Heading = Heading, Road = Road };

        internal WorldEffect(WorldEffectKind kind, Vector3 position, AnimationTimeline timeline)
        {
            Kind = kind;
            Position = position;
            Timeline = timeline;
        }
    }
}
