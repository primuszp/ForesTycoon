using System;
using System.Diagnostics;
using ImGuiNET;
using NVec2 = System.Numerics.Vector2;
using NVec4 = System.Numerics.Vector4;

namespace ForesTycoon
{
    /// <summary>What the player asked for from the management panel; the viewport carries it out.</summary>
    internal readonly record struct ManagementRequest(ManagementRequestKind Kind, int TileId, ForestSpecies Species = ForestSpecies.None);
    internal enum ManagementRequestKind : byte { None, Focus, Plant, Harvest, ReviewHarvest, Thin, ShowCompartment, OpenTreatmentPlan }

    /// <summary>
    /// Management lenses (water, soil, health, stand, to-do) as a top-down tile raster with a
    /// diagnosis panel, after docs/management-view-design.md. Read-only: it never advances the
    /// simulation; actions are returned as requests and go through the normal world commands.
    /// </summary>
    internal sealed class ManagementView
    {
        internal enum Lens { Water, Soil, Health, Stand, Todo, Reach }

        private static readonly string[][] Layers =
        {
            new[] { "Elérhető gyökérzónavíz", "Aszálystressz", "Túlnedvesség", "Parti sáv" },
            new[] { "Talajtípus", "Termékenység", "Vízkapacitás" },
            new[] { "Vitalitás", "Limitáló tényező", "Elhalt fák aránya" },
            new[] { "Fafaj", "Érettség", "Fakészlet", "Sűrűség" },
            new[] { "Javasolt beavatkozás" },
            new[] { "Feltártság" }
        };
        private static readonly string[] LensNames = { "Víz", "Talaj", "Egészség", "Állomány", "Teendők", "Elérhetőség" };
        internal bool ShowTable;
        private static readonly GameIcon[] LensIcons = { GameIcon.Rain, GameIcon.Environment, GameIcon.Lightning, GameIcon.Forestry, GameIcon.Calendar, GameIcon.Road };
        // Colour-blind safe ramps: purple–cream–green for vitality, brown–sand–blue for water.
        private static readonly NVec4[] WaterRamp = { new(.59f, .35f, .18f, 1), new(.88f, .80f, .59f, 1), new(.24f, .55f, .84f, 1), new(.10f, .27f, .63f, 1) };
        private static readonly NVec4[] VitalityRamp = { new(.55f, .16f, .62f, 1), new(.96f, .91f, .74f, 1), new(.13f, .48f, .27f, 1) };
        private static readonly NVec4[] SequentialRamp = { new(.93f, .93f, .84f, 1), new(.55f, .73f, .40f, 1), new(.13f, .33f, .18f, 1) };
        private static readonly NVec4 NoData = new(.32f, .34f, .33f, 1), Land = new(.80f, .79f, .74f, 1);

        private Lens lens = Lens.Todo;
        private int layer;
        private readonly CompartmentPanel compartments = new();
        internal CompartmentSelection Selection => compartments.Selection;
        internal void DrawSelectedStemMap(GameWorld world, float maximumExtent) =>
            compartments.DrawParcelStemMap(world, Selection.Preview, maximumExtent);
        internal int SelectedTile => selected;
        private int selected = -1;
        private ForestTileSurvey[] survey;
        private TerrainMap surveyMap;
        private ulong surveyRevision = ulong.MaxValue;
        private readonly Stopwatch age = new();
        private uint[] overlay;
        private (Lens, int, ForestTileSurvey[]) overlayKey;

        /// <summary>Tint the 3D terrain with the active lens.</summary>
        internal bool Project = true;
        /// <summary>Hide the trees while projecting, so the tinted ground stays readable.</summary>
        internal bool ModelTrees = true;
        internal ForestTileSurvey[] Survey => survey;

        internal Lens Current => lens;
        internal void Select(Lens value, int sublayer = 0) { lens = value; layer = sublayer; }
        internal void SelectTile(int tileId) => selected = tileId;

        internal ManagementRequest Draw(GameWorld world)
        {
            var request = default(ManagementRequest);
            var soils = world.Soils;
            if (soils == null) { ImGui.TextDisabled("Nincs talajmodell ezen a térképen."); return request; }
            EnsureSurvey(world);
            var grid = soils.Grid;

            for (int i = 0; i < LensNames.Length; i++)
            {
                if (i > 0) ImGui.SameLine();
                if (HudTheme.LabeledIconButton(LensNames[i], LensIcons[i], (int)lens == i, 30f)) Select((Lens)i);
            }
            var names = Layers[(int)lens];
            if (names.Length > 1)
            {
                layer = Math.Clamp(layer, 0, names.Length - 1);
                ImGui.SetNextItemWidth(220);
                ImGui.Combo("Réteg", ref layer, string.Join('\0', names) + '\0');
            }
            if (lens == Lens.Todo) DrawTodoSummary();
            ImGui.Checkbox(lens == Lens.Stand ? "Koronavetület a terepen" : "Vetítés a terepre", ref Project);
            if (lens == Lens.Stand && ImGui.IsItemHovered()) ImGui.SetTooltip("Felülnézethez nyomd meg többször a ↑ billentyűt.");
            if (Project) { ImGui.SameLine(); ImGui.Checkbox("Fák elrejtése", ref ModelTrees); }
            // While the lens lies on the terrain, the diorama is the map: the table map folds away unless asked for.
            if (Project) { ImGui.SameLine(); ImGui.Checkbox("Térképasztal", ref ShowTable); }

            const float MapSize = 380;
            ImGui.BeginGroup();
            if (ShowTable || !Project) DrawMap(world, grid, MapSize, ref request);
            DrawLegend(soils);
            ImGui.EndGroup();
            ImGui.SameLine();
            ImGui.BeginGroup();
            ImGui.PushItemWidth(230);
            if (lens == Lens.Stand) {
                if ((Selection.Preview != null || Selection.Drawing || Selection.Parcel != null) && ImGui.SmallButton("Mutasd a 3D terepen"))
                    request = new(ManagementRequestKind.ShowCompartment, selected);
                if (world.Logistics.CompartmentAt(selected) != null && ImGui.SmallButton("Kezelési terv"))
                    request = new(ManagementRequestKind.OpenTreatmentPlan, selected);
                compartments.Draw(world, selected, SelectTile, reviewHarvest: tile => request = new(ManagementRequestKind.ReviewHarvest, tile));
            }
            DrawPanel(world, soils, ref request);
            ImGui.PopItemWidth();
            ImGui.EndGroup();
            return request;
        }

        /// <summary>Keeps the survey current for views outside this window (the estate minimap).</summary>
        internal void EnsureSurvey(GameWorld world)
        {
            if (!ReferenceEquals(surveyMap, world.Map)) {
                if (surveyMap != null) selected = -1;
                surveyMap = world.Map;
                survey = null;
                overlay = null;
                overlayKey = default;
            }

            if (world.Soils == null) return;
            // Forest edits invalidate immediately. Between edits, refresh the changing water state at most once a second.
            if (survey != null && surveyRevision == world.ForestRevision && age.ElapsedMilliseconds < 1000) return;
            survey = world.BuildManagementSurvey();
            surveyRevision = world.ForestRevision;
            age.Restart();
        }

        /// <summary>Minimap colour of one tile: the to-do lens, muted so the issues stand out.</summary>
        internal NVec4 MiniColour(int id)
        {
            var s = survey[id];
            if (s.Issue != ManagementIssue.None && s.Issue != ManagementIssue.Harvestable) return IssueColor(s.Issue);
            if (!s.IsForest) return s.Forestable ? new NVec4(.36f, .43f, .30f, 1) : new NVec4(.20f, .27f, .33f, 1);
            return NVec4.Lerp(new NVec4(.30f, .45f, .25f, 1), new NVec4(.18f, .30f, .17f, 1), Math.Clamp(s.Maturity, 0, 1));
        }

        /// <summary>Per-tile RGBA of the active lens for the terrain overlay. Open land stays untinted on the forest lenses.</summary>
        internal uint[] OverlayColours(GameWorld world)
        {
            EnsureSurvey(world);
            if (survey == null) return null;
            var key = (lens, layer, survey);
            if (overlay != null && overlayKey == key) return overlay;
            overlay = new uint[survey.Length];
            for (int id = 0; id < survey.Length; id++)
            {
                var s = survey[id];
                if (lens == Lens.Reach) {
                    if (!world.IsWaterTile(id)) overlay[id] = ImGui.ColorConvertFloat4ToU32(ReachColour(world, id) with { W = .5f });
                    continue;
                }
                bool forestLens = lens is Lens.Health or Lens.Stand or Lens.Todo;
                if (!s.Forestable && lens != Lens.Soil) continue;
                if (forestLens && !s.IsForest && s.Issue == ManagementIssue.None) continue;
                var colour = lens == Lens.Todo
                    ? (s.Issue == ManagementIssue.None ? new NVec4(.85f, .90f, .80f, .45f) : IssueColor(s.Issue) with { W = 0.55f + 0.12f * s.Severity })
                    : Colour(world, id) with { W = lens == Lens.Stand ? .28f : .82f };
                overlay[id] = ImGui.ColorConvertFloat4ToU32(colour);
            }
            overlayKey = key;
            return overlay;
        }

        /// <summary>Icon for a to-do issue, shared with the 3D markers.</summary>

        private void DrawTodoSummary()
        {
            Span<int> counts = stackalloc int[7];
            foreach (var s in survey) counts[(int)s.Issue]++;
            bool any = false;
            for (int i = 1; i < counts.Length; i++)
            {
                if (counts[i] == 0) continue;
                if (any) ImGui.SameLine();
                any = true;
                PlainText.Colored(IssueColor((ManagementIssue)i), $"{IssueShort((ManagementIssue)i)}: {counts[i]}");
            }
            if (!any) ImGui.TextColored(HudTheme.Good, "Nincs sürgős teendő.");
        }

        private void DrawMap(GameWorld world, RasterGrid grid, float mapSize, ref ManagementRequest request)
        {
            float scale = mapSize / Math.Max(grid.Columns, grid.Rows);
            var size = new NVec2(grid.Columns * scale, grid.Rows * scale);
            // At most 96×96 rectangles; larger maps draw representative centre samples.
            int columns = Math.Min(96, grid.Columns), rows = Math.Min(96, grid.Rows);
            var start = ImGui.GetCursorScreenPos();
            ImGui.InvisibleButton("##management-map", size);
            bool hovered = ImGui.IsItemHovered();
            bool tracing = ImGui.IsItemActive() && ImGui.IsMouseDown(ImGuiMouseButton.Left);
            var draw = ImGui.GetWindowDrawList();
            for (int x = 0; x < columns; x++)
                for (int y = 0; y < rows; y++)
                {
                    int id = grid.TileId((int)((x + .5) * grid.Columns / columns), (int)((y + .5) * grid.Rows / rows));
                    draw.AddRectFilled(start + new NVec2(x * size.X / columns, y * size.Y / rows),
                        start + new NVec2((x + 1) * size.X / columns, (y + 1) * size.Y / rows), ImGui.ColorConvertFloat4ToU32(Colour(world, id)));
                }
            if (lens == Lens.Todo) DrawIssueIcons(draw, grid, start, size);
            if (hovered)
            {
                var position = ImGui.GetMousePos() - start;
                int column = Math.Clamp((int)(position.X / size.X * grid.Columns), 0, grid.Columns - 1);
                int row = Math.Clamp((int)(position.Y / size.Y * grid.Rows), 0, grid.Rows - 1);
                int id = grid.TileId(column, row);
                if (lens != Lens.Stand || !Selection.Drawing) {
                    if (ImGui.IsMouseClicked(ImGuiMouseButton.Left)) selected = id;
                    if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) request = new(ManagementRequestKind.Focus, id);
                }
                Tooltip(world, id, column, row);
            }
            if (lens == Lens.Stand) {
                int over = -1;
                if (hovered) {
                    var mouse = ImGui.GetMousePos() - start;
                    over = grid.TileId(Math.Clamp((int)(mouse.X / scale), 0, grid.Columns - 1), Math.Clamp((int)(mouse.Y / scale), 0, grid.Rows - 1));
                }
                compartments.MapOverlay(world, start, scale, grid.Rows, over, tracing);
            }
            if ((uint)selected < (uint)grid.Count && !(lens == Lens.Stand && (Selection.Drawing || world.Logistics.CompartmentAt(selected) != null)))
            {
                int column = selected / grid.Rows, row = selected % grid.Rows;
                var p = start + new NVec2(column * size.X / grid.Columns, row * size.Y / grid.Rows);
                var q = p + new NVec2(Math.Max(3, size.X / grid.Columns), Math.Max(3, size.Y / grid.Rows));
                draw.AddRect(p - NVec2.One, q + NVec2.One, 0xff000000, 0, ImDrawFlags.None, 3);
                draw.AddRect(p, q, 0xffffffff, 0, ImDrawFlags.None, 1.5f);
            }
        }

        // TTD-style markers: an icon only where something needs doing. Neighbouring markers are
        // thinned on dense maps so the raster stays readable.
        private void DrawIssueIcons(ImDrawListPtr draw, RasterGrid grid, NVec2 start, NVec2 size)
        {
            float cell = size.X / grid.Columns;
            int stride = Math.Max(1, (int)MathF.Ceiling(12 / Math.Max(1, cell)));
            float icon = Math.Clamp(cell * stride * 0.9f, 9, 16);
            for (int column = 0; column < grid.Columns; column += stride)
                for (int row = 0; row < grid.Rows; row += stride)
                {
                    // Show the most severe issue in the block.
                    int best = -1;
                    for (int dx = 0; dx < stride && column + dx < grid.Columns; dx++)
                        for (int dy = 0; dy < stride && row + dy < grid.Rows; dy++)
                        {
                            int id = grid.TileId(column + dx, row + dy);
                            if (survey[id].Issue != ManagementIssue.None && (best < 0 || survey[id].Severity > survey[best].Severity)) best = id;
                        }
                    if (best < 0 || survey[best].Issue == ManagementIssue.Regenerate && stride > 1) continue;
                    var centre = start + new NVec2((column + stride * 0.5f) * cell, (row + stride * 0.5f) * cell);
                    var colour = IssueColor(survey[best].Issue);
                    // Urgent problems stand out; opportunities (a mature stand) stay small.
                    float scale = survey[best].Issue == ManagementIssue.Harvestable ? 0.7f : 0.8f + 0.1f * survey[best].Severity;
                    float marker = icon * scale;
                    draw.AddCircleFilled(centre, marker * 0.55f, ImGui.ColorConvertFloat4ToU32(colour with { W = 0.92f }));
                    GameIcons.Draw(draw, IssueIcon(survey[best].Issue), centre - new NVec2(marker * 0.4f), marker * 0.8f, 0xffffffff);
                }
        }

        // The bank zone the seepage rule reads: nearer the water and closer to its level is darker blue.
        private static NVec4 BankColour(TerrainMap map, int id)
        {
            double distance = map.BankDistance(id);
            if (distance == TerrainMap.NoBank) return Land;
            float reach = (float)(1 - distance / (TerrainMap.BankReach + 1)), low = (float)Math.Clamp(1 - map.BankHeight(id) / 2, 0, 1);
            return Ramp(WaterRamp, 0.4f + 0.6f * reach * low);
        }

        private static readonly (TileReach Reach, NVec4 Colour, string Name)[] ReachClasses =
        {
            (TileReach.Network, new(.30f, .32f, .36f, 1), "út, nyom, rakodó"),
            (TileReach.Track, new(.62f, .56f, .50f, 1), "sín: csak az állomás rakodója tár fel"),
            (TileReach.Overland, new(.36f, .68f, .38f, 1), "terepi sáv: feltárt, a gép lassan átmehet"),
            (TileReach.Closed, new(.82f, .44f, .30f, 1), "feltáratlan: út vagy rakodó kell"),
        };

        private static NVec4 ReachColour(GameWorld world, int id) => ReachClasses[(int)world.Logistics.ReachOf(id)].Colour;

        private NVec4 Colour(GameWorld world, int id)
        {
            var s = survey[id];
            switch (lens)
            {
                case Lens.Water:
                    return layer switch
                    {
                        0 => Ramp(WaterRamp, s.WaterAvailability * 0.66f + s.Waterlogging * 0.34f),
                        1 => Ramp(WaterRamp, 0.5f * (1 - s.Drought)),
                        2 => Ramp(WaterRamp, 0.5f + 0.5f * s.Waterlogging),
                        _ => BankColour(world.Map, id)
                    };
                case Lens.Soil:
                    var profile = world.Soils.Profile(id);
                    return layer switch
                    {
                        0 => ImGui.ColorConvertU32ToFloat4(profile.Color),
                        1 => Ramp(SequentialRamp, profile.Properties.Fertility),
                        _ => Ramp(SequentialRamp, (float)Math.Clamp((profile.Properties.FieldCapacity - profile.Properties.WiltingPoint) / 200, 0, 1))
                    };
                case Lens.Health:
                    if (!s.IsForest) return s.Forestable ? Land : NoData;
                    return layer switch
                    {
                        0 => Ramp(VitalityRamp, s.Health),
                        1 => LimitColor(s.Limit),
                        _ => Ramp(VitalityRamp, 1 - Math.Clamp(s.DeadShare * 4, 0, 1))
                    };
                case Lens.Stand:
                    if (!s.IsForest) return s.Forestable ? Land : NoData;
                    return layer switch
                    {
                        0 => SpeciesColor(s.Species),
                        1 => Ramp(SequentialRamp, Math.Clamp(s.Maturity, 0, 1)),
                        2 => Ramp(SequentialRamp, Math.Clamp(s.VolumeCubicMetres / 400, 0, 1)),
                        _ => Ramp(SequentialRamp, Math.Clamp(s.Stocking, 0, 1))
                    };
                case Lens.Reach:
                    return world.IsWaterTile(id) ? NoData : ReachColour(world, id);
                default:
                    // Muted base so the issue markers carry the message.
                    if (!s.IsForest) return s.Forestable ? new(.86f, .85f, .80f, 1) : NoData;
                    var tint = s.Issue == ManagementIssue.None ? new NVec4(.70f, .80f, .66f, 1) : IssueColor(s.Issue);
                    return NVec4.Lerp(new(.78f, .79f, .74f, 1), tint, s.Issue == ManagementIssue.None ? 1 : 0.35f + 0.15f * s.Severity);
            }
        }

        private void DrawLegend(SoilLandscape soils)
        {
            string text = lens switch
            {
                Lens.Water => layer switch
                {
                    0 => "Barna: száraz · homok: optimális · kék: telített",
                    1 => "Kék: nincs aszály · barna: erős aszálystressz",
                    2 => "Homok: nincs pangóvíz · sötétkék: tartósan telített",
                    _ => "Sötétkék: a víz mellett, a vízszint közelében · homok: a sáv széle, 3 csempe vagy 2 m a víz fölött · szürke: kívül esik"
                },
                Lens.Soil when layer == 0 => null,
                Lens.Soil => "Világos: alacsony · sötétzöld: magas",
                Lens.Health => layer switch
                {
                    0 => "Bíbor: pusztuló · krém: stresszes · zöld: vitális",
                    1 => null,
                    _ => "Zöld: nincs elhalt fa · bíbor: 25% fölött"
                },
                Lens.Reach => null,
                Lens.Stand when layer == 0 => null,
                Lens.Stand => layer switch
                {
                    1 => "Világos: fiatal · sötét: vágásérett",
                    2 => "Világos: 0 · sötét: 400 m³ csempénként",
                    _ => "Világos: ritka · sötét: teljesen zárt"
                },
                _ => "Az ikon a csempe legsürgősebb teendőjét mutatja"
            };
            if (text != null) { PlainText.Disabled(text); return; }
            if (lens == Lens.Reach)
                foreach (var c in ReachClasses) Swatch(c.Colour, c.Name);
            else if (lens == Lens.Soil)
                foreach (var profile in soils.Definition.Catalog.Profiles) Swatch(ImGui.ColorConvertU32ToFloat4(profile.Color), profile.Name);
            else if (lens == Lens.Health)
                foreach (var limit in new[] { ForestLimit.None, ForestLimit.Light, ForestLimit.Water, ForestLimit.Space })
                    Swatch(LimitColor(limit), LimitName(limit));
            else
            {
                var seen = new System.Collections.Generic.HashSet<ForestSpecies>();
                foreach (var s in survey) if (s.IsForest) seen.Add(s.Species);
                foreach (var species in seen) Swatch(SpeciesColor(species), ForestSpeciesTraits.For(species).Name);
            }

            static void Swatch(NVec4 colour, string name)
            {
                ImGui.ColorButton("##legend-" + name, colour, ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoDragDrop, new NVec2(12, 12));
                ImGui.SameLine(); ImGui.TextUnformatted(name);
            }
        }

        private void Tooltip(GameWorld world, int id, int column, int row)
        {
            var s = survey[id];
            ImGui.BeginTooltip();
            ImGui.TextUnformatted($"Csempe {column}/{row} · {world.Soils.Profile(id).Name}");
            if (s.IsForest)
                ImGui.TextUnformatted($"{ForestSpeciesTraits.For(s.Species).Name} · {s.AgeYears:0} év · {s.Trees} fa · {s.VolumeCubicMetres:0} m³");
            ImGui.TextUnformatted($"Elérhető víz: {s.WaterAvailability:P0} · aszály: {s.Drought:P0}");
            if (s.IsForest) ImGui.TextUnformatted($"Egészség: {s.Health:P0} · korlát: {LimitName(s.Limit)}");
            if (s.Issue != ManagementIssue.None) PlainText.Colored(IssueColor(s.Issue), IssueText(s.Issue));
            ImGui.TextDisabled("Kattintás: kijelölés · dupla kattintás: odaugrás");
            ImGui.EndTooltip();
        }

        private void DrawPanel(GameWorld world, SoilLandscape soils, ref ManagementRequest request)
        {
            if ((uint)selected >= (uint)survey.Length)
            {
                ImGui.TextDisabled("Kattints egy csempére a terepen.");
                return;
            }
            var s = survey[selected];
            int column = selected / soils.Grid.Rows, row = selected % soils.Grid.Rows;
            ImGui.SeparatorText($"Csempe {column}/{row}");
            if (s.IsForest)
            {
                PlainText.Colored(HudTheme.AmberAccent, $"{ForestSpeciesTraits.For(s.Species).Name} · {s.AgeYears:0} év");
                HudTheme.Meter("Egészség", s.Health, $"{s.Health:P0}", s.Health > 0.6f ? null : HudTheme.Bad);
            }
            else PlainText.Disabled(s.Forestable ? "Erdősíthető, jelenleg üres" : "Nem erdősíthető (víz, út, épület)");
            HudTheme.Meter("Elérhető víz", s.WaterAvailability, $"{s.WaterAvailability:P0}", new NVec4(0.36f, 0.62f, 0.86f, 1f));
            if (s.IsForest)
            {
                HudTheme.Meter("Sűrűség", Math.Clamp(s.Stocking, 0, 1), $"{s.Trees} fa", null);
                HudTheme.KeyValue("Fakészlet", $"{s.VolumeCubicMetres:0} m³");
                HudTheme.KeyValue("Érettség", $"{Math.Min(s.Maturity, 1):P0}");
                HudTheme.KeyValue("Limitáló tényező", LimitName(s.Limit));
                HudTheme.KeyValue("Stresszes / elhalt", $"{s.StressedShare:P0} / {s.DeadShare:P0}");
            }
            HudTheme.KeyValue("Talaj", $"{soils.Profile(selected).Name} · {s.Fertility:P0}");

            ImGui.SeparatorText("Diagnózis");
            if (s.Issue == ManagementIssue.None) ImGui.TextColored(HudTheme.Good, "Nincs teendő.");
            else
            {
                PlainText.Colored(IssueColor(s.Issue), $"{IssueText(s.Issue)} ({new string('!', s.Severity)})");
                PlainText.Wrapped(IssueAdvice(s.Issue));
            }

            var recommended = world.RecommendSpecies(selected);
            if (s.Forestable && recommended.Length > 0)
            {
                ImGui.SeparatorText("Ide illő fafajok");
                foreach (var (species, suitability) in recommended)
                    HudTheme.Meter(ForestSpeciesTraits.For(species).Name, suitability, $"{suitability:P0}", HudTheme.MossBright);
            }

            ImGui.Spacing();
            if (ImGui.Button("Odaugrás")) request = new(ManagementRequestKind.Focus, selected);
            if (s.Forestable && recommended.Length > 0 && (!s.IsForest || s.Issue is ManagementIssue.Drought or ManagementIssue.Waterlogging or ManagementIssue.Dieback))
            {
                ImGui.SameLine();
                if (ImGui.Button($"Ültetés: {ForestSpeciesTraits.For(recommended[0].Species).Name}"))
                    request = new(ManagementRequestKind.Plant, selected, recommended[0].Species);
            }
            if (s.Trees > 1)
            {
                ImGui.SameLine();
                if (ImGui.Button("Gyérítés")) request = new(ManagementRequestKind.Thin, selected);
            }
            if (s.IsForest && s.Issue is ManagementIssue.Harvestable or ManagementIssue.Dieback or ManagementIssue.Overstocked)
            {
                ImGui.SameLine();
                if (ImGui.Button("Kitermelés")) request = new(ManagementRequestKind.Harvest, selected);
            }
        }

        private static NVec4 Ramp(NVec4[] stops, float t)
        {
            t = Math.Clamp(t, 0, 1) * (stops.Length - 1);
            int i = Math.Min((int)t, stops.Length - 2);
            return NVec4.Lerp(stops[i], stops[i + 1], t - i);
        }

        private static NVec4 SpeciesColor(ForestSpecies species)
        {
            var c = ForestSpeciesTraits.For(species).Crown;
            // Lift the dark crown colours so they read on the map.
            return new(Math.Min(1, c.R / 255f * 1.5f), Math.Min(1, c.G / 255f * 1.5f), Math.Min(1, c.B / 255f * 1.5f), 1);
        }

        private static NVec4 LimitColor(ForestLimit limit) => limit switch
        {
            ForestLimit.Light => new(.93f, .76f, .30f, 1),
            ForestLimit.Water => new(.30f, .55f, .86f, 1),
            ForestLimit.Space => new(.56f, .40f, .74f, 1),
            _ => new(.45f, .68f, .42f, 1)
        };

        private static string LimitName(ForestLimit limit) => limit switch
        {
            ForestLimit.Light => "fény", ForestLimit.Water => "víz", ForestLimit.Space => "hely", _ => "nincs"
        };

        internal static NVec4 IssueColor(ManagementIssue issue) => issue switch
        {
            // Earthy, diorama-matched hues: still distinct from each other and from forest green, never neon.
            ManagementIssue.Dieback => new(.66f, .30f, .25f, 1),
            ManagementIssue.Waterlogging => new(.32f, .52f, .70f, 1),
            ManagementIssue.Drought => new(.78f, .58f, .26f, 1),
            ManagementIssue.Overstocked => new(.48f, .42f, .60f, 1),
            ManagementIssue.Harvestable => new(.64f, .60f, .50f, 1),
            ManagementIssue.Regenerate => new(.30f, .58f, .48f, 1),
            _ => HudTheme.Muted
        };

        internal static GameIcon IssueIcon(ManagementIssue issue) => issue switch
        {
            ManagementIssue.Dieback => GameIcon.Lightning,
            ManagementIssue.Waterlogging => GameIcon.Rain,
            ManagementIssue.Drought => GameIcon.Sun,
            ManagementIssue.Overstocked => GameIcon.Forestry,
            ManagementIssue.Harvestable => GameIcon.Harvest,
            _ => GameIcon.Plant
        };

        private static string IssueShort(ManagementIssue issue) => issue switch
        {
            ManagementIssue.Dieback => "Pusztulás", ManagementIssue.Waterlogging => "Pangóvíz", ManagementIssue.Drought => "Aszály",
            ManagementIssue.Overstocked => "Túlsűrű", ManagementIssue.Harvestable => "Vágásérett", ManagementIssue.Regenerate => "Felújítandó", _ => ""
        };

        internal static string IssueText(ManagementIssue issue) => issue switch
        {
            ManagementIssue.Dieback => "Sok elhalt vagy legyengült fa",
            ManagementIssue.Waterlogging => "Pangóvíz a gyökérzónában",
            ManagementIssue.Drought => "Aszálystressz, a fák víz-limitáltak",
            ManagementIssue.Overstocked => "Túlsűrű, tér-limitált állomány",
            ManagementIssue.Harvestable => "Vágásérett állomány",
            ManagementIssue.Regenerate => "Üres, erdősíthető terület",
            _ => ""
        };

        internal static string IssueAdvice(ManagementIssue issue) => issue switch
        {
            ManagementIssue.Dieback => "Egészségügyi termelés, majd a termőhelyhez illő fafaj ültetése.",
            ManagementIssue.Waterlogging => "Nedvességtűrő fafaj (nyír, kőris); később vízelvezető árok.",
            ManagementIssue.Drought => "Gyérítés csökkenti a párologtatást; szárazságtűrő fafaj (tölgy, erdeifenyő).",
            ManagementIssue.Overstocked => "Gyérítés: a megmaradó fák több fényt, vizet és helyet kapnak.",
            ManagementIssue.Harvestable => "Véghasználat vagy fokozatos felújító vágás; az értéknövekedés lassul.",
            ManagementIssue.Regenerate => "Csemeteültetés a talajhoz és vízhez illő fafajjal.",
            _ => ""
        };
    }
}
