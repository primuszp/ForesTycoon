using System;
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

        // Forestry marking: white stakes with a red band, as foresters tape a felling boundary.
        private static readonly Color StakeWood = Color.FromArgb(214, 206, 188), StakeBand = Color.FromArgb(196, 62, 48);

        internal void DrawHarvestSites(ForestryLogistics logistics, TimberInventory inventory = null)
        {
            if (logistics == null) return;
            activeHarvestSites.Clear();
            foreach (var site in logistics.Sites)
                if ((inventory == null ? logistics.Volume(site) : inventory.Sites.GetValueOrDefault(site)) > .001f) activeHarvestSites.Add(site);
            if (activeHarvestSites.Count == 0) return;

            // Boundary stakes stand on every outer corner of the parcel, so the felling area reads at diorama scale
            // even where the dashed line hides under the canopy.
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
            {
                foreach (var site in activeHarvestSites)
                    VisitBoundary(site, (start, end) => Stake(start, end));
            });

            using var state = RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false).StrokeWidthPoints(DioramaScale.ParcelBoundaryPoints);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
            {
                DynamicPrimitiveBatch.Color4(Color.FromArgb(30, 236, 176, 92));
                foreach (var site in activeHarvestSites)
                    foreach (int id in site.Tiles) TileQuad(tiles[id]);
            });
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Lines, () =>
            {
                DynamicPrimitiveBatch.Color4(Color.FromArgb(245, 255, 235, 166));
                foreach (var site in activeHarvestSites) VisitBoundary(site, Dash);
            });
        }

        /// <summary>Every outer edge of a parcel, wound consistently around it.</summary>
        private void VisitBoundary(HarvestSite site, Action<Node, Node> edge)
        {
            var members = parcelTiles.GetValue(site.Tiles, static ids => new(ids));
            int rows = settings.TileRows;
            foreach (int id in site.Tiles)
            {
                var t = tiles[id];
                int v = id % rows;
                if (v == 0 || !members.Contains(id - 1)) edge(t.W, t.S);
                if (!members.Contains(id + rows)) edge(t.S, t.E);
                if (v == rows - 1 || !members.Contains(id + 1)) edge(t.E, t.N);
                if (!members.Contains(id - rows)) edge(t.N, t.W);
            }
        }

        private static void Stake(Node start, Node end)
        {
            var a = new Vector3(start.xPos, start.yPos, start.zPos);
            float edge = (new Vector3(end.xPos, end.yPos, end.zPos) - a).Length;
            float w = edge * .018f, h = edge * .16f;
            VehicleCargoGeometry.Box(Matrix4.Identity, a - new Vector3(w, w, 0), a + new Vector3(w, w, h), StakeWood);
            VehicleCargoGeometry.Box(Matrix4.Identity, a + new Vector3(-w * 1.15f, -w * 1.15f, h * .62f), a + new Vector3(w * 1.15f, w * 1.15f, h * .82f), StakeBand);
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
