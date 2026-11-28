using System.Drawing;

namespace ForesTycoon.TreeModels;

/// <summary>Reference dimensions used to place ground decals, weather sources and stumps.</summary>
internal readonly record struct TreeModel(
    float TrunkHeight,
    float TrunkRadius,
    float CrownRadius,
    float CrownHeight,
    // How far the crown is pulled down over the bole, as a fraction of its height.
    float CrownDrop,
    Color TrunkColor)
{
    public float TotalHeight => TrunkHeight + CrownHeight;

    /// <summary>Share of the tree's height that is bare stem, before the crown starts.</summary>
    public float BareStemFraction => TotalHeight <= 0f ? 0f : TrunkHeight / TotalHeight;

    public static TreeModel For(ForestSpecies species) => species switch
    {
        // Narrow whorled spire branching almost from the ground; barely any bare bole.
        ForestSpecies.Spruce => new TreeModel(
            0.55f, 0.26f, 1.77f, 8.8f, 0.02f,
            Color.FromArgb(74, 54, 38)),

        // Slender white stem, light airy crown carried on a few fine limbs.
        ForestSpecies.Birch => new TreeModel(
            2.2f, 0.16f, 1.75f, 5.3f, 0.05f,
            Color.FromArgb(208, 208, 196)),

        // Short heavy bole forking into thick limbs under a broad spreading dome.
        ForestSpecies.Oak => new TreeModel(
            1.45f, 0.38f, 2.35f, 4.65f, 0.07f,
            Color.FromArgb(110, 84, 54)),

        // Tall smooth grey column under a high egg-shaped crown.
        ForestSpecies.Beech => new TreeModel(
            1.80f, 0.25f, 2.10f, 5.50f, 0.06f,
            Color.FromArgb(146, 134, 116)),

        _ => new TreeModel(
            2.0f, 0.30f, 1.70f, 3.6f, 0.10f,
            Color.FromArgb(115, 72, 32))
    };
}
