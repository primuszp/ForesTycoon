using System;
using ForesTycoon.Rules;
using OpenTK.Mathematics;

namespace ForesTycoon.Rendering;

/// <summary>High seats, feeders and salt licks: one mesh for all, built again only when one is put up or taken down or the ground changes.</summary>
internal sealed class GameFixtureRenderer : IDisposable
{
    private readonly VertexBuffer mesh = new(PrimitiveTopology.Triangles);
    private (ForestryLogistics Of, int Version, ulong Ground) built;

    internal void Draw(Terrain terrain, ForestryLogistics logistics)
    {
        if (logistics == null || logistics.GameFixtures.Count == 0 && mesh.VertexCount == 0) return;
        var state = (logistics, logistics.GameFixtureVersion, terrain.Map.SurfaceVersion);
        if (built != state) {
            built = state;
            mesh.SetData(DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads, () => {
                foreach (var (tile, site) in logistics.GameFixtures) Put(terrain, tile, site);
            }), false);
        }
        if (mesh.VertexCount == 0) return;
        ForestMachineRenderer.SetKind(SurfaceKind.Structure);
        mesh.DrawArray();
    }

    /// <summary>The fixture as a click would put it up, and its tile: red where it does not fit.</summary>
    internal static void DrawPreview(Terrain terrain, ForestryLogistics logistics, GameFixtureSite site)
    {
        if (logistics == null || terrain.Map.HoveredTile is not { } tile) return;
        bool fits = logistics.GameFixtureProblem(tile.Id) == null;
        using (RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false).StrokeWidthPoints(DioramaScale.ToolOutlinePoints))
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.LineLoop, () => {
                DynamicPrimitiveBatch.Color4(SelectionStyle.Line(SelectionStyle.Plan(fits)));
                terrain.Map.GetSurfaceCorners(tile, out var w, out var s, out var e, out var n);
                foreach (var corner in new[] { w, s, e, n }) DynamicPrimitiveBatch.Vertex3(corner.X, corner.Y, corner.Z + .03f);
            });
        if (!fits) return;
        using var solid = RenderDevice.CreateStateScope().Enable(RenderCapability.DepthTest).DepthWrite(true).PolygonOffset(0, 0);
        DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => Put(terrain, tile.Id, site));
    }

    private static void Put(Terrain terrain, int tile, GameFixtureSite site)
    {
        const float metre = WorldScale.MetresToWorld;
        if (!terrain.Map.TryGetTileCenter(tile, out var at)) return;
        // It stands upright; on a slope its lowest foot touches the ground.
        float ground = at.Z;
        for (int i = 0; i < 4; i++) {
            float x = at.X + (i % 2 * 2 - 1) * metre, y = at.Y + (i / 2 * 2 - 1) * metre;
            if (terrain.TryGetVisualGround(x, y, out float z)) ground = i == 0 ? z : Math.Min(ground, z);
        }
        at.Z = ground;
        ModelParts.Put(Matrix4.CreateScale(metre) * Matrix4.CreateRotationZ((site.Front - 2) * MathF.PI / 2) * Matrix4.CreateTranslation(at), site.Kind.Model());
    }

    public void Dispose() => mesh.Dispose();
}
