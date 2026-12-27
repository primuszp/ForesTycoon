using System;
using System.Drawing;

namespace ForesTycoon
{
    // Shared dimensions and colour helpers for stumps, ground contact and weather sources.
    // Living tree geometry is owned by TreeModels/DendroTreeGenerator.
    partial class Terrain
    {
        /// <summary>
        /// Species code carried in the vertex alpha of bark and crown geometry. The surface
        /// shader decodes it (alpha − 246) to pick the species' bark and foliage pattern;
        /// 247 marks fresh-cut end grain. Plain geometry keeps alpha 255.
        /// </summary>
        internal static int SurfaceSpeciesCode(ForestSpecies species) => TreeScale.SurfaceSpeciesCode(species);
        internal const int CutWoodCode = 247;

        private static Color Shade(Color color, float factor) => Color.FromArgb(
            Channel(color.R * factor), Channel(color.G * factor), Channel(color.B * factor));

        private static int Channel(float value) => Math.Clamp((int)value, 0, 255);

        private static int Mix(int from, int to, float t) =>
            Math.Clamp((int)(from + (to - from) * t), 0, 255);

        // Independent full-width samples: shifting first collapses the random range.
        internal static float TreeRandom(uint seed, uint channel) =>
            UnitFloat(TreeHash(unchecked((int)seed), channel));

        private static float UnitFloat(uint value) => (value >> 8) * (1f / 16777216f);

        private static uint TreeHash(int tileId, uint salt)
        {
            uint value = unchecked((uint)tileId * 0x9E3779B9u) ^ unchecked(salt * 0x85EBCA6Bu);
            return Hash32.Mix(value);
        }
    }
}
