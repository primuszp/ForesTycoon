using System;
using System.Drawing;
using OpenTK.Mathematics;

namespace ForesTycoon;

partial class Terrain
{
    private Vector4 WaterLevels(Tile tile) => new(hydro.RestWaterLevel(tile.W), hydro.RestWaterLevel(tile.S),
        hydro.RestWaterLevel(tile.E), hydro.RestWaterLevel(tile.N));

    private Vector4 CornerWaves(Tile tile, float time) => new(SampleWaterNode(tile.W,time).Wave,
        SampleWaterNode(tile.S,time).Wave, SampleWaterNode(tile.E,time).Wave, SampleWaterNode(tile.N,time).Wave);

    private Vector3 AnimatedShorePoint(ShoreWaterMesh.Sample sample, Vector4 waves, float time, out float wave)
    {
        var p = sample.Position;
        float u = sample.UV.X, v = sample.UV.Y;
        float south = waves.X + u*(waves.Y-waves.X), north = waves.W + u*(waves.Z-waves.W);
        wave = south + v*(north-south);
        if (sample.Depth > 0) p.Z = ApplyClampedWave(p.X,p.Y,p.Z,sample.Depth,time,wave);
        return p;
    }

    private void DrawShoreWater(RenderContext context, bool grid)
    {
        float time = WaterAnimationTime(context);
        using var state = RenderDevice.CreateStateScope().AlphaBlend();
        DynamicPrimitiveBatch.Draw(PrimitiveTopology.Triangles, () =>
        {
            foreach (var chunk in visibleChunks)
                foreach (var (id,mesh) in reliefChunks[chunk].Water) DrawTile(mesh,CornerWaves(tiles[id],time));
        });

        void DrawTile(ShoreWaterMesh mesh, Vector4 waves)
        {
            Span<Vector3> top = stackalloc Vector3[mesh.Points.Length];
            Span<int> colors = stackalloc int[mesh.Points.Length];
            for (int i = 0; i < top.Length; i++)
            {
                var point = mesh.Points[i];
                top[i] = AnimatedShorePoint(point,waves,time,out float wave);
                float deep = Math.Clamp(point.Depth / .9f,0,1);
                var color = Mix(WaterShallow,WaterDeep,deep);
                int shift = (int)(20 * wave / WAVE_MAX);
                colors[i] = Color.FromArgb((int)(WaterShallow.A + deep*(WaterDeep.A-WaterShallow.A)),
                    Math.Clamp(color.R + shift,0,255), Math.Clamp(color.G + (int)(shift*1.4f),0,255),
                    Math.Clamp(color.B + (int)(shift*.6f),0,255)).ToArgb();
            }
            foreach (int i in mesh.Triangles)
            {
                DynamicPrimitiveBatch.Color4(Color.FromArgb(colors[i]));
                DynamicPrimitiveBatch.Vertex3(top[i]);
            }
        }

        if (!grid) return;
        state.DepthWrite(false);
        DynamicPrimitiveBatch.Draw(PrimitiveTopology.Lines, () =>
        {
            DynamicPrimitiveBatch.Color4(WaterGrid);
            foreach (var chunk in visibleChunks)
                foreach (var (id,mesh) in reliefChunks[chunk].Water)
                    DrawShoreEdges(tiles[id],mesh,time,false);
        }, WaterGridStroke);
    }

    private void DrawShoreWaterWalls(RenderContext context)
    {
        float time = WaterAnimationTime(context);
        using var state = RenderDevice.CreateStateScope().AlphaBlend();
        DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
        {
            foreach (var chunk in visibleChunks)
                foreach (var (id,mesh) in reliefChunks[chunk].Water)
                    if (data.IsBorderTile(tiles[id])) DrawShoreEdges(tiles[id],mesh,time,true);
        });
    }

    private void DrawShoreEdges(Tile tile, ShoreWaterMesh mesh, float time, bool walls)
    {
        var waves = CornerWaves(tile,time);
        foreach (var edge in mesh.Edges)
        {
            bool rim = edge.Side switch {
                0 => tile.W.V == 0, 1 => tile.E.U == nodeCols-1, 2 => tile.E.V == nodeRows-1, _ => tile.W.U == 0 };
            if (walls ? !rim : (!rim && edge.Side is 1 or 2)) continue;
            var a = mesh.Points[edge.A]; var b = mesh.Points[edge.B];
            var topA = AnimatedShorePoint(a,waves,time,out _); var topB = AnimatedShorePoint(b,waves,time,out _);
            if (!walls) { WaterEdge(topA,topB); continue; }
            var bedA = a.Position - Vector3.UnitZ*a.Depth; var bedB = b.Position - Vector3.UnitZ*b.Depth;
            if (edge.Side >= 2) WaterWall(topB,topA,bedB,bedA);
            else WaterWall(topA,topB,bedA,bedB);
        }
    }
}
