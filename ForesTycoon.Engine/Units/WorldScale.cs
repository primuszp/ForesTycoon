namespace ForesTycoon.Engine
{
    /// <summary>Unit conventions of the world: simulation and models speak metres, the scene speaks world units.</summary>
    internal static class WorldScale
    {
        /// <summary>A physical metre is intentionally compressed for the existing diorama proportions.</summary>
        internal const float MetresToWorld = 0.32f;

        /// <summary>A metre of a forest machine or log pile. Bigger machines cannot work between the trees.</summary>
        internal const float ModelMetre = 0.45f;

        /// <summary>A metre of a road vehicle: a road fills its 5-unit tile and two 2.55 m wide trucks just pass on it.</summary>
        internal const float RoadMetre = 0.8f;
    }
}
