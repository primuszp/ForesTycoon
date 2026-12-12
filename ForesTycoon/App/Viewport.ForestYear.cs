using System;
using System.Linq;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;


namespace ForesTycoon;

sealed partial class Viewport
{
    private readonly SlicedPreviewCache<int, ForestYearSurvey> yearSurveys = new(capacity: 1, refreshFrames: 30);
    private ForestYearSurvey yearView;
    private ForestryLogistics yearOwner;

    private void DrawEstateGoals()
    {
        int reached = annualProgress.Count(m => m.State == MissionState.Reached);
        ImGui.SeparatorText($"Éves célok   {reached}/{annualProgress.Count}");
        float width = ImGui.GetContentRegionAvail().X;
        var draw = ImGui.GetWindowDrawList();
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vec2(ImGui.GetStyle().ItemSpacing.X, 3));
        int fit = Math.Max(0, (int)((Height - ImGui.GetCursorScreenPos().Y - 120) / 28));
        for (int i = 0; i < Math.Min(fit, annualProgress.Count); i++) {
            var m = annualProgress[i];
            var goal = m.Goal;
            string key = goal.Metric;
            var task = yearOwner == world.Logistics && world.Tuning[Tune.ForestWorkReach] > 0
                ? yearView?.GoalAction(key) : null;
            var icon = key switch {
                EstateGoals.Plant => GameIcon.Plant, EstateGoals.Tend => GameIcon.Tend,
                EstateGoals.Access => GameIcon.Road, _ => GameIcon.Timber
            };
            bool done = m.State == MissionState.Reached;
            var accent = m.Error != null || m.State == MissionState.Failed ? HudTheme.Bad :
                done ? HudTheme.Good : task != null ? HudTheme.AmberAccent : HudTheme.Muted;
            var p = ImGui.GetCursorScreenPos();
            var size = new Vec2(width, 25);
            bool clicked = ImGui.InvisibleButton("##annual" + i, size);
            bool hover = ImGui.IsItemHovered();
            if (hover || done)
                draw.AddRectFilled(p, p + size, GameIcons.Color(accent with { W = hover ? .18f : .07f }), 5);
            GameIcons.Draw(draw, icon, p + new Vec2(3, 2), 20, GameIcons.Color(accent));
            string value = m.Error == null ? GoalNumbers(m) : "Hibás cél";
            float right = width - ImGui.CalcTextSize(value).X - 6;
            float left = Math.Min(112, right - 18);
            float barEnd = Math.Min(width - 104, right - 10);
            draw.PushClipRect(p + new Vec2(25, 0), p + new Vec2(Math.Max(25, left - 3), size.Y), true);
            draw.AddText(p + new Vec2(26, 4), GameIcons.Color(HudTheme.Parchment), goal.Title);
            draw.PopClipRect();
            if (barEnd > left + 4 && left > 40) {
                var start = p + new Vec2(left, 10);
                float span = barEnd - left;
                float fraction = EstateGoals.Fraction(m.State, goal.Comparison, m.Value, goal.Target);
                draw.AddRectFilled(start, start + new Vec2(span, 5), GameIcons.Color(HudTheme.Muted with { W = .25f }), 3);
                if (fraction > 0) draw.AddRectFilled(start, start + new Vec2(span * fraction, 5), GameIcons.Color(accent), 3);
            }
            draw.AddText(p + new Vec2(Math.Max(26, right), 4), GameIcons.Color(accent), value);
            if (hover) {
                if (task != null) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                ImGui.SetTooltip($"{goal.Title} · {value}\n{m.Error ?? goal.Description}" +
                    (task == null ? "" : "\nKattintással megnyitod a kapcsolódó feladatot."));
            }
            if (clicked && task is { } action) OpenForestTask(action);
        }
        ImGui.PopStyleVar();
        if (ImGui.SmallButton("Összes cél és küldetés")) ImGui.OpenPopup("##estate-targets");
        ImGui.SetNextWindowSizeConstraints(new Vec2(324, 0), new Vec2(420, Height * .72f));
        if (ImGui.BeginPopup("##estate-targets")) {
            ImGui.SeparatorText($"{new ForestWorkCalendar(world.Forest.ForestYear).YearNumber}. erdőév · márciustól februárig");
            ImGui.TextWrapped("Márciusban újraindul a telepítés, az ápolás és a szállítás mérése. Az útbekötés mindig a jelenlegi járhatóságot mutatja.");
            void Show(MissionProgress m)
            {
                ImGui.Spacing();
                ImGui.TextColored(m.State == MissionState.Reached ? HudTheme.Good :
                    m.State == MissionState.Failed ? HudTheme.Bad : HudTheme.AmberAccent,
                    m.State == MissionState.Reached ? "Teljesítve" : m.State == MissionState.Failed ? "Lejárt" : "Folyamatban");
                ImGui.SameLine();
                ImGui.TextWrapped(m.Goal.Title);
                ImGui.TextWrapped(m.Error ?? GoalNumbers(m) + (m.Goal.DeadlineYear > 0 ? $" · határidő {m.Goal.DeadlineYear:0.##}. év" : ""));
                if (m.Goal.Description.Length > 0) ImGui.TextWrapped(m.Goal.Description);
            }
            foreach (var m in annualProgress) Show(m);
            if (missionProgress.Count > 0) ImGui.SeparatorText("Küldetések");
            foreach (var m in missionProgress) Show(m);
            ImGui.EndPopup();
        }
    }

    private static string GoalNumbers(MissionProgress progress)
    {
        var goal = progress.Goal;
        string key = goal.Metric;
        string prefix = goal.Comparison == "<=" ? "max. " : "";
        return $"{EstateGoals.Value(key, progress.Value, goal.Target)} / {prefix}{EstateGoals.Value(key, goal.Target)} {EstateGoals.Unit(key)}";
    }

    private void DrawForestYear()
    {
        var l = world.Logistics;
        if (yearOwner != l) { yearView = null; yearOwner = l; }
        var calendar = new ForestWorkCalendar(world.Forest.ForestYear);
        yearSurveys.BeginFrame((l, world.Map.NavigationVersion, l.FenceRevision, l.Compartments.Count, world.Tuning, calendar.Month, world.Forest.PlantationRevision,
            l.Sites.Count, world.Disasters.Fires.Count, world.Disasters.Trucks.Count, world.MaintainedRoadCount));
        bool Request(out ForestYearSurvey snapshot) => yearSurveys.Request(0, r => ForestYearSurvey.ReadWork(world, r), out snapshot);
        if (!Request(out var current)) {
            yearSurveys.Advance(512);
            Request(out current);
        }
        yearView = current ?? yearView;
        if (yearView == null) { ImGui.TextDisabled("A birtok felmérése…"); return; }

        var draw = ImGui.GetWindowDrawList();
        var origin = ImGui.GetCursorScreenPos();
        float width = ImGui.GetContentRegionAvail().X;
        float line = ImGui.GetTextLineHeight();
        float segment = width / 12;
        int now = (calendar.Month + 9) % 12;
        for (int i = 0; i < 12; i++) {
            var c = i == now ? HudTheme.Parchment : SeasonColours[i / 3] with { W = i < now ? .95f : .45f };
            var p = origin + new Vec2(i * segment, 0);
            draw.AddRectFilled(p, p + new Vec2(segment - 2, i == now ? 6 : 4), GameIcons.Color(c), 2);
        }
        ImGui.Dummy(new Vec2(width, 6));
        void Slot(int i, GameIcon icon, string label, WorkSeason status)
        {
            float slot = width / 4;
            float x = origin.X + slot * i;
            var colour = status.Open ? HudTheme.Good : HudTheme.Muted;
            string detail = status.Open ? "nyitva" : status.NextMonth > 0 ? MonthNames[status.NextMonth - 1] : "zárva";
            float centre = x + (slot - 3) * .5f;
            draw.AddRectFilled(new Vec2(x, origin.Y + 10), new Vec2(x + slot - 3, origin.Y + 2 * line + 19),
                GameIcons.Color(colour with { W = status.Open ? .10f : .04f }), 6);
            draw.AddText(new Vec2(centre - ImGui.CalcTextSize(label).X / 2, origin.Y + 12), GameIcons.Color(HudTheme.Parchment), label);
            float start = centre - (ImGui.CalcTextSize(detail).X + 16) / 2;
            GameIcons.Draw(draw, icon, new Vec2(start, origin.Y + 14 + line), 15, GameIcons.Color(colour));
            draw.AddText(new Vec2(start + 16, origin.Y + 13 + line), GameIcons.Color(colour), detail);
        }
        Slot(0, GameIcon.Plant, "Ültetés", yearView.Plant);
        Slot(1, GameIcon.Tend, "Ápolás", yearView.Care);
        Slot(2, GameIcon.Thin, "Gyérítés", yearView.Thin);
        Slot(3, GameIcon.Harvest, "Döntés", yearView.Fell);
        ImGui.Dummy(new Vec2(width, 2 * line + 10));
        DrawForestTask(yearView.Next, true);
        if (yearView.Other is { } more && Height >= (annualProgress.Count > 0 ? 714 : 660))
            DrawForestTask(more, false);

        bool repair = yearView.Condition < world.Tuning[Tune.MinimumServiceCondition];
        string state = yearView.Roads == 0 ? "Nincs út" : $"Útállapot  {Math.Floor(yearView.Condition * 100)}%";
        ImGui.PushStyleColor(ImGuiCol.Text, repair ? HudTheme.Bad : HudTheme.Info);
        if (ImGui.SmallButton(state + "##road-health"))
            OpenForestTask(new(repair ? ForestJob.Repair : yearView.Roads == 0 ? ForestJob.Connect : ForestJob.Maintain, yearView.WorstRoad));
        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip($"A leggyengébb útszakasz állapota. Fenntartás alatt {yearView.Maintained}/{yearView.Roads} csempe.\nA gépudvartól elérhető út vagy nyom {world.Tuning[Tune.ForestWorkReach]:0.#} csempés körzete művelhető.");
        ImGui.SameLine();
        if (yearView.Disconnected == 0) ImGui.TextColored(HudTheme.Good, "Nincs elzárt részlet");
        else {
            ImGui.PushStyleColor(ImGuiCol.Text, HudTheme.AmberAccent);
            if (ImGui.SmallButton($"{yearView.Disconnected} elzárt részlet##isolated"))
                OpenForestTask(new(ForestJob.Connect, yearView.IsolatedTile));
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Mutasd a részletet és nyisd meg a bekötéshez szükséges eszközt.");
        }
        if (Height >= 665) DrawRailSummary();
    }

    private void DrawForestTask(ForestTask task, bool primary)
    {
        var (icon, label, action) = task.Job switch {
            ForestJob.Dispatch => (GameIcon.Lightning, "Erdőtűz", "Tűzoltó riasztása"),
            ForestJob.Fighting => (GameIcon.Truck, "Tűzoltó szolgálatban", "Helyszín"),
            ForestJob.Returning => (GameIcon.Truck, "Vissza vízért", "Helyszín"),
            ForestJob.BuyEngine => (GameIcon.Depot, "Tűzoltó szükséges", "Gépudvar"),
            ForestJob.Depot => (GameIcon.Depot, "Gépudvar szükséges", "Elhelyezés"),
            ForestJob.Repair => (GameIcon.RoadRepair, "Járhatatlan útszakasz", "Javítás"),
            ForestJob.Connect => (GameIcon.SkidTrail, "Hiányzó útkapcsolat", "Bekötés"),
            ForestJob.Mark => (GameIcon.Harvest, "Véghasználat", "Kijelölés"),
            ForestJob.Thin => (GameIcon.Thin, "Nevelő gyérítés", "Előnézet"),
            ForestJob.Haul => (GameIcon.Truck, "Kijelölt faanyag", "Fuvarterv"),
            ForestJob.Plant => (GameIcon.Plant, "Telepíthető terület", "Ültetés"),
            ForestJob.Tend => (GameIcon.Tend, "Fiatalos ápolása", "Ápolás"),
            ForestJob.Maintain => (GameIcon.Calendar, "Útfenntartás", "Szakasz"),
            ForestJob.Transport => (GameIcon.Truck, "Fuvar folyamatban", "Járművek"),
            ForestJob.Define => (GameIcon.Forestry, "Új erdőrészlet", "Határ"),
            _ => (GameIcon.Oak, "Állománynevelés", "Felmérés")
        };
        bool alarm = task.Job is ForestJob.Dispatch or ForestJob.Fighting or ForestJob.BuyEngine ||
            world.Disasters.Fires.Count > 0 && primary;
        var accent = alarm ? HudTheme.Bad : primary ? HudTheme.AmberAccent : HudTheme.Good;
        var parcel = world.Logistics.CompartmentAt(task.Tile);
        var place = alarm ? $"Tűz · {world.Disasters.Fires.Count} égő csempe" :
            task.Truck >= 0 ? $"Tűzoltó #{task.Truck} · elakadt hazafelé" :
            parcel != null ? world.Logistics.CompartmentName(parcel.Number) :
            task.Tile >= 0 ? $"#{task.Tile} csempe" : "Birtok";
        if (task.Job == ForestJob.Fighting && world.Disasters.Trucks.FirstOrDefault(t => t.Id == task.Truck) is { } truck)
            label = (truck.Phase == FireTruckPhase.Fighting ? "Oltás" : "Kivonulás") + $" · {truck.Water:N1} m³";
        var draw = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var size = new Vec2(ImGui.GetContentRegionAvail().X, ImGui.GetTextLineHeight() * 2 + 19);
        var end = p + size;
        string id = primary ? "##year-first" : "##year-second";
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hover = ImGui.IsItemHovered();
        draw.AddRectFilled(p, end, GameIcons.Color(accent with { W = hover ? .23f : primary ? .12f : .06f }), 9);
        draw.AddRect(p, end, GameIcons.Color(accent with { W = hover ? .95f : .33f }), 9);
        GameIcons.Draw(draw, icon, p + new Vec2(9, (size.Y - 26) / 2), 26, GameIcons.Color(accent));
        float right = end.X - 12 - ImGui.CalcTextSize(action).X;
        draw.PushClipRect(p, new Vec2(right - 5, end.Y), true);
        draw.AddText(p + new Vec2(43, 7), GameIcons.Color(HudTheme.Parchment), label);
        draw.AddText(p + new Vec2(43, 10 + ImGui.GetTextLineHeight()), GameIcons.Color(HudTheme.Muted), place);
        draw.PopClipRect();
        draw.AddText(new Vec2(right, p.Y + (size.Y - ImGui.GetTextLineHeight()) / 2), GameIcons.Color(accent), action);
        if (hover) {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            ImGui.SetTooltip($"{label} · {place}\n" + (task.Job == ForestJob.Dispatch ? "Riasztás a járható úton elérhető tűzhöz." :
                task.Job == ForestJob.Connect ? "Építs utat vagy húzz közelítőnyomot a hálózattól a helyszínig." :
                task.Job == ForestJob.Haul ? "Válaszd ki a sarangot és a fogadóüzemet, majd ellenőrizd a fuvartervet." :
                "Kattints a helyszín és a művelet megnyitásához."));
        }
        if (clicked) OpenForestTask(task);
    }

    private void OpenForestTask(ForestTask task)
    {
        if (task.Tile >= 0 && world.TryGetTileCenter(task.Tile, out var centre)) FocusOn(centre, Math.Max(zoom, 30));
        switch (task.Job) {
            case ForestJob.Dispatch: world.QueueDispatchFireTruck(task.Truck, task.Tile); break;
            case ForestJob.Fighting:
            case ForestJob.Returning: break;
            case ForestJob.Depot: SelectTool(TerrainEditTool.PlaceDepot); break;
            case ForestJob.BuyEngine:
            case ForestJob.Transport: showVehicles = true; break;
            case ForestJob.Maintain: SelectTool(TerrainEditTool.RoadMaintenance); break;
            case ForestJob.Repair: SelectTool(TerrainEditTool.RoadRepair); break;
            case ForestJob.Connect: SelectTool(world.RoadCount > 0 ? TerrainEditTool.SkidTrail : TerrainEditTool.Road); break;
            case ForestJob.Haul:
                BeginTimberHaul();
                PickHaulStop(task.Tile);
                break;
            case ForestJob.Thin:
                if (world.Logistics.CompartmentAt(task.Tile) is { } stand) {
                    SelectCompartment(stand);
                    PreviewPickedCompartment(task.Tile, world.Logistics.TreatmentAt(task.Tile).Percent);
                }
                break;
            case ForestJob.Define: SelectTool(TerrainEditTool.Compartment); break;
            case ForestJob.Grow: showManagement = true; management.Select(ManagementView.Lens.Stand); break;
            default:
                if (world.Logistics.CompartmentAt(task.Tile) is { } parcel) SelectCompartment(parcel);
                break;
        }
    }
}
