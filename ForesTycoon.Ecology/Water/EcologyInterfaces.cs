namespace ForesTycoon.Ecology
{
    /// <summary>Shared tempo of the ecosystem: how long a forest year lasts and how finely water is stepped.</summary>
    internal static class EcologyTime
    {
        /// <summary>Reference tempo: weather intensities are defined for a year of this many simulated seconds.</summary>
        internal const double SecondsPerForestYear = 1200;
        /// <summary>
        /// Default tempo, Transport Tycoon's: the viewport runs a quarter simulated second per real second, so 225
        /// simulated seconds make a fifteen-minute year and a ~2.5 s day at 1x. The calendar multiplier changes
        /// forest years per minute; vehicles, animals and animation keep real time. Older saves keep their 900.
        /// </summary>
        internal const double DefaultGameSecondsPerYear = 225;
        /// <summary>Slowest tempo a world may use.</summary>
        internal const double MaxGameSecondsPerYear = 3600;
        /// <summary>Fastest tempo saved games may use (the earlier default).</summary>
        internal const double MinGameSecondsPerYear = 120;
        /// <summary>Environment seconds per hour of simulated weather.</summary>
        internal const double HoursPerSecond = 1.0 / 60;
        /// <summary>Granularity of water and weather stepping.</summary>
        internal const double StepSeconds = 0.5;
        internal static bool IsValidForestYearSeconds(double seconds) => double.IsFinite(seconds)
            && seconds >= MinGameSecondsPerYear && seconds <= MaxGameSecondsPerYear;
    }

    /// <summary>What the water balance needs to know about the vegetation of the world.</summary>
    internal interface IForestCanopy
    {
        /// <summary>Changes whenever the vegetation (and so interception and uptake demand) changes.</summary>
        ulong Revision { get; }
        // Sparse canopies enumerate every patch that can produce nonzero output, including empty patches with authored rules.
        System.Collections.Generic.IReadOnlyCollection<int> HydrologyTiles => null;
        ulong HydrologyStorageEpoch => 0;
        ForestHydrologyInputs HydrologyInputs(int tileId);
        System.Collections.Generic.IEnumerable<int> HydrologyInputsWork(int tileId, WorkResult<ForestHydrologyInputs> result)
        {
            result.Value = HydrologyInputs(tileId); yield return 1;
        }
        /// <summary>Species of the stand on the tile, if any, for species-specific drought response.</summary>
        bool TryGetSpecies(int tileId, out ForestSpecies species);
    }

    /// <summary>What forest growth needs from the weather and water model.</summary>
    internal interface IForestEnvironment
    {
        /// <summary>Relative shortwave radiation right now (0..1).</summary>
        double Radiation { get; }
        /// <summary>Mean radiation of the running month.</summary>
        double PeriodRadiation { get; }
        /// <summary>Water-limited growth factor of the finished month.</summary>
        double GrowthFactor(int tileId, ForestSpecies species);
        /// <summary>Water response under today's soil water.</summary>
        double CurrentWaterFactor(int tileId, ForestSpecies species);
    }
}
