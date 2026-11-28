using System.Collections.Generic;
using System.Drawing;
using System.Runtime.CompilerServices;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    partial class Terrain
    {
        private readonly ConditionalWeakTable<int[], HashSet<int>> parcelTiles = new();
        private readonly List<HarvestSite> activeHarvestSites = new();

        internal void DrawHarvestSites(ForestryLogistics logistics, TimberInventory inventory = null)
        {
            if (logistics == null) return;
            activeHarvestSites.Clear();
            foreach (var site in logistics.Sites)
                if ((inventory == null ? logistics.Volume(site) : inventory.Sites.GetValueOrDefault(site)) > .001f) activeHarvestSites.Add(site);
            if (activeHarvestSites.Count == 0) return;

            using var state = RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false).StrokeWidthPoints(DioramaScale.ParcelBoundaryPoints);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
            {
                DynamicPrimitiveBatch.Color4(Color.FromArgb(23, 245, 190, 89));
                foreach (var site in activeHarvestSites)
                    foreach (int id in site.Tiles) TileQuad(tiles[id]);
            });
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Lines, () =>
            {
                DynamicPrimitiveBatch.Color4(Color.FromArgb(245, 255, 235, 166));
                foreach (var site in activeHarvestSites)
                {
                    var members = parcelTiles.GetValue(site.Tiles, static ids => new(ids));
                    int rows = settings.TileRows;
                    foreach (int id in site.Tiles)
                    {
                        var t = tiles[id];
                        int v = id % rows;
                        if (v == 0 || !members.Contains(id - 1)) Dash(t.W, t.S);
                        if (!members.Contains(id + rows)) Dash(t.S, t.E);
                        if (v == rows - 1 || !members.Contains(id + 1)) Dash(t.E, t.N);
                        if (!members.Contains(id - rows)) Dash(t.N, t.W);
                    }
                }
            });
        }

        private static void Dash(Node start, Node end)
        {
            var a = new Vector3(start.xPos, start.yPos, start.zPos + .04f);
            var b = new Vector3(end.xPos, end.yPos, end.zPos + .04f);
            for (int i = 0; i < 4; i++) {
                DynamicPrimitiveBatch.Vertex3(Vector3.Lerp(a, b, i / 4f));
                DynamicPrimitiveBatch.Vertex3(Vector3.Lerp(a, b, (i + .66f) / 4f));
            }
        }
    }
}
