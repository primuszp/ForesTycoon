using System;
using System.Collections.Generic;
using System.Drawing;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    partial class Terrain
    {
        private readonly ForestMaterial forestMaterial = new ForestMaterial();
        internal int ForestChunkRebuilds { get; private set; }
        internal long TotalForestChunkRebuilds { get; private set; }

        internal void DrawTrees(ForestSystem forest, RenderContext context, GraphicsSettings graphics = null, bool deferMaintenance = false)
        {
            ForestChunkRebuilds = 0;
            DrawIndividualTrees(forest, context, graphics, deferMaintenance);
        }

        private void DrawForestFloor(TreeInstance tree)
        {
            float radius = TreeModel.For(tree.Stand.Species).CrownRadius * tree.Scale * 1.35f;
            bool oak = tree.Stand.Species is ForestSpecies.Oak or ForestSpecies.SessileOak or ForestSpecies.TurkeyOak;
            Color litter = oak ? Color.FromArgb(88, 62 + (tree.Seed & 7), 43, 21) : Color.FromArgb(65, 31, 48, 18);
            const int sides = 12;
            for (int side = 0; side < sides; side++)
            {
                Point(tree.X, tree.Y, litter.A);
                float a = MathF.Tau * side / sides, b = MathF.Tau * (side + 1) / sides;
                Point(tree.X + MathF.Cos(a) * radius, tree.Y + MathF.Sin(a) * radius, 0);
                Point(tree.X + MathF.Cos(b) * radius, tree.Y + MathF.Sin(b) * radius, 0);
            }
            void Point(float x, float y, int alpha)
            {
                int u = Math.Clamp((int)MathF.Floor((x + offsetX) / tileSizeH), 0, settings.TileColumns - 1);
                int v = Math.Clamp((int)MathF.Floor((y + offsetY) / tileSizeV), 0, settings.TileRows - 1);
                Tile tile = getTileByCoords(u, v);
                ContactPoint(tile, Math.Clamp((x - tile.W.xPos) / tileSizeH, 0, 1),
                    Math.Clamp((y - tile.W.yPos) / tileSizeV, 0, 1), out float px, out float py, out float pz);
                DynamicPrimitiveBatch.Color4(Color.FromArgb(alpha, litter));
                DynamicPrimitiveBatch.Vertex3(px, py, pz + 0.015f);
            }
        }



        private IEnumerable<int> DisposeForestGeometryWork()
        {
            foreach (int unit in DisposeIndividualForestWork()) yield return unit;
            foreach (int unit in DisposePlantationsWork()) yield return unit;
            forestMaterial.Dispose();
        }
    }
}
