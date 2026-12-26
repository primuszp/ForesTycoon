using System;

namespace ForesTycoon.Ecology
{
    // Dimensions are physical metres. Rendering maps these to the diorama independently.
    internal readonly record struct ForestTreeDimensions(float Diameter, float Height, float CrownRadius);
    internal readonly record struct ForestTree(
        ulong Id, int TileId, ForestSpecies Species, float U, float V, uint Seed,
        double BirthYear, double AnchorYear, ForestTreeDimensions Dimensions,
        ForestTreeDimensions AnnualGrowth, float Health, ForestResources Resources = default, float StressYears = 0,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] float BrowsedHeight = 0)
    {
        internal ForestTreeDimensions At(double year)
        {
            float elapsed = (float)Math.Max(0, year - AnchorYear);
            return new(Dimensions.Diameter + AnnualGrowth.Diameter * elapsed,
                Dimensions.Height + AnnualGrowth.Height * elapsed,
                Dimensions.CrownRadius + AnnualGrowth.CrownRadius * elapsed);
        }

        internal ForestTree Settle(double year) => this with { Dimensions = At(year), AnchorYear = year };
        internal float Age(double year) => (float)Math.Max(0, year - BirthYear);
        internal static float Volume(ForestTreeDimensions size) =>
            MathF.PI * size.Diameter * size.Diameter * 0.25f * size.Height * 0.45f;
    }

    internal readonly record struct GroundTimber(ForestTree Tree, float Volume,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        float? FallAngle = null,
        // Where the processor carried the cut stem before laying it down: the butt's offset from the stump, world units.
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] float CarryX = 0,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] float CarryY = 0)
    {
        // The form factor describes taper, not a shorter tree. Retain the game's
        // volume ledger but use one length for collision, rollers and graphics.
        internal float LengthMetres => Math.Max(.01f, Tree.Dimensions.Height - WorldScale.SawHeight / WorldScale.MetresToWorld);
        internal float VolumePerMetre => Math.Max(1e-8f, ForestTree.Volume(Tree.Dimensions)) / LengthMetres;
        internal float RemainingMetres => Math.Clamp(Volume / VolumePerMetre, 0, LengthMetres);
    }

    internal readonly record struct ForestTreeStump(ForestTree Felled, double FelledYear)
    {
        public double DecayProgress { get; init; }
    }

    internal readonly record struct ForestDeadTree(ForestTree Tree, double DeathYear)
    {
        /// <summary>Thrown by a storm: it lies on the ground at once instead of standing as a snag.</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool Windthrown { get; init; }
        /// <summary>Broken by crown snow load; it also lies on the ground (<see cref="Windthrown"/> is set too).</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool SnowBroken { get; init; }
        /// <summary>Killed by a forest fire: it stands as a charred snag.</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool Burned { get; init; }
    }

    internal readonly record struct ForestBoundaryGeometry(ForestTreeDimensions Dimensions, float VolumeIncrement);

    /// <summary>Species-specific gameplay growth curves in physical metres.</summary>
    internal static class ForestTreeGrowth
    {
        internal static int Capacity(ForestSpecies species) =>
            species == ForestSpecies.None ? 0 : ForestSpeciesTraits.For(species).Capacity;

        // Diagnostic callers use the same shipped graphs; live creation always supplies its project program.
        internal static ForestTreeDimensions Initial(ForestSpecies species, float age, float variation,
            ForesTycoon.Rules.EcologyResponseProgram responses = null, double random = .5, bool planted = false)
        {
            if (species == ForestSpecies.None) throw new ArgumentOutOfRangeException(nameof(species));
            var traits = ForestSpeciesTraits.For(species);
            var result = (responses ?? ForesTycoon.Rules.EcologyResponseProgram.Default).InitialSize(age, random, variation, planted,
                ForestSpeciesProfile.For(species).MatureAgeYears, traits.MatureHeight, traits.MatureDiameter, traits.CrownRatio);
            return new((float)result.Diameter, (float)result.Height, (float)result.CrownRadius);
        }

    }
}
