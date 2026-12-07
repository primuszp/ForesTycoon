using System;
using System.Drawing;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    partial class Terrain
    {
        internal void DrawRivers(RenderContext context, bool showGrid, bool curvedInspection = false)
        {
            if (CurvedEstate || curvedInspection || riverNodeIds.Count == 0) return;

            if (!visibleRegion.RiversReady || visibleRegion.RiverVersion != map.SurfaceVersion) {
                visibleRegion.Rivers.Clear();
                foreach (Tile tile in visibleTiles)
                    if (!HasDynamicWater(tile) && CanRenderFallbackRiver(tile)) visibleRegion.Rivers.Add(tile);
                visibleRegion.RiverVersion = map.SurfaceVersion;
                visibleRegion.RiversReady = true;
            }
            if (visibleRegion.Rivers.Count == 0) return;

            float t = WaterAnimationTime(context) * 1.4f;
            using var state = RenderDevice.CreateStateScope().AlphaBlend();
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
            {
                foreach (Tile tile in visibleRegion.Rivers)
                {
                    float baseZ = tile.Low * tileSizeM + RiverWaterHeight;
                    // Flowing water freezes last, like a pond.
                    bool frozen = WaterIce.Frozen(WaterIceLevel, deep: true);
                    float at = frozen ? 0 : t;
                    DynamicPrimitiveBatch.Color4(frozen ? IceDeep : CountRiverCorners(tile) == 4 ? WaterDeep : WaterShallow);
                    DynamicPrimitiveBatch.Vertex3(RiverPoint(tile.W, baseZ, at));
                    DynamicPrimitiveBatch.Vertex3(RiverPoint(tile.S, baseZ, at));
                    DynamicPrimitiveBatch.Vertex3(RiverPoint(tile.E, baseZ, at));
                    DynamicPrimitiveBatch.Vertex3(RiverPoint(tile.N, baseZ, at));
                }
            });

            if (!showGrid) return;
            state.DepthWrite(false);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Lines, () =>
            {
                DynamicPrimitiveBatch.Color4(WaterGrid);
                foreach (Tile tile in visibleRegion.Rivers)
                {
                    float baseZ = tile.Low * tileSizeM + RiverWaterHeight;
                    Vector3 w = RiverPoint(tile.W, baseZ, t), s = RiverPoint(tile.S, baseZ, t);
                    Vector3 e = RiverPoint(tile.E, baseZ, t), n = RiverPoint(tile.N, baseZ, t);
                    WaterEdge(w,s); WaterEdge(s,e); WaterEdge(e,n); WaterEdge(n,w);
                }
            }, WaterGridStroke);
        }

        private Vector3 RiverPoint(Node node, float baseZ, float time) => new(node.xPos, node.yPos,
            ApplyClampedWave(node.xPos, node.yPos, baseZ, RiverWaterHeight, time));

        private bool CanRenderFallbackRiver(Tile tile) => hydro.CanRenderFallbackRiver(tile);

        // The swell follows elapsed frame time at every calendar speed. All wave frequencies repeat in 200π seconds.
        internal static float WaterAnimationTime(RenderContext context) => (float)(context.TotalTimeSeconds % (200 * Math.PI));

        // Három egymásra szuperponált hullám egy adott (x,y) pozícióra.
        // Amplitúdó szándékosan kicsi: Transport Tycoon-szerű, finoman remegő felszín.
        private const float WAVE_MAX = 0.36f;
        private readonly record struct WaterNodeSample(float Wave, float SurfaceZ);
        private WaterNodeSample[] waterNodeSamples;
        private uint[] waterNodeSampleVersions;
        private uint waterSampleVersion;
        private float waterSampleTime = float.NaN;
        private ulong waterSampleSurfaceVersion;
        private float[] waterSampleDepths;

        private WaterNodeSample SampleWaterNode(Node node, float t)
        {
            if (waterNodeSamples == null)
            {
                waterNodeSamples = new WaterNodeSample[nodes.Length];
                waterNodeSampleVersions = new uint[nodes.Length];
            }
            if (t != waterSampleTime || waterSampleSurfaceVersion != map.SurfaceVersion || !ReferenceEquals(waterSampleDepths, nodeWaterDepth))
            {
                waterSampleDepths = nodeWaterDepth;
                waterSampleTime = t;
                waterSampleSurfaceVersion = map.SurfaceVersion;
                if (++waterSampleVersion == 0)
                {
                    Array.Clear(waterNodeSampleVersions);
                    waterSampleVersion = 1;
                }
            }
            if (waterNodeSampleVersions[node.Id] != waterSampleVersion)
            {
                float wave = WaveAt(node.xPos, node.yPos, t);
                float depth = nodeWaterDepth[node.Id];
                float z = depth < MinimumWaterDepth ? hydro.RestWaterLevel(node)
                    : ApplyClampedWave(node.xPos, node.yPos, node.zPos + depth, depth, t, wave);
                waterNodeSamples[node.Id] = new WaterNodeSample(wave, z);
                waterNodeSampleVersions[node.Id] = waterSampleVersion;
            }
            return waterNodeSamples[node.Id];
        }

        private float WaveAt(float x, float y, float t)
        {
            const float A1 = 0.20f, F1x = 0.028f, F1y = 0.021f, S1 = 0.95f;
            const float A2 = 0.11f, F2x = 0.052f, F2y = 0.044f, S2 = 1.75f;
            const float A3 = 0.05f, F3x = 0.094f, F3y = 0.070f, S3 = 3.20f;
            float swell  = A1 * (float)Math.Sin(t * S1 + x * F1x + y * F1y);
            float cross  = A2 * (float)Math.Sin(t * S2 - x * F2x + y * F2y + 0.8f);
            float ripple = A3 * (float)Math.Sin(t * S3 + x * F3x - y * F3y + 1.7f);
            return swell + cross + ripple;
        }

        private float GetShoreWaveFactor(float localDepth)
        {
            float usableDepth = Math.Max(0f, localDepth - MinimumWaterDepth);
            if (usableDepth <= 0f) return 0f;
            float normalized = Math.Min(1f, usableDepth / 0.85f);
            float rise = normalized * normalized * (3f - 2f * normalized);
            float fade = 1f - Math.Min(1f, Math.Max(0f, (usableDepth - 0.55f) / 0.80f));
            fade = fade * fade * (3f - 2f * fade);
            return rise * fade;
        }

        private float GetWaveMotionBudget(float localDepth)
        {
            float usableDepth = Math.Max(0f, localDepth - MinimumWaterDepth);
            if (usableDepth <= 0f) return 0f;
            float ramp = Math.Min(1f, usableDepth / 0.90f);
            ramp = ramp * ramp * (3f - 2f * ramp);
            float shore = GetShoreWaveFactor(localDepth);
            return Math.Min(usableDepth * (0.30f + shore * 0.18f),
                            0.025f + ramp * 0.34f + shore * 0.06f);
        }

        private float ApplyClampedWave(float x, float y, float baseWaterZ, float localDepth, float t)
            => ApplyClampedWave(x, y, baseWaterZ, localDepth, t, WaveAt(x, y, t));

        private float ApplyClampedWave(float x, float y, float baseWaterZ, float localDepth, float t, float wave)
        {
            float shore = GetShoreWaveFactor(localDepth);
            if (shore > 0f)
            {
                wave += 0.09f * shore * (float)Math.Sin(t * 4.1f + x * 0.115f - y * 0.082f + 0.4f)
                      + 0.05f * shore * (float)Math.Sin(t * 5.6f - x * 0.160f + y * 0.126f + 1.3f);
            }
            float budget = GetWaveMotionBudget(localDepth);
            return baseWaterZ + Math.Max(-budget, Math.Min(budget, wave));
        }

        private void WaterVertex(Node node, float t, Color baseColor)
        {
            var sample = SampleWaterNode(node, t);
            float n = Math.Max(-1f, Math.Min(1f, sample.Wave / WAVE_MAX));
            int shift = (int)(n * 20f);
            DynamicPrimitiveBatch.Color4(Color.FromArgb(baseColor.A,
                Math.Max(0, Math.Min(255, baseColor.R + shift)),
                Math.Max(0, Math.Min(255, baseColor.G + (int)(shift * 1.4f))),
                Math.Max(0, Math.Min(255, baseColor.B + (int)(shift * 0.6f)))));
            DynamicPrimitiveBatch.Vertex3(node.xPos, node.yPos, sample.SurfaceZ);
        }

        internal float NodeWaterZ(Node node, float t)
            => SampleWaterNode(node, t).SurfaceZ;

        // One calm, slightly green-teal palette for rivers and standing water, so both read as the
        // same water body and sit with the muted meadow and foliage tones of the diorama.
        private static readonly Color WaterDeep = Color.FromArgb(200, 40, 104, 140);
        private static readonly Color WaterShallow = Color.FromArgb(135, 84, 148, 168);
        // Pale, opaque winter ice; ponds keep a little of their depth colour under it.
        private static readonly Color IceShallow = Color.FromArgb(235, 214, 230, 236);
        private static readonly Color IceDeep = Color.FromArgb(235, 176, 206, 222);
        /// <summary>Ice on standing water, 0..1 (<see cref="WaterIce"/>); set each frame by the renderer.</summary>
        internal float WaterIceLevel;
        private static readonly Color WaterGrid = Color.FromArgb(180, 135, 192, 204);
        private static readonly (float WidthPixels, float DepthBias) WaterGridStroke = (DioramaScale.TileGridPixels, .0004f);

        private static void WaterEdge(Vector3 a, Vector3 b)
        {
            DynamicPrimitiveBatch.Vertex3(a);
            DynamicPrimitiveBatch.Vertex3(b);
        }

        internal void DrawWater(RenderContext context, bool showGrid, bool curvedInspection = false)
        {
            if (nodeWaterDepth == null) return;
            if (CurvedEstate || curvedInspection) { DrawShoreWater(context,showGrid); return; }
            float t = WaterAnimationTime(context);
            using var state = RenderDevice.CreateStateScope().AlphaBlend();
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
            {
                foreach (Tile tile in visibleTiles)
                {
                    if (!HasDynamicWater(tile)) continue;
                    int wetCount = 0;
                    if (nodeWaterDepth[tile.W.Id] >= MinimumWaterDepth) wetCount++;
                    if (nodeWaterDepth[tile.S.Id] >= MinimumWaterDepth) wetCount++;
                    if (nodeWaterDepth[tile.E.Id] >= MinimumWaterDepth) wetCount++;
                    if (nodeWaterDepth[tile.N.Id] >= MinimumWaterDepth) wetCount++;
                    bool deep = wetCount >= 3, frozen = WaterIce.Frozen(WaterIceLevel, deep);
                    Color color = frozen ? (deep ? IceDeep : IceShallow) : deep ? WaterDeep : WaterShallow;
                    // Ice holds still: the waves stop where the surface froze.
                    float at = frozen ? 0 : t;
                    WaterVertex(tile.W, at, color);
                    WaterVertex(tile.S, at, color);
                    WaterVertex(tile.E, at, color);
                    WaterVertex(tile.N, at, color);
                }
            });

            if (!showGrid) return;
            state.DepthWrite(false);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Lines, () =>
            {
                DynamicPrimitiveBatch.Color4(WaterGrid);
                foreach (Tile tile in visibleTiles)
                {
                    if (!HasDynamicWater(tile)) continue;
                    // Every wet edge has a wet tile on either side. Own its south/west edges,
                    // plus the outer map edges. Mixed edges end at the shore.
                    DrawWetEdge(tile,0,tile.W,tile.S);
                    DrawWetEdge(tile,3,tile.W,tile.N);
                    if (tile.S.U == nodeCols - 1) DrawWetEdge(tile,1,tile.S,tile.E);
                    if (tile.N.V == nodeRows - 1) DrawWetEdge(tile,2,tile.N,tile.E);
                }
            }, WaterGridStroke);

            void DrawWetEdge(Tile tile,int side,Node a,Node b)
            {
                if (nodeWaterDepth[a.Id] < MinimumWaterDepth && nodeWaterDepth[b.Id] < MinimumWaterDepth) return;
                if (ClipWaterEdge(a, b, t, out var topA, out var topB, out _, out _)) WaterEdge(topA, topB);
            }
        }

        internal void DrawWaterWalls(RenderContext context, bool curvedInspection = false)
        {
            if (nodeWaterDepth == null) return;

            if (CurvedEstate || curvedInspection) { DrawShoreWaterWalls(context); return; }
            float t = WaterAnimationTime(context);

            using var state = RenderDevice.CreateStateScope().AlphaBlend();
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
            {
                foreach (Tile tile in visibleTiles)
                {
                    // On an interior edge any wet endpoint is shared by two water tiles.
                    // Only the cut sides of the diorama expose a vertical face.
                    if (tile.W.V == 0) Rim(tile,0,tile.W,tile.S);
                    if (tile.S.U == nodeCols - 1) Rim(tile,1,tile.S,tile.E);
                    if (tile.N.V == nodeRows - 1) Rim(tile,2,tile.N,tile.E);
                    if (tile.W.U == 0) Rim(tile,3,tile.W,tile.N);
                }
            });
            void Rim(Tile tile,int side,Node a,Node b) {
                if (nodeWaterDepth[a.Id] < MinimumWaterDepth && nodeWaterDepth[b.Id] < MinimumWaterDepth) return;
                if (side >= 2) TryDrawWaterWall(b,a,t);
                else TryDrawWaterWall(a,b,t);
            }
        }

        private void TryDrawWaterWall(Node a, Node b, float t)
        {
            if (nodeWaterDepth[a.Id] < MinimumWaterDepth && nodeWaterDepth[b.Id] < MinimumWaterDepth) return;
            if (!ClipWaterEdge(a, b, t, out var topA, out var topB, out var bedA, out var bedB)) return;

            WaterWall(topA,topB,bedA,bedB);
        }

        private static void WaterWall(Vector3 topA,Vector3 topB,Vector3 bedA,Vector3 bedB)
        {
            DynamicPrimitiveBatch.Color4(Color.FromArgb(155,  55, 130, 195)); DynamicPrimitiveBatch.Vertex3(topA);
            DynamicPrimitiveBatch.Vertex3(topB);
            DynamicPrimitiveBatch.Color4(Color.FromArgb(225,   8,  35,  85)); DynamicPrimitiveBatch.Vertex3(bedB);
            DynamicPrimitiveBatch.Vertex3(bedA);
        }

        // The border and rim end where the sloping bed crosses the animated top edge.
        private bool ClipWaterEdge(Node a, Node b, float t, out Vector3 topA, out Vector3 topB,
            out Vector3 bedA, out Vector3 bedB)
        {
            topA = new(a.xPos, a.yPos, NodeWaterZ(a, t)); topB = new(b.xPos, b.yPos, NodeWaterZ(b, t));
            bedA = new(a.xPos, a.yPos, a.zPos); bedB = new(b.xPos, b.yPos, b.zPos);
            return ClipAtBed(ref topA,ref topB,ref bedA,ref bedB);
        }

        internal static bool ClipAtBed(ref Vector3 topA,ref Vector3 topB,ref Vector3 bedA,ref Vector3 bedB)
        {
            float heightA = topA.Z - bedA.Z, heightB = topB.Z - bedB.Z;
            if (heightA <= 0 && heightB <= 0) return false;
            if (heightA < 0 || heightB < 0)
            {
                Vector3 shore = Vector3.Lerp(topA, topB, heightA / (heightA - heightB));
                if (heightA < 0) topA = bedA = shore;
                else topB = bedB = shore;
            }
            return true;
        }
    }
}
