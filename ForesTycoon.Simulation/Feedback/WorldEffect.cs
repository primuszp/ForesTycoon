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
        internal (float Dozer, float Tipper) Positions(float progress)
        {
            float lead = Math.Max(1.25f, Tiles.Length * .17f);
            float length = Math.Max(.5f, Last);
            float at = (length + lead) * progress;
            float Position(float distance)
            {
                // Both machines accelerate from the entrance and brake at the end.
                const float ramp = .12f;
                float t = distance / length;
                float u = Math.Min(t, 1 - t);
                float travelled = u < 0 ? u : u < ramp ? u * u / (2 * ramp) : u - ramp * .5f;
                float s = travelled / (1 - ramp);
                return (t <= .5f ? s : 1 - s) * length - (length - Last) * .5f;
            }
            return (Position(at), Position(at - lead));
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
