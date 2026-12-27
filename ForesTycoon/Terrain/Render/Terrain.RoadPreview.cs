using System;
using System.Collections.Generic;
using System.Drawing;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    partial class Terrain
    {
        // Muted miniature materials: warm asphalt and earth shoulders in the forest palette.
        private static readonly Color RoadSurfaceColor = Color.FromArgb(98, 100, 98);
        private static readonly Color RoadShoulder     = Color.FromArgb(151, 143, 117);

        // Húzás közbeni előnézet csempéi (remove = bontás, piros előnézet).
        private readonly List<TerrainMap.RoadPlanStep> previewTiles = new List<TerrainMap.RoadPlanStep>();
        private bool previewRemove;
        // Repair preview: worn road tiles on the dragged path light up, the rest stay as they are.
        private bool previewRepair;

        // Skid-trail preview: the dragged path drawn as faint ruts (red when removing).
        private bool previewSkidTrail;

        // Canal preview: the dragged bed in water blue, clay when the cut would break a road.
        private static readonly Color CanalPreviewWater = Color.FromArgb(92, 160, 220);
        private bool previewCanal, canalValid;
        private (int, int)? canalEndpoints;

        public void SetCanalPreview(int startTileId, int endTileId)
        {
            if (canalEndpoints == (startTileId, endTileId)) return; // the slope cascade check is too costly per frame
            SetRoadPreview(startTileId, endTileId, false);
            previewSkidTrail = previewCanal = true;
            canalValid = map.CanDigCanal(startTileId, endTileId);
            canalEndpoints = (startTileId, endTileId);
        }

        public void SetSkidTrailPreview(int startTileId, int endTileId, bool remove)
        {
            SetRoadPreview(startTileId, endTileId, false);
            previewRemove = remove;
            previewSkidTrail = true;
        }

        private (int Start, int End)? maintenanceEndpoints;
        private IEnumerator<int> maintenanceSearch;
        public void SetMaintenancePreview(int start, int end)
        {
            if (maintenanceEndpoints != (start, end)) {
                ClearRoadPreview();
                maintenanceEndpoints = (start, end);
                maintenanceSearch = BuildMaintenancePreview(start, end).GetEnumerator();
                previewRepair = true;
                previewRemove = previewSkidTrail = false;
            }
            for (int i = 0; maintenanceSearch != null && i < 128; i++)
                if (!maintenanceSearch.MoveNext()) {
                    maintenanceSearch.Dispose();
                    maintenanceSearch = null;
                }
        }

        private IEnumerable<int> BuildMaintenancePreview(int start, int end)
        {
            var route = new WorkResult<(int[] Path, float Cost)>();
            foreach (int unit in map.MaintenancePathWork(start, end, route)) yield return unit;
            foreach (int tile in route.Value.Path) {
                previewTiles.Add(new(tile, map.GetNetworkEdges(tile)));
                yield return 1;
            }
        }

        private RoadNetworkPlan.PassingEstimate? passingPreview;
        public void SetPassingPlacePreview(RoadNetworkPlan.PassingEstimate plan, bool remove)
        {
            SetRoadPreview(plan.From, plan.To, false);
            previewRemove = remove || plan.Problem != null;
            passingPreview = plan;
        }

        public void SetRoadRepairPreview(int startTileId, int endTileId)
        {
            SetRoadPreview(startTileId, endTileId, false);
            previewRepair = true;
        }

        public void SetRoadPreview(int startTileId, int endTileId, bool remove, RoadBend bend = RoadBend.Natural, RoadPaving? surface = null)
        {
            Tile from = startTileId >= 0 && startTileId < tiles.Length ? tiles[startTileId] : null;
            Tile to = endTileId >= 0 && endTileId < tiles.Length ? tiles[endTileId] : null;
            SetRoadPreview(from, to, remove, bend);
            previewSurface = surface;
        }

        // The surface the road tool lays: its ghost shows on the ground before the click. Null keeps the plain plan colours.
        private RoadPaving? previewSurface;

        public void SetRoadPreview(Tile a, Tile b, bool remove, RoadBend bend = RoadBend.Natural)
        {
            previewTiles.Clear();
            passingPreview = null;
            previewSurface = null;
            previewRemove = remove; previewRepair = false; previewSkidTrail = false; previewCanal = false; canalEndpoints = null;
            previewTiles.AddRange(map.BuildRoadPlan(a, b, remove, bend));
        }
        public void ClearRoadPreview()
        {
            maintenanceSearch?.Dispose();
            maintenanceSearch = null;
            maintenanceEndpoints = null;
            previewTiles.Clear();
            passingPreview = null;
            canalEndpoints = null;
        }
        public int RoadPreviewCount => previewTiles.Count;
        public bool CanalPreviewValid => previewCanal && canalValid;
    }
}
