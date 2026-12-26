using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace ForesTycoon.Effects
{
    sealed class WorldEffectSystem : IWorldSystem
    {
        internal const int MaxActiveEffects = 4096;
        private readonly WorldEffect[] active = new WorldEffect[MaxActiveEffects];
        private readonly IReadOnlyList<WorldEffect> view;
        private int start, count;
        /// <summary>Every effect since the world started; presentation tells the new ones by it.</summary>
        internal long Spawned { get; private set; }
        internal long DroppedEffects { get; private set; }
        internal long CpuPayloadBytes => (long)active.Length * System.Runtime.CompilerServices.Unsafe.SizeOf<WorldEffect>();
        private readonly TerrainMap terrain;
        private readonly ForestryLogistics logistics;
        internal WorldEffectSystem(TerrainMap terrain = null, ForestryLogistics logistics = null)
        {
            view = new ActiveView(this);
            this.terrain = terrain;
            this.logistics = logistics;
        }
        private WorldEffect At(int index) => active[(start + index) % MaxActiveEffects];

        public IReadOnlyList<WorldEffect> Active => view;
        public int Count => count;
        internal EffectCheckpoint[] Capture() {
            var result = new EffectCheckpoint[count];
            for (int i = 0; i < result.Length; i++) { var e = At(i); result[i] = new(e.Kind, new(e.Position), e.LifetimeSeconds, e.AgeSeconds, e.Timeline.PreviousElapsedSeconds, e.Heading.X, e.Heading.Y, e.Heading.Z,
                    e.Road is { } road ? new RoadWork(road.Tiles, road.Fresh) : null); }
            return result;
        }
        internal void Restore(EffectCheckpoint[] state) {
            if (state == null) throw new ArgumentNullException(nameof(state));
            var replacement = new WorldEffect[Math.Min(state.Length, MaxActiveEffects)];
            int first = Math.Max(0, state.Length - MaxActiveEffects);
            for (int i = 0; i < state.Length; i++) { var e = state[i];
                CheckpointGuard.Require(e != null && Enum.IsDefined(e.Kind) && double.IsFinite(e.Lifetime) && e.Lifetime > 0 &&
                    double.IsFinite(e.Age) && e.Age >= 0 && e.Age < e.Lifetime && float.IsFinite(e.HeadingX) && float.IsFinite(e.HeadingY) && float.IsFinite(e.HeadingZ), "effect timeline");
                if (e.Road is { } road) CheckpointGuard.Require(e.Kind == WorldEffectKind.RoadWorks &&
                    road.Tiles is { Length: > 0 } && road.Fresh != null &&
                    Array.TrueForAll(road.Fresh, index => (uint)index < road.Tiles.Length), "road work stroke");
                if (e.Road != null && terrain != null) {
                    CheckpointGuard.Require(Array.TrueForAll(e.Road.Tiles, terrain.IsValidTileId), "road work tiles");
                    e = e with { Road = new(e.Road.Tiles, e.Road.Fresh) };
                    e.Road.Bind(terrain, logistics);
                }
                e.Position.Validate(); var timeline = AnimationTimeline.Restore(e.Lifetime, e.PreviousAge, e.Age);
                if (i >= first) replacement[i - first] = new WorldEffect(e.Kind, e.Position.Vector, timeline) { Heading = new(e.HeadingX, e.HeadingY, e.HeadingZ), Road = e.Road };
            }
            Array.Clear(active); replacement.CopyTo(active, 0); start = 0; count = replacement.Length;
            DroppedEffects = first; // Historical overflows retain their newest visual feedback.
        }

        /// <summary>Upper bound on a construction pass, even across a large map.</summary>
        internal const double RoadWorksSeconds = 8;

        public void Spawn(WorldEffectKind kind, Vector3 position, double lifetimeSeconds = 0.65, Vector3 heading = default, RoadWork road = null)
        {
            if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
            if (!float.IsFinite(position.X) || !float.IsFinite(position.Y) || !float.IsFinite(position.Z)) throw new ArgumentOutOfRangeException(nameof(position));
            if (!float.IsFinite(heading.X) || !float.IsFinite(heading.Y) || !float.IsFinite(heading.Z)) throw new ArgumentOutOfRangeException(nameof(heading));
            if (terrain != null) road?.Bind(terrain, logistics);
            var effect = new WorldEffect(kind, position, lifetimeSeconds) { Heading = heading, Road = road }; Spawned++;
            if (count == MaxActiveEffects) { active[start] = effect; start = (start + 1) % MaxActiveEffects; DroppedEffects++; }
            else { active[(start + count) % MaxActiveEffects] = effect; count++; }
        }

        public void Update(double deltaSeconds) => SimulationWork.Complete(UpdateWork(deltaSeconds));
        public IEnumerable<int> UpdateWork(double deltaSeconds)
        {
            if (!double.IsFinite(deltaSeconds) || deltaSeconds < 0)
                throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
            int survivors = 0;
            for (int i = 0; i < count; i++)
            {
                yield return 1;
                WorldEffect updated = At(i).Advance(deltaSeconds);
                if (!updated.IsExpired) active[(start + survivors++) % MaxActiveEffects] = updated;
            }
            for (int i = survivors; i < count; i++) { active[(start + i) % MaxActiveEffects] = default; yield return 1; }
            count = survivors;
        }

        public void Clear() { Array.Clear(active); start = count = 0; DroppedEffects = 0; }

        private sealed class ActiveView : IReadOnlyList<WorldEffect>
        {
            private readonly WorldEffectSystem owner;
            internal ActiveView(WorldEffectSystem owner) => this.owner = owner;
            public int Count => owner.count;
            public WorldEffect this[int index] => index >= 0 && index < Count ? owner.At(index) : throw new ArgumentOutOfRangeException(nameof(index));
            public IEnumerator<WorldEffect> GetEnumerator() { for (int i = 0; i < Count; i++) yield return owner.At(i); }
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}
