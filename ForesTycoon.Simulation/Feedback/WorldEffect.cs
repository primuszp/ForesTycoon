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
        /// <summary>Road builders at the end of a fresh road for a while; <see cref="WorldEffect.Heading"/> is the road's direction there (unit length on the map) with its rise in Z.</summary>
        RoadWorks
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
        public double LifetimeSeconds => Timeline.DurationSeconds;
        public double AgeSeconds => Timeline.ElapsedSeconds;
        public bool IsExpired => Timeline.IsComplete;
        public float Progress => Timeline.SampleProgress(1f);

        public WorldEffect Advance(double deltaSeconds) => new WorldEffect(Kind, Position, Timeline.Advance(deltaSeconds)) { Heading = Heading };

        internal WorldEffect(WorldEffectKind kind, Vector3 position, AnimationTimeline timeline)
        {
            Kind = kind;
            Position = position;
            Timeline = timeline;
        }
    }
}
