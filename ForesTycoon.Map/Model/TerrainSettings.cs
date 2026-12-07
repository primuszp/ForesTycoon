using System;

namespace ForesTycoon.Map
{
    sealed class TerrainSettings
    {
        public static readonly TerrainSettings Default = new TerrainSettings(
            nodeColumns: 65,
            nodeRows: 65,
            tileWidth: 5,
            tileHeight: 5,
            heightScale: 2,
            minimumWaterDepth: 0.04f,
            riverWaterHeight: 0.55f,
            seaLevel: 3.0f,
            seed: 42,
            maxHeight: 6);

        public int NodeColumns { get; }
        public int NodeRows { get; }
        public int TileWidth { get; }
        public int TileHeight { get; }
        public int HeightScale { get; }
        public float MinimumWaterDepth { get; }
        public float RiverWaterHeight { get; }
        public float SeaLevel { get; }
        // Resting water sits below its hydraulic reference, leaving room for the animated crests.
        internal const float ShoreFreeboard = 0.5f;
        internal float GroundwaterLevel => SeaLevel - ShoreFreeboard;
        public int Seed { get; }
        public int MaxHeight { get; }
        public ForestPattern ForestPattern { get; }
        /// <summary>Rolling hills instead of the classic terraced relief; false keeps older maps identical.</summary>
        public bool RollingRelief { get; }

        /// <summary>Másolat új seed-del (terep-regeneráláshoz).</summary>
        public TerrainSettings WithSeed(int seed) => new TerrainSettings(
            NodeColumns, NodeRows, TileWidth, TileHeight, HeightScale,
            MinimumWaterDepth, RiverWaterHeight, SeaLevel, seed, MaxHeight, ForestPattern, RollingRelief);

        public TerrainSettings WithNodeSize(int nodeSize, int seed) => new TerrainSettings(
            nodeSize, nodeSize, TileWidth, TileHeight, HeightScale,
            MinimumWaterDepth, RiverWaterHeight, SeaLevel, seed, MaxHeight, ForestPattern, RollingRelief);

        /// <summary>Copy with another relief height: the highest terrain level, <see cref="HeightScale"/> metres each.</summary>
        public TerrainSettings WithMaxHeight(int maxHeight) => new TerrainSettings(
            NodeColumns, NodeRows, TileWidth, TileHeight, HeightScale,
            MinimumWaterDepth, RiverWaterHeight, SeaLevel, Seed, maxHeight, ForestPattern, RollingRelief);

        public TerrainSettings WithForestPattern(ForestPattern pattern) => new TerrainSettings(
            NodeColumns,NodeRows,TileWidth,TileHeight,HeightScale,MinimumWaterDepth,RiverWaterHeight,SeaLevel,Seed,MaxHeight,pattern,RollingRelief);

        public TerrainSettings WithRollingRelief(bool rolling) => new TerrainSettings(
            NodeColumns, NodeRows, TileWidth, TileHeight, HeightScale,
            MinimumWaterDepth, RiverWaterHeight, SeaLevel, Seed, MaxHeight, ForestPattern, rolling);

        public int TileColumns => NodeColumns - 1;
        public int TileRows => NodeRows - 1;
        public int OffsetX => TileWidth * NodeColumns / 2;
        public int OffsetY => TileHeight * NodeRows / 2;

        public TerrainSettings(
            int nodeColumns,
            int nodeRows,
            int tileWidth,
            int tileHeight,
            int heightScale,
            float minimumWaterDepth,
            float riverWaterHeight,
            float seaLevel,
            int seed = 42,
            int maxHeight = 6,
            ForestPattern forestPattern = ForestPattern.Natural,
            bool rollingRelief = false)
        {
            if (nodeColumns < 2) throw new ArgumentOutOfRangeException(nameof(nodeColumns));
            if (nodeRows < 2) throw new ArgumentOutOfRangeException(nameof(nodeRows));
            if (tileWidth <= 0) throw new ArgumentOutOfRangeException(nameof(tileWidth));
            if (tileHeight <= 0) throw new ArgumentOutOfRangeException(nameof(tileHeight));
            if (heightScale <= 0) throw new ArgumentOutOfRangeException(nameof(heightScale));
            if (minimumWaterDepth <= 0f) throw new ArgumentOutOfRangeException(nameof(minimumWaterDepth));
            if (riverWaterHeight <= 0f) throw new ArgumentOutOfRangeException(nameof(riverWaterHeight));
            if (nodeColumns != nodeRows)
                throw new ArgumentException("Terrain generation currently requires a square node grid.");
            if (maxHeight <= 0) throw new ArgumentOutOfRangeException(nameof(maxHeight));

            NodeColumns = nodeColumns;
            NodeRows = nodeRows;
            TileWidth = tileWidth;
            TileHeight = tileHeight;
            HeightScale = heightScale;
            MinimumWaterDepth = minimumWaterDepth;
            RiverWaterHeight = riverWaterHeight;
            SeaLevel = seaLevel;
            Seed = seed;
            if (!Enum.IsDefined(forestPattern)) throw new ArgumentOutOfRangeException(nameof(forestPattern));
            MaxHeight = maxHeight;
            ForestPattern = forestPattern;
            RollingRelief = rollingRelief;
        }

    }
}
