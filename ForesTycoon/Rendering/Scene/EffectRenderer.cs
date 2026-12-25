using System;
using System.Drawing;
using OpenTK.Mathematics;

namespace ForesTycoon.Effects
{
    static class EffectRenderer
    {
        public static int Draw(WorldEffectSystem effects, float interpolationAlpha, int budget = 512)
        {
            ArgumentNullException.ThrowIfNull(effects);
            if (budget < 0 || budget > WorldEffectSystem.MaxActiveEffects) throw new ArgumentOutOfRangeException(nameof(budget));
            int submitted = Math.Min(effects.Count, budget);
            if (submitted == 0) return 0;

            using (RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false))
            {
                DynamicPrimitiveBatch.Draw(PrimitiveTopology.Lines, () =>
                {
                    for (int i = effects.Count - submitted; i < effects.Count; i++) DrawPulse(effects.Active[i], interpolationAlpha);
                });
            }
            return submitted;
        }

        private static void DrawPulse(WorldEffect effect, float interpolationAlpha)
        {
            if (effect.Kind == WorldEffectKind.RoadWorks) return; // drawn as machines, not as a ring
            // The shared selection palette (docs/ui-ux-design.md §8): moss confirms, sand reshapes, amber marks timber,
            // clay refuses; vehicles keep the info blue of the HUD.
            Color color = effect.Kind switch
            {
                WorldEffectKind.TerrainChanged => SelectionStyle.Sand,
                WorldEffectKind.RoadChanged => SelectionStyle.Moss,
                WorldEffectKind.VehicleSpawned => Color.FromArgb(148, 192, 224),
                WorldEffectKind.TreePlanted => SelectionStyle.Moss,
                WorldEffectKind.ForestHarvested => SelectionStyle.Amber,
                WorldEffectKind.StructurePlaced => SelectionStyle.Moss,
                WorldEffectKind.ForestryRejected => SelectionStyle.Clay,
                _ => Color.White
            };
            float progress = effect.Timeline.SampleProgress(interpolationAlpha);
            // Two rings ease out from the spot, the second a little later: a soft confirmation, no bounce.
            Ring(progress, 1f);
            Ring(Math.Clamp((progress - .18f) / .82f, 0, 1), .7f);

            void Ring(float t, float strength)
            {
                if (t <= 0) return;
                float eased = 1 - (1 - t) * (1 - t) * (1 - t);
                float radius = 0.45f + eased * (effect.Kind == WorldEffectKind.StructurePlaced ? 3.2f : 2.2f);
                float z = effect.Position.Z + 0.08f + eased * 0.2f;
                DynamicPrimitiveBatch.Color4(Color.FromArgb((int)(220 * strength * (1f - t) * (1f - t)), color));
                const int segments = 24;
                for (int i = 0; i < segments; i++)
                {
                    float angleA = i * MathF.Tau / segments;
                    float angleB = (i + 1) * MathF.Tau / segments;
                    DynamicPrimitiveBatch.Vertex3(effect.Position.X + MathF.Cos(angleA) * radius,
                        effect.Position.Y + MathF.Sin(angleA) * radius, z);
                    DynamicPrimitiveBatch.Vertex3(effect.Position.X + MathF.Cos(angleB) * radius,
                        effect.Position.Y + MathF.Sin(angleB) * radius, z);
                }
            }
        }
    }
}
