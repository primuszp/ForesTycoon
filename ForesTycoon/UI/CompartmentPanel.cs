using System;
using System.Drawing;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;
using Vec4 = System.Numerics.Vector4;

namespace ForesTycoon;

internal sealed class CompartmentPanel
{
    internal readonly CompartmentSelection Selection = new();
    private int intensity = 30;
    private bool continuous, conversion;
    private ForestCompartment editing;
    private StandTreatment loadedPlan;
    private ForestSpecies species = ForestSpecies.Oak;
    private ForestCompartment sampled;
    private ulong revision;
    private long sampleTime;
    private readonly int[] phases = new int[6];
    private int browsedTrees;
    private double browsedMetres;
    private ForestCompartment measured;
    private ulong surfaceVersion;
    private double perimeter;
    private ForestCompartment mapParcel;
    private float mapZoom = 1;
    private Vec2 mapOffset;
    // Ten hues that stay apart on grass, soil and canopy: no greens, mid saturation, and successive numbers
    // (neighbours, as compartments are usually recorded side by side) jump across the wheel.
    private static readonly Color[] colours = {
        Color.FromArgb(232, 112, 84),  Color.FromArgb(84, 172, 232),  Color.FromArgb(242, 190, 70),
        Color.FromArgb(172, 132, 226), Color.FromArgb(70, 200, 188),  Color.FromArgb(232, 112, 170),
        Color.FromArgb(112, 136, 236), Color.FromArgb(236, 216, 150), Color.FromArgb(244, 146, 56),
        Color.FromArgb(206, 176, 244)
    };
    internal static Color Colour(int number) => colours[(number - 1) % colours.Length];

    internal readonly record struct Stats(double Hectares, int Trees, double Volume, double Age, ForestSpecies Main);

    /// <summary>Stand totals of one compartment from the presented trees: the figures a forest register keeps per parcel.</summary>
    internal static Stats Measure(GameWorld world, int[] tiles)
    {
        double year = world.Forest.ForestYear, volume = 0, age = 0;
        int trees = 0;
        var counts = new int[256];
        foreach (int tile in tiles) {
            if (!world.Forest.TryGetPresentedPatch(tile, out var patch)) continue;
            for (int i = 0; i < patch.Count; i++) {
                var tree = patch.Trees[i];
                trees++; age += tree.Age(year);
                volume += ForesTycoon.Ecology.ForestTree.Volume(tree.At(year));
                counts[(byte)tree.Species]++;
            }
        }
        int main = 0;
        for (int i = 1; i < counts.Length; i++) if (counts[i] > counts[main]) main = i;
        return new(tiles.Length * world.TileArea / 10000, trees, volume, trees == 0 ? 0 : age / trees,
            trees == 0 ? ForestSpecies.None : (ForestSpecies)main);
    }

    internal void MapOverlay(GameWorld world, Vec2 origin, float cell, int rows, int hovered, bool tracing)
    {
        var draw = ImGui.GetWindowDrawList();
        Vec2 At(int id) => origin + new Vec2(id / rows + .5f, id % rows + .5f) * cell;
        void Lines(ForestBoundary.Span[] outline, uint tint, float width)
        {
            foreach (var line in outline) {
                Vec2 tile = origin + new Vec2(line.Tile / rows, line.Tile % rows) * cell;
                draw.AddLine(tile + new Vec2(line.U0, line.V0) * cell, tile + new Vec2(line.U1, line.V1) * cell, tint, width);
            }
        }
        foreach (var parcel in world.Logistics.Compartments) {
            var c = parcel == Selection.Parcel ? SelectionStyle.Amber : Colour(parcel.Number);
            uint tint = ImGui.ColorConvertFloat4ToU32(new Vec4(c.R / 255f, c.G / 255f, c.B / 255f, 1));
            Lines(parcel == Selection.Parcel ? Selection.Outline : parcel.Outline, tint, parcel == Selection.Parcel ? 3 : 1);
        }
        if (!Selection.Drawing) return;
        var corners = Selection.Corners;
        if (hovered >= 0 && tracing) Selection.TracePoint(world, hovered, ImGui.IsMouseClicked(ImGuiMouseButton.Left));
        if (ImGui.IsMouseReleased(ImGuiMouseButton.Left)) Selection.ReleaseStroke(world);
        Lines(Selection.DraftOutline, 0xff80e4ff, 2);
        for (int i = 0; i < corners.Count; i++) {
            draw.AddCircleFilled(At(corners[i]), 3, 0xff80e4ff);
            if (!Selection.BoundaryClosed && i > 0) draw.AddLine(At(corners[i - 1]), At(corners[i]), 0xff80e4ff, 2);
        }
        if (!Selection.BoundaryClosed && hovered >= 0 && corners.Count != 0) draw.AddLine(At(corners[^1]), At(hovered), 0xff80e4ff);
    }

    /// <summary>Why a compartment order cannot be given now, or null. The card on the terrain and this panel both ask here,
    /// with the same access, seasons and rest the command itself checks.</summary>
    internal static string Blocked(GameWorld world, ForestCompartment parcel, CompartmentWork work)
    {
        var l = world.Logistics;
        var access = l.AccessOf(parcel);
        if (!access.Connected) return ForestryLogistics.AccessText(access, l);
        var plan = l.TreatmentAt(parcel.Tiles[0]);
        var seasons = ForestYearSurvey.Seasons(world);
        return work switch {
            CompartmentWork.Plant => WorkSeasons.Closed(seasons.Plant),
            CompartmentWork.Tend => WorkSeasons.Closed(seasons.Care),
            CompartmentWork.Thin or CompartmentWork.ApplyTreatment =>
                plan.ContinuousCover && world.Forest.ForestYear < l.NextSelection(parcel)
                    ? $"Visszatérés a {l.NextSelection(parcel):F1}. erdőévben" : WorkSeasons.Closed(seasons.Thin),
            CompartmentWork.Harvest => plan.ContinuousCover ? "Örökerdőben nincs tarvágás" : WorkSeasons.Closed(seasons.Fell),
            _ => null
        };
    }

    /// <summary>A small order button that is disabled, with its reason as the tooltip, while <see cref="Blocked"/> says no.</summary>
    private static bool OrderButton(string label, string blocked)
    {
        ImGui.BeginDisabled(blocked != null);
        bool clicked = ImGui.SmallButton(label);
        ImGui.EndDisabled();
        if (blocked != null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(blocked);
        return clicked;
    }

    internal void Draw(GameWorld world, int selected, Action<int> select, Action<int[]> define = null, Action<int> reviewHarvest = null)
    {
        Selection.Select(world, selected);
        bool drawing = Selection.Drawing;
        var parcel = world.Logistics.CompartmentAt(selected);
        var plan = world.Logistics.TreatmentAt(selected);
        if (editing != parcel || loadedPlan != plan) {
            editing = parcel;
            loadedPlan = plan;
            intensity = plan.Percent;
            continuous = plan.ContinuousCover;
            conversion = plan.Conversion;
        }
        DrawFollowedTree(world);
        float mapTop = ImGui.GetCursorPosY();
        if (selected >= 0 && !drawing) {
            var cell = world.Forest.Habitat.GetForestTileGeometry(selected);
            if (Selection.Preview is {} preview) {
                ImGui.SeparatorText("Törzstérkép · teljes részlet");
                DrawParcelStemMap(world, preview, ImGui.GetIO().DisplaySize.Y * .28f);
                if (ImGui.SmallButton("Előnézet bezárása")) Selection.ClearPreview();
            } else if (Selection.Computing) {
                ImGui.TextUnformatted("A részlet fáinak felmérése…");
            } else if (world.Forest.TryGetPresentedPatch(selected, out var live) && live.Count > 0) {
                ImGui.SeparatorText("Állománytérkép");
                DrawStemMap(world, cell, live.Trees.AsSpan(0, live.Count), world.Forest.ForestYear);
            }
        }
        ImGui.SeparatorText("Erdőrészlet");
        if (!drawing) {
            if (ImGui.SmallButton("Új részlethatár")) Selection.BeginBoundary();
            if (parcel != null && ImGui.SmallButton("Határ javítása")) Selection.EditBoundary(world);
        } else {
            DrawBoundaryTools(world, Selection, select, define);
        }
        if (parcel == null || drawing) return;
        double hectares = parcel.Tiles.Length * world.TileArea / 10000;
        if (sampled != parcel || revision != world.ForestRevision && Environment.TickCount64 - sampleTime >= 500 ||
            Environment.TickCount64 - sampleTime >= 2000) {
            sampled = parcel; revision = world.ForestRevision; sampleTime = Environment.TickCount64;
            Array.Clear(phases);
            browsedTrees = 0; browsedMetres = 0;
            foreach (int tile in parcel.Tiles) {
                if (!world.Forest.TryGetPresentedPatch(tile, out var patch)) continue;
                for (int i = 0; i < patch.Count; i++) {
                    var tree = patch.Trees[i];
                    if (tree.BrowsedHeight > 0) { browsedTrees++; browsedMetres += tree.BrowsedHeight; }
                    phases[(int)TreeLifePhases.Of(tree.Species, tree.Age(world.Forest.ForestYear))]++;
                }
            }
        }
        int total = 0;
        foreach (int n in phases) total += n;
        ImGui.TextWrapped($"{world.Logistics.CompartmentName(parcel.Number)} · {hectares:F2} ha · {total} élő egyed · {total / hectares:F0} db/ha");
        ImGui.TextWrapped($"Csemete {phases[0]} · suháng {phases[1]} · fiatal {phases[2]} · érett {phases[3]} · idős {phases[4]} · hanyatló {phases[5]}");
        ImGui.TextWrapped($"Vadkár · {browsedTrees} érintett élő fa · összesen {browsedMetres:F2} m lerágott vezérhajtás");
        ForestryOfficePanel.DrawAccess(world, parcel);
        var access = world.Logistics.AccessOf(parcel);
        bool unreachable = !access.Connected;
        StandStatisticsView.Draw(world, parcel, selected, unreachable);
        foreach (var site in world.Logistics.Sites)
            if (site.CompartmentNumber == parcel.Number)
                ImGui.TextUnformatted($"Kitermelési becslés {site.InitialVolume:F2} m³ · ténylegesen felvett {site.ExtractedVolume:F2} m³");
        if (measured != parcel || surfaceVersion != world.Map.SurfaceVersion) {
            measured = parcel;
            surfaceVersion = world.Map.SurfaceVersion;
            perimeter = world.Logistics.FenceLength(parcel);
        }
        if (world.Logistics.FencedCompartments.Contains(parcel.Number)) {
            double damage = world.Logistics.FenceDamage(parcel.Number);
            ImGui.TextUnformatted($"Vadkerítés állapota · {1 - damage:P1}");
            bool scheduled = world.Logistics.MaintainedFences.Contains(parcel.Number);
            if (ImGui.Checkbox("Negyedéves kerítéskarbantartás", ref scheduled))
                world.QueueCompartmentOrder(selected, CompartmentWork.SetFenceMaintenance, scheduled ? 1 : 0);
            ImGui.BeginDisabled(damage <= 0);
            if (ImGui.Button($"Vadkerítés javítása · {world.Logistics.FenceRepairPrice(parcel.Number, perimeter):F1} eFt###fence-repair"))
                world.QueueCompartmentOrder(selected, CompartmentWork.RepairFence);
            ImGui.EndDisabled();
        } else {
            double metres = perimeter;
            double price = metres * world.Logistics.Gameplay.Evaluate("forest.fenceUnitCost");
            ImGui.BeginDisabled(unreachable);
            if (ImGui.Button($"Vadkerítés építése · {metres:F1} m · {price:F1} eFt"))
                world.QueueCompartmentOrder(selected, CompartmentWork.BuildFence);
            ImGui.EndDisabled();
        }
        if (ImGui.BeginCombo("Telepítendő faj", ForestSpeciesTraits.For(species).Name)) {
            foreach (var s in ForestSpeciesTraits.Playable)
                if (ImGui.Selectable(ForestSpeciesTraits.For(s).Name, s == species)) species = s;
            ImGui.EndCombo();
        }
        ImGui.TextWrapped($"Telepítés {world.Tuning[Tune.PlantingCostPerHa]:N0} eFt/ha · ápolás {world.Tuning[Tune.TendingCostPerHa]:N0} eFt/ha");
        if (OrderButton("Telepítés", Blocked(world, parcel, CompartmentWork.Plant))) world.QueueCompartmentOrder(selected, CompartmentWork.Plant, (int)species);
        ImGui.SameLine();
        if (OrderButton("Ápolás", Blocked(world, parcel, CompartmentWork.Tend))) world.QueueCompartmentOrder(selected, CompartmentWork.Tend);
        ImGui.SeparatorText("Üzemmód és alapértelmezett gyérítés");
        if (ImGui.RadioButton("Vágásos", !continuous)) { continuous = false; conversion = false; }
        ImGui.SameLine();
        if (ImGui.RadioButton("Átmeneti", conversion)) { continuous = true; conversion = true; }
        ImGui.SameLine();
        if (ImGui.RadioButton("Örökerdő", continuous && !conversion)) { continuous = true; conversion = false; }
        ImGui.SliderInt("Tervezett körlapkivétel", ref intensity, 1, 99, "%d%%");
        if (conversion) ImGui.TextWrapped("Átalakítás · a kisebb vágható törzsek kivétele a vastagabb fák koronájának ad helyet.");
        else if (continuous)
            ImGui.TextWrapped($"Szálankénti kivétel · projektkorlát {world.Logistics.Gameplay.Evaluate("forest.selectionLimit"):0.#}%%. A jelölés a vastagabb vágható fákkal kezdődik.");
        bool modified = conversion != plan.Conversion || continuous != plan.ContinuousCover || intensity != plan.Percent;
        if (modified) {
            Selection.ClearPreview();
            if (ImGui.SmallButton("Üzemmód mentése"))
                world.QueueCompartmentOrder(selected, conversion ? CompartmentWork.PlanConversion : continuous ? CompartmentWork.PlanContinuousCover : CompartmentWork.PlanRotation, intensity);
        }
        string thinning = Blocked(world, parcel, CompartmentWork.ApplyTreatment);
        ImGui.BeginDisabled(modified || unreachable);
        ImGui.BeginDisabled(Selection.Computing);
        if (ImGui.SmallButton("Gyérítési előnézet · teljes részlet")) {
            Selection.RequestPreview(world, selected, plan.Percent);
            ImGui.SetScrollFromPosY(mapTop, 0);
        }
        ImGui.EndDisabled();
        ImGui.BeginDisabled(Selection.Computing || Selection.PlanningPreview || Selection.Preview?.CanIssue == false);
        if (OrderButton(plan.Conversion ? "Átalakító beavatkozás kijelölése" : plan.ContinuousCover ? "Szálalás kijelölése" : "Gyérítés kijelölése", thinning)) {
            if (Selection.Preview is {} viewed) world.QueuePreviewedThinning(viewed);
            else world.QueueCompartmentOrder(selected, CompartmentWork.ApplyTreatment);
            Selection.ClearPreview();
        }
        ImGui.EndDisabled();
        if (!plan.ContinuousCover && OrderButton("Véghasználat kijelölése", Blocked(world, parcel, CompartmentWork.Harvest))) {
            if (reviewHarvest != null) reviewHarvest(selected);
            else world.QueueCompartmentOrder(selected, CompartmentWork.Harvest);
        }
        ImGui.EndDisabled();
        ImGui.TextWrapped(world.Logistics.Status);
    }

    internal static void ConfirmBoundary(GameWorld world, CompartmentSelection selection, Action<int> select, Action<int[]> define = null)
    {
        if (!selection.BoundaryClosed) { selection.CloseBoundary(world); return; }
        int tile = selection.FinishBoundary(world, define ?? world.QueueCompartment);
        if (tile >= 0) select(tile);
    }

    internal static void DrawBoundaryTools(GameWorld world, CompartmentSelection selection, Action<int> select, Action<int[]> define = null)
    {
        if (selection.BoundaryClosed && selection.Error != null)
            ImGui.TextWrapped("Javítandó határ. Húzd arrébb a sarokpontot, vagy vond vissza a módosítást.");
        else if (selection.BoundaryClosed)
            ImGui.TextWrapped($"Zárt terület · {selection.DraftTiles?.Count ?? 0} csempe. A sarokpontokat húzással javíthatod.");
        else ImGui.TextWrapped($"Rajzolj körbe, vagy kattints a sarkokra. Lezárás a kezdőponttal vagy Enterrel · {selection.Corners.Count} pont");
        ImGui.BeginDisabled(selection.DraftOutline.Length == 0);
        if (ImGui.SmallButton(selection.BoundaryClosed ? "Részlet mentése · Enter" : "Határ lezárása · Enter"))
            ConfirmBoundary(world, selection, select, define);
        ImGui.EndDisabled(); ImGui.SameLine();
        if (ImGui.SmallButton("Visszavonás · Backspace")) selection.UndoPoint(world);
        if (selection.BoundaryClosed && ImGui.SmallButton("Rajzolás folytatása")) selection.ReopenBoundary();
        ImGui.SameLine();
        if (ImGui.SmallButton("Mégse")) selection.EndBoundary();
        if (selection.Error != null) ImGui.TextWrapped(selection.Error);
    }

    internal static void StemMark(ImDrawListPtr draw, Vec2 centre, float radius)
    {
        var slash = new Vec2(.7071f, -.7071f) * (radius + 1);
        draw.AddCircle(centre, radius, 0xff293228, 16, 3.8f);
        draw.AddCircle(centre, radius, 0xff80d2ff, 16, 1.8f);
        draw.AddLine(centre - slash, centre + slash, 0xff80d2ff, 1.6f);
    }

    internal static void DrawTreeChoice(ImDrawListPtr draw, CompartmentThinningPreview preview, ulong id, Vec2 centre, float radius)
    {
        if (preview.Marks.Contains(id)) StemMark(draw, centre, radius);
        else if (preview.Choice(id) == StemChoice.Keep) {
            var half = new Vec2(radius * .82f);
            draw.AddRectFilled(centre-half, centre+half, 0xff293228);
            draw.AddRect(centre-half, centre+half, 0xffa3e8b2, 0, ImDrawFlags.None, 1.8f);
        } else {
            draw.AddCircleFilled(centre, 2.4f, 0xd5293228, 8);
            draw.AddCircleFilled(centre, 1.4f, 0xffc4d2bc, 8);
        }
    }

    internal static void StemHint(CompartmentThinningPreview preview, ulong id)
    {
        ImGui.BeginTooltip();
        string state = preview.Marks.Contains(id) ? "kivételre jelölve" :
            preview.Choice(id) == StemChoice.Keep ? "megtartásra jelölve" : "állva marad";
        ImGui.TextUnformatted($"Fa #{id} · {state}");
        ImGui.TextUnformatted(preview.Eligible.Contains(id) ? "Kattintás · jelölés váltása" : "Ez a fa jelenleg nem vágható.");
        if (preview.Choice(id) != StemChoice.Automatic) ImGui.TextUnformatted("Shift + kattintás · egyedi jelölés törlése");
        ImGui.EndTooltip();
    }

    internal static void DrawEditStatus(CompartmentSelection selection)
    {
        var preview = selection.Preview;
        if (preview.Problem != null) ImGui.TextWrapped(preview.Problem);
        if (preview.HasUnavailableCuts && ImGui.SmallButton("Már nem vágható jelölések elengedése")) selection.DropUnavailableCuts();
        ImGui.BeginDisabled(!preview.CanUndo);
        if (ImGui.SmallButton("Utolsó fajelölés visszavonása")) selection.UndoStem();
        ImGui.EndDisabled();
    }

    internal void DrawParcelStemMap(GameWorld world, CompartmentThinningPreview preview, float maximumExtent)
    {
        var parcel = preview.Parcel;
        int rows = world.Map.Settings.TileRows;
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = 0, y1 = 0;
        foreach (int tile in parcel.Tiles) {
            x0 = Math.Min(x0, tile / rows); y0 = Math.Min(y0, tile % rows);
            x1 = Math.Max(x1, tile / rows); y1 = Math.Max(y1, tile % rows);
        }
        var cell = world.Forest.Habitat.GetForestTileGeometry(parcel.Tiles[0]);
        var metres = new Vec2(cell.Width, cell.Height);
        var extent = new Vec2(x1-x0+1, y1-y0+1) * metres;
        float width = Math.Clamp(Math.Min(ImGui.GetContentRegionAvail().X, maximumExtent), 24, 360);
        float fit = (width-12) / Math.Max(extent.X, extent.Y);
        var size = extent * fit + new Vec2(12);
        var origin = ImGui.GetCursorScreenPos();
        if (mapParcel != parcel) { mapParcel = parcel; mapZoom = 1; mapOffset = default; }
        ImGui.InvisibleButton("##parcel-stems", size, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonMiddle);
        bool hover = ImGui.IsItemHovered();
        if (hover) ImGui.SetItemKeyOwner(ImGuiKey.MouseWheelY);
        var io = ImGui.GetIO();
        if (hover && io.MouseWheel != 0) {
            float previous = mapZoom;
            mapZoom = Math.Clamp(previous * MathF.Pow(1.35f, io.MouseWheel), 1, 64);
            var focus = io.MousePos - origin - new Vec2(6);
            mapOffset = focus - (focus-mapOffset) * (mapZoom/previous);
        }
        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Middle)) mapOffset += io.MouseDelta;
        mapOffset = Vec2.Clamp(mapOffset, extent * fit * (1-mapZoom), Vec2.Zero);
        float scale = fit * mapZoom;
        Vec2 At(int tile, float u, float v) => origin + new Vec2(6) + mapOffset +
            new Vec2(tile / rows - x0 + u, tile % rows - y0 + v) * metres * scale;
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(origin, origin + size, 0xff222a23);
        draw.PushClipRect(origin, origin + size, true);
        foreach (int tile in parcel.Tiles) draw.AddRectFilled(At(tile,0,0), At(tile,1,1), 0xff354034);
        ulong? nearest = null;
        int nearestTile = -1;
        float nearestDistance = 64;
        foreach (var stem in preview.Stems) {
            var p = At(stem.Tile, stem.U, stem.V);
            draw.AddCircleFilled(p, Math.Max(1f, stem.CrownRadius * scale), 0x685f995c, 12);
            float distance = Vec2.DistanceSquared(p, io.MousePos);
            if (hover && distance < nearestDistance) { nearest = stem.Id; nearestTile = stem.Tile; nearestDistance = distance; }
        }
        if (nearest is {} hit && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) Selection.ToggleStem(hit, io.KeyShift);
        if (nearest is {} followed && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) world.QueueFollowTree(nearestTile, followed);
        foreach (var edge in Selection.Outline)
            draw.AddLine(At(edge.Tile, edge.U0, edge.V0), At(edge.Tile, edge.U1, edge.V1), 0xff80d2ff, 1.6f);
        foreach (var stem in preview.Stems) DrawTreeChoice(draw, preview, stem.Id, At(stem.Tile,stem.U,stem.V), Math.Clamp(stem.Diameter*.5f*scale+2,3,9));
        draw.PopClipRect();
        if (nearest is {} picked) {
            string action = preview.Marks.Contains(picked) ? "kivétel" :
                preview.Choice(picked) == StemChoice.Keep ? "megtartásra jelölve" : preview.Eligible.Contains(picked) ? "állva marad" : "nem vágható";
            ImGui.TextUnformatted($"Fa #{picked} · {action}");
        } else ImGui.TextUnformatted($"#{parcel.Number} · {parcel.Tiles.Length} csempe · {preview.Marks.Count} jelölt fa");
        ImGui.TextUnformatted($"Tervezett körlapkivétel · {preview.Survey.MarkedPercent:F1}%");
        if (preview.OccupiedTiles > 0) ImGui.TextWrapped($"Már foglalt munkaterület · {preview.OccupiedTiles} csempe kimaradt.");
        ImGui.TextWrapped("Áthúzott kör · kivétel. Zöld négyzet · kézzel megtartott fa. Pont · állva marad.");
        ImGui.TextWrapped("Kattintás · jelölés váltása. Jobb kattintás · fa követése. Shift + kattintás · egyedi jelölés törlése. Görgő · nagyítás. Középső gomb · mozgatás.");
        DrawEditStatus(Selection);
    }

    internal readonly record struct FollowedStem(ForestTree Tree, double Year, string Outcome = null);

    internal static FollowedStem? FollowedTree(GameWorld world)
    {
        var calendar = world.Calendar;
        if (calendar.FollowedTree == 0 || !world.Forest.TryGetPresentedPatch(calendar.FollowedTile, out var patch)) return null;
        ulong id = (ulong)calendar.FollowedTree;
        for (int i = 0; i < patch.Count; i++)
            if (patch.Trees[i].Id == id) return new(patch.Trees[i], world.Forest.ForestYear);
        if (patch.Stumps != null) foreach (var stump in patch.Stumps)
            if (stump.Felled.Id == id) return new(stump.Felled, stump.FelledYear, "Kitermelve · tuskó");
        if (patch.DeadTrees != null) foreach (var dead in patch.DeadTrees)
            if (dead.Tree.Id == id) return new(dead.Tree, dead.DeathYear, dead.SnowBroken ? "Hótörés · fekvő holtfa" : dead.Windthrown ? "Széldöntés · fekvő holtfa" : dead.Burned ? "Leégett · álló holtfa" : "Elpusztult · holtfa");
        return null;
    }

    private static void DrawFollowedTree(GameWorld world)
    {
        if (world.Calendar.FollowedTree == 0) return;
        ImGui.SeparatorText($"Követett fa #{world.Calendar.FollowedTree}");
        if (FollowedTree(world) is {} follow) {
            var size = follow.Tree.At(follow.Year);
            if (follow.Outcome != null) ImGui.TextUnformatted(follow.Outcome);
            ImGui.TextWrapped($"{follow.Tree.Age(follow.Year):0.0} éves · {size.Height:0.0} m · Ø {size.Diameter * 100:0.0} cm");
            if (follow.Outcome == null) ImGui.TextUnformatted($"Vitalitás {follow.Tree.Health:P0}");
        } else ImGui.TextDisabled("A törzs maradványai már nem láthatók.");
        if (ImGui.SmallButton("Követés befejezése")) world.QueueFollowTree(-1, 0);
    }

    private static void DrawStemMap(GameWorld world, ForestTileGeometry cell, ReadOnlySpan<ForestTree> trees, double year)
    {
        var tileSize = new Vec2(cell.Width, cell.Height);
        Vec2 Position(in ForestTree tree) => new Vec2(tree.U, tree.V) * tileSize;
        var min = Vec2.Zero;
        var max = tileSize;
        foreach (ref readonly var tree in trees) {
            var centre = Position(tree);
            var radius = new Vec2(tree.At(year).CrownRadius);
            min = Vec2.Min(min, centre - radius);
            max = Vec2.Max(max, centre + radius);
        }
        float extent = Math.Clamp(ImGui.GetContentRegionAvail().X, 1, 220);
        float padding = Math.Min(5f, extent * .05f);
        var span = max - min;
        float scale = (extent - 2 * padding) / Math.Max(span.X, span.Y);
        var size = span * scale + new Vec2(2 * padding);
        var origin = ImGui.GetCursorScreenPos();
        var tileOrigin = origin + new Vec2(padding) - min * scale;
        ImGui.InvisibleButton("##follow-stem", size);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(origin, origin + size, 0xff222a23);
        draw.PushClipRect(origin, origin + size, true);
        draw.AddRectFilled(tileOrigin, tileOrigin + tileSize * scale, 0xff354034);
        Vec2 Centre(in ForestTree tree) => tileOrigin + Position(tree) * scale;
        float CrownRadius(in ForestTree tree) => Math.Max(3f, tree.At(year).CrownRadius * scale);
        foreach (ref readonly var tree in trees)
            draw.AddCircleFilled(Centre(tree), CrownRadius(tree), 0x685f995c);
        foreach (ref readonly var tree in trees)
            draw.AddCircle(Centre(tree), CrownRadius(tree), 0xff99b492);
        draw.AddRect(tileOrigin, tileOrigin + tileSize * scale, 0xc0cad0c2);
        ForestTree? nearest = null;
        float nearestDistance = 64;
        foreach (ref readonly var tree in trees) {
            var at = Centre(tree);
            if ((ulong)world.Calendar.FollowedTree == tree.Id)
                draw.AddCircle(at, 6, 0xff80d2ff, 16, 2);
            float distance = Vec2.DistanceSquared(at, ImGui.GetIO().MousePos);
            if (distance < nearestDistance) { nearest = tree; nearestDistance = distance; }
            float radius = Math.Max(1.35f, tree.At(year).Diameter * .5f * scale);
            draw.AddCircleFilled(at, radius + .8f, 0xff283120);
            draw.AddCircleFilled(at, radius, 0xff94c6e4);
        }
        draw.PopClipRect();
        draw.AddRect(origin, origin + size, 0xff798774);
        if (nearest is {} hit && ImGui.IsItemHovered()) {
            ImGui.SetTooltip($"Fa #{hit.Id} · kattints a követéshez");
            if (ImGui.IsItemClicked()) world.QueueFollowTree(hit.TileId, hit.Id);
        }
        ImGui.TextDisabled($"Csempe · {cell.Width:0.#} × {cell.Height:0.#} m · {trees.Length} fa");
        ImGui.TextWrapped("Zöld kör · koronavetület. Kattints egy törzsre az egyed követéséhez.");
    }
}
