using System;
using System.Collections.Generic;
using System.Drawing;
using System.Numerics;
using ImGuiNET;
using V3 = OpenTK.Mathematics.Vector3;

namespace ForesTycoon;

internal sealed class TerrainStudyView
{
    private const int SampleSize = 5;
    private static readonly int[,] Levels = {
        { 2, 2, 3, 3, 2, 2 }, { 2, 3, 4, 4, 3, 2 }, { 3, 4, 5, 5, 4, 3 },
        { 3, 4, 5, 4, 3, 2 }, { 2, 3, 4, 3, 2, 2 }, { 2, 2, 3, 2, 2, 2 }
    };
    private TerrainMap sample;
    private TerrainMap cachedMap;
    private (int U, int V, ulong Revision, ulong Navigation) cachedRegion;
    private TerrainStudyMesh classic, refined;
    private int source, direction = 1, roundingPercent = 100;
    private bool wire;
    private int nodeId;
    private (TerrainMap Map, int Node, int Direction, ulong Revision, ulong Tick) planKey;
    private Dictionary<int, int> plan;
    private (Node Node, int From, int To)? queued;
    private string result = "";
    private float meshTolerance;
    private int estateTile = -1, selected;
    private Vector2 lower, upper;
    private float floor;
    private bool railStudy;
    private int railStart = -1, railEnd = -1;
    private float railOffset;
    private (TerrainStudyMesh Classic, TerrainStudyMesh Refined, int Start, int End, float Offset) railKey;
    private RailAlignmentStudy classicRail, curvedRail;
    internal bool HasRailProfile => railStudy && railStart >= 0 && railEnd >= 0 && curvedRail != null;

    internal void Draw(GameWorld world = null)
    {
        ImGui.SetNextItemWidth(180);
        if (ImGui.Combo("Terep", ref source, world == null ? "Sík próbaterep\0Mintadomb\0" :
            "Sík próbaterep\0Mintadomb\0Aktív birtok\0")) sample = null;
        bool live = source == 2 && world != null;
        if (!live)
        {
            ImGui.SameLine();
            if (ImGui.Button("Minta visszaállítása")) sample = null;
        }
        else if (queued == null && world.HoveredTileId >= 0 && !ImGui.GetIO().WantCaptureMouse) estateTile = world.HoveredTileId;
        var map = live ? world.Map : (sample ??= new(TerrainSettings.Default.WithNodeSize(SampleSize + 1, 42),
            (u,v) => source == 0 ? 2 : Levels[u,v]));
        int rows = map.Settings.TileRows, size = Math.Min(SampleSize, Math.Min(rows, map.Settings.TileColumns));
        int center = map == sample || (uint)estateTile >= map.Settings.TileColumns * rows
            ? map.GetTile(map.Settings.TileColumns / 2, rows / 2).Id : estateTile;
        int startU = Math.Clamp(center / rows - size / 2, 0, map.Settings.TileColumns - size);
        int startV = Math.Clamp(center % rows - size / 2, 0, rows - size);
        if (cachedMap != map || (startU, startV) != (cachedRegion.U, cachedRegion.V))
        {
            nodeId = map.GetNode(center / rows, center % rows).Id;
            selected = center;
            railStart = railEnd = -1;
            result = "";
            queued = null;
        }
        if (queued is { } pending && !world.HasQueuedOrRunningCommands)
        {
            result = pending.Node.W == pending.To ? $"A birtokon a pont magassága {pending.From} → {pending.To}."
                : "A birtok elutasította a terepmódosítást.";
            queued = null;
        }
        if (ImGui.RadioButton("Emelés", direction == 1)) direction = 1;
        ImGui.SameLine();
        if (ImGui.RadioButton("Süllyesztés", direction == -1)) direction = -1;
        ImGui.SameLine();
        RefreshPlan();
        ImGui.BeginDisabled(plan.Count == 0 || queued != null || railStudy);
        bool apply = ImGui.Button(live ? "Alkalmazás a birtokon" : "Alkalmazás a mintán");
        ImGui.EndDisabled();
        if (apply)
        {
            var n = map.Nodes[nodeId];
            int old = n.W;
            if (live)
            {
                queued = (n, old, old + direction);
                world.QueueElevationEdit(n.Id, direction, 0, 1);
                result = "A birtok feldolgozza a terepmódosítást.";
            }
            else
            {
                int[] cells = map.EditElevationAtNode(n.Id, direction, 0, 1);
                result = cells.Length == 0 ? "A művelet nem hajtható végre." :
                    $"Utolsó lépés: {old} → {n.W} szint · {plan.Count} mozgatott pont · {cells.Length} érintett csempe.";
                RefreshPlan();
            }
        }
        bool changed = cachedMap != map || cachedRegion != (startU, startV, map.SurfaceVersion, map.NavigationVersion);
        if (changed)
        {
            cachedMap = map;
            cachedRegion = (startU, startV, map.SurfaceVersion, map.NavigationVersion);
            classic = TerrainStudyMesh.Refresh(map, startU, startV, size, 0, 0, classic);
            Fit();
        }
        ImGui.SetNextItemWidth(Math.Min(170, ImGui.GetContentRegionAvail().X * .3f));
        changed |= ImGui.SliderInt("Íveltség", ref roundingPercent, 0, 100, "%d%%");
        ImGui.SameLine();
        ImGui.Checkbox("Háromszögháló", ref wire);
        ImGui.SameLine();
        ImGui.Checkbox("Vasúti hossz-szelvény", ref railStudy);
        ImGui.TextWrapped(railStudy ? "Kattints a kezdő-, majd a végcsempére. A következő kattintás új nyomvonalat kezd." :
            "Kattints egy rácspontra bármelyik nézetben. A körök a következő lépés magasságát jelzik.");

        float gutter = ImGui.GetStyle().ItemSpacing.X;
        float panel = (ImGui.GetContentRegionAvail().X - gutter) * .5f;
        Vector2 area = new(panel, panel * .66f);
        Vector2 left = ImGui.GetCursorScreenPos(), right = left + new Vector2(panel + gutter, 0);
        float scale = Math.Max(.01f, Transform(left, area).Scale);
        // Quantize the pixel tolerance so an incremental resize does not continuously remesh.
        float tolerance = Math.Max(map.Settings.HeightScale * .035f, MathF.Pow(2, MathF.Floor(MathF.Log2(1f / (.816497f * scale)))));
        if (changed || tolerance != meshTolerance)
        {
            meshTolerance = tolerance;
            refined = TerrainStudyMesh.Refresh(map, startU, startV, size, roundingPercent / 100f, tolerance, refined);
        }
        ImGui.InvisibleButton("##relief-comparison", new Vector2(2 * panel + gutter, area.Y));
        Node hover = null;
        if (ImGui.IsItemHovered())
        {
            var mouse = ImGui.GetMousePos();
            bool onRight = mouse.X >= right.X;
            int hit = Pick(onRight ? refined : classic, onRight ? right : left, area, mouse);
            if (hit >= 0) selected = hit;
            hover = PickNode(onRight ? right : left, area, mouse, size, hit);
            if (railStudy && hit >= 0 && ImGui.IsItemClicked()) {
                if (railStart < 0 || railEnd >= 0) { railStart = hit; railEnd = -1; }
                else if (railStart != hit) railEnd = hit;
            }
            else if (!railStudy && hover != null && ImGui.IsItemClicked() && queued == null) { nodeId = hover.Id; RefreshPlan(); }
        }
        var draw = ImGui.GetWindowDrawList();
        DrawPanel(draw, classic, left, area, size, $"Klasszikus · {classic.TriangleCount} háromszög", hover);
        DrawPanel(draw, refined, right, area, size, $"Íves · {refined.TriangleCount} háromszög", hover);
        if (railStudy) {
            if (railStart < 0 || railEnd < 0) {
                ImGui.TextDisabled(railStart < 0 ? "Kezdőcsempe kiválasztása" : "Végcsempe kiválasztása");
                return;
            }
            ImGui.SliderFloat("Pályaszint eltolása", ref railOffset, -5, 5, "%.1f m");
            var key = (classic, refined, railStart, railEnd, railOffset);
            if (railKey != key) {
                classicRail = new(map,classic,map.Tiles[railStart],map.Tiles[railEnd],railOffset);
                curvedRail = new(map,refined,map.Tiles[railStart],map.Tiles[railEnd],railOffset);
                railKey = key;
            }
            DrawAlignment(classicRail, left);
            DrawAlignment(curvedRail, right);
            ImGui.TextUnformatted($"Hosszesés {curvedRail.GradePermille:+0.0;-0.0;0} ‰ · Mérés a tengelyben és a két padkaszélen");
            ImGui.TextWrapped($"Klasszikus · bevágás {classicRail.MaxCut:0.00} m · töltés {classicRail.MaxFill:0.00} m");
            ImGui.TextWrapped($"Íves · bevágás {curvedRail.MaxCut:0.00} m · töltés {curvedRail.MaxFill:0.00} m");
            DrawProfile(curvedRail);
            if (curvedRail.CrossesInfrastructure) ImGui.TextWrapped("A nyomvonal meglévő közlekedési felületet vagy épületet érint.");
            if (curvedRail.CrossesWater) ImGui.TextWrapped("A nyomvonal vizet érint.");
            return;
        }

        void DrawAlignment(RailAlignmentStudy alignment, Vector2 pos) {
            var (origin, factor) = Transform(pos, area);
            Vector2 Screen(V3 p) => origin + Iso(p)*factor;
            draw.PushClipRect(pos, pos+area, true);
            var half = new V3(alignment.HalfBed.X,alignment.HalfBed.Y,0);
            var stations = alignment.Stations;
            for (int i = 1; i < stations.Count; i++) {
                var a = stations[i-1]; var b = stations[i];
                var edgeA = a.Grade-half; var edgeB = b.Grade-half;
                draw.AddQuadFilled(Screen(edgeA), Screen(edgeB), Screen(new(edgeB.X,edgeB.Y,b.LeftGround)),
                    Screen(new(edgeA.X,edgeA.Y,a.LeftGround)), b.LeftGround > b.Grade.Z ? 0x997d8fc6u : 0x9994bc81u);
            }
            var begin = stations[0].Grade; var end = stations[^1].Grade;
            draw.AddQuadFilled(Screen(begin-half),Screen(end-half),Screen(end+half),Screen(begin+half),0xb3505148);
            var gauge = half * .36f;
            draw.AddLine(Screen(begin-gauge),Screen(end-gauge),0xffc7d7e4,1.5f);
            draw.AddLine(Screen(begin+gauge),Screen(end+gauge),0xffc7d7e4,1.5f);
            draw.PopClipRect();
        }

        void DrawProfile(RailAlignmentStudy alignment) {
            var origin = ImGui.GetCursorScreenPos();
            var extent = new Vector2(ImGui.GetContentRegionAvail().X, 75);
            ImGui.Dummy(extent);
            var stations = alignment.Stations;
            var begin = stations[0].Grade;
            float length = (stations[^1].Grade.Xy-begin.Xy).Length, lo = begin.Z, hi = lo;
            foreach (var s in stations) {
                lo = Math.Min(lo,Math.Min(s.Grade.Z,s.Ground));
                hi = Math.Max(hi,Math.Max(s.Grade.Z,s.Ground));
            }
            float range = Math.Max(.05f,hi-lo);
            Vector2 At(V3 s, float z) => origin + new Vector2(6 + (extent.X-12)*(s.Xy-begin.Xy).Length/length,
                6 + (extent.Y-12)*(1-(z-lo)/range));
            draw.AddRectFilled(origin,origin+extent,0xff29332a,4);
            for (int i = 1; i < stations.Count; i++) {
                var a = stations[i-1]; var b = stations[i];
                draw.AddLine(At(a.Grade,a.Ground),At(b.Grade,b.Ground),0xff82b595,2);
            }
            draw.AddLine(At(begin,begin.Z),At(stations[^1].Grade,stations[^1].Grade.Z),0xff96cbe8,2);
            ImGui.TextDisabled("Íves terep a tengelyben (zöld) · Tervezett pályaszint (arany)");
        }
        if (wire)
        {
            int k = (selected / rows - startU) * size + selected % rows - startV;
            ImGui.TextWrapped($"Kiemelt csempe: 2 → {refined.Tiles[k].Faces.Length} háromszög.");
        }
        var node = map.Nodes[nodeId];
        string step = plan.Count == 0 ? (node.W + direction < 0 || node.W + direction > map.Settings.MaxHeight ?
            "Magassági határ." : "Foglalt vagy védett terep.") :
            $"{node.W} → {node.W + direction} szint · {plan.Count - 1} követő sarokpont";
        ImGui.TextWrapped($"Kijelölt pont ({node.U}, {node.V}) · {step}");
        if (result.Length > 0) ImGui.TextWrapped(result);

        void RefreshPlan()
        {
            var key = (map, nodeId, direction, map.SurfaceVersion, live ? world.SimulationTick / 8 : 0UL);
            if (planKey == key) return;
            planKey = key;
            map.TryPreviewElevationStep(nodeId, direction, out plan);
        }
    }

    private Node PickNode(Vector2 pos, Vector2 size, Vector2 mouse, int count, int hit)
    {
        var (origin, scale) = Transform(pos, size);
        Node nearest = null;
        float best = MathF.Pow(Math.Max(7, ImGui.GetTextLineHeight() * .65f), 2);
        for (int u = count; u >= 0; u--)
        for (int v = count; v >= 0; v--)
        {
            var n = cachedMap.GetNode(cachedRegion.U + u, cachedRegion.V + v);
            if (hit >= 0)
            {
                var cell = cachedMap.Tiles[hit];
                if (n != cell.W && n != cell.N && n != cell.S && n != cell.E) continue;
            }
            float d = Vector2.DistanceSquared(mouse, origin + Iso(new(n.xPos, n.yPos, n.zPos)) * scale);
            if (d < best) { best = d; nearest = n; }
        }
        return nearest;
    }

    private static Vector2 Iso(V3 p) => new((p.X - p.Y) * .707107f, (p.X + p.Y) * .408248f - p.Z * .816497f);

    private void Fit()
    {
        lower = new(float.MaxValue);
        upper = new(float.MinValue);
        floor = float.MaxValue;
        foreach (var tile in classic.Tiles)
        foreach (var p in tile.Points) floor = Math.Min(floor, p.Z);
        floor -= cachedMap.Settings.HeightScale;
        foreach (var tile in classic.Tiles)
        foreach (var p in tile.Points)
        {
            lower = Vector2.Min(lower, Iso(p));
            upper = Vector2.Max(upper, Vector2.Max(Iso(p), Iso(new(p.X, p.Y, floor))));
        }
    }

    private (Vector2 Origin, float Scale) Transform(Vector2 pos, Vector2 size)
    {
        float header = ImGui.GetTextLineHeightWithSpacing() + 10;
        Vector2 extent = upper - lower;
        float scale = Math.Min((size.X - 16) / extent.X, (size.Y - header - 12) / extent.Y);
        return (pos + (size + new Vector2(0, header) - extent * scale) * .5f - lower * scale, scale);
    }

    private int Pick(TerrainStudyMesh mesh, Vector2 pos, Vector2 size, Vector2 mouse)
    {
        var (origin, scale) = Transform(pos, size);
        Vector2 m = (mouse - origin) / scale;
        for (int k = mesh.Tiles.Count - 1; k >= 0; k--)
        {
            var patch = mesh.Tiles[k];
            foreach (var f in patch.Faces)
            {
                var p = patch.Points;
                var a = Iso(p[f.A]); var b = Iso(p[f.B]); var c = Iso(p[f.C]);
                if (Side(a, b) >= 0 && Side(b, c) >= 0 && Side(c, a) >= 0) return patch.TileId;
            }
        }
        return -1;
        float Side(Vector2 a, Vector2 b) => (b.X - a.X) * (m.Y - a.Y) - (b.Y - a.Y) * (m.X - a.X);
    }

    private void DrawPanel(ImDrawListPtr draw, TerrainStudyMesh mesh, Vector2 pos, Vector2 size, int tileCount, string title, Node hover)
    {
        draw.AddRectFilled(pos, pos + size, 0xff252d25, 5);
        draw.AddText(pos + new Vector2(9, 6), GameIcons.Color(HudTheme.Parchment), title);
        var (origin, scale) = Transform(pos, size);
        Vector2 Screen(V3 p) => origin + Iso(p) * scale;
        var flags = draw.Flags;
        draw.Flags &= ~ImDrawListFlags.AntiAliasedFill; // Adjacent solid facets must share an exact raster edge.
        for (int k = 0; k < mesh.Tiles.Count; k++)
        {
            var patch = mesh.Tiles[k];
            var p = patch.Points;
            bool frontU = k / tileCount == tileCount - 1, frontV = k % tileCount == tileCount - 1;
            if (frontU) DrawWall(patch.Edges[1], 0xff486780);
            if (frontV) DrawWall(patch.Edges[2], 0xff385366);
            void DrawWall(int[] edge, uint color)
            {
                for (int i = 1; i < edge.Length; i++) Wall(p[edge[i-1]], p[edge[i]], color);
            }
            bool active = patch.TileId == selected;
            var cell = cachedMap.Tiles[patch.TileId];
            bool affected = plan.ContainsKey(cell.W.Id) || plan.ContainsKey(cell.S.Id) || plan.ContainsKey(cell.E.Id) || plan.ContainsKey(cell.N.Id);
            var grass = active ? Color.FromArgb(208, 176, 93) : affected ? Color.FromArgb(182, 180, 110) : Color.FromArgb(137, 169, 89);
            var uv = ImGui.GetFontTexUvWhitePixel();
            draw.PrimReserve(3 * patch.Faces.Length, 3 * patch.Faces.Length);
            for (int t = 0; t < patch.Faces.Length; t++)
            {
                var f = patch.Faces[t];
                Vertex(f.A, patch.Light[3 * t]); Vertex(f.B, patch.Light[3 * t + 1]); Vertex(f.C, patch.Light[3 * t + 2]);
            }
            void Vertex(int i, float light) => draw.PrimVtx(Screen(p[i]), uv, 0xff000000u |
                (uint)((int)(grass.R * light) | (int)(grass.G * light) << 8 | (int)(grass.B * light) << 16));
            if (wire)
                foreach (var f in patch.Faces)
                    draw.AddTriangle(Screen(p[f.A]), Screen(p[f.B]), Screen(p[f.C]), 0xff746c44, .7f);
            for (int side = 0; side < 4; side++)
            {
                if (!active && ((side == 1 && !frontU) || (side == 2 && !frontV))) continue;
                var edge = patch.Edges[side];
                for (int i = 1; i < edge.Length; i++)
                    draw.AddLine(Screen(p[edge[i-1]]), Screen(p[edge[i]]), active ? 0xff8fc5e9 : 0xaa283b2d, 1);
            }
        }
        draw.Flags = flags;
        if (railStudy) return;
        draw.PushClipRect(pos + new Vector2(0, ImGui.GetTextLineHeightWithSpacing()), pos + size, true);
        for (int u = 0; u <= tileCount; u++)
        for (int v = 0; v <= tileCount; v++)
        {
            var n = cachedMap.GetNode(cachedRegion.U + u, cachedRegion.V + v);
            var at = Screen(new(n.xPos, n.yPos, n.zPos));
            bool pinned = n.Id == nodeId;
            uint ink = pinned ? 0xff75caff : 0xffc7edd7;
            if (plan.TryGetValue(n.Id, out int level))
            {
                var to = Screen(new(n.xPos, n.yPos, level * cachedMap.Settings.HeightScale));
                draw.AddLine(at, to, 0xff233426, 3.2f);
                draw.AddLine(at, to, ink, 1.6f);
                draw.AddCircle(to, pinned ? 5 : 3.7f, 0xff233426, 16, 3);
                draw.AddCircle(to, pinned ? 5 : 3.7f, ink, 16, 1.5f);
            }
            draw.AddCircleFilled(at, pinned ? 4.2f : 2.2f, 0xff31422d, 12);
            draw.AddCircleFilled(at, pinned ? 3f : 1.2f, pinned ? ink : 0xffadbc9c, 12);
            if (n == hover) draw.AddCircle(at, 6, 0xfff0f3ec, 16, 1.5f);
        }
        draw.PopClipRect();
        void Wall(V3 a, V3 b, uint color) => draw.AddQuadFilled(Screen(a), Screen(b),
            Screen(new(b.X, b.Y, floor)), Screen(new(a.X, a.Y, floor)), color);
    }
}
