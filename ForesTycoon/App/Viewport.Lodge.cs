using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;
using NVec2 = System.Numerics.Vector2;
using NVec4 = System.Numerics.Vector4;

namespace ForesTycoon
{
    /// <summary>
    /// One status strip above the estate, and one shared command dock below it.
    /// </summary>
    sealed partial class Viewport
    {
        private enum Verb { None, Observe, Tend, Produce, Build, Transport }

        private Verb verb;
        private bool journalOpen, seasonCards = true;
        private const float Edge = 16f;
        // Inner edges of the bottom corners, so the verb dock centres in the space between them.
        private float tempoRight = 340f, minimapLeft = float.MaxValue, minimapTop = float.MaxValue;
        private const int JournalLimit = 40, CollapsedEntry = 170;

        private readonly record struct JournalEntry(string Text, NVec4 Color, double Born, string When, int Tile, string Key = null, string Hint = null, Action Act = null);
        private readonly List<JournalEntry> journal = new();

        private int lastSeason = -1;
        private bool showSeasonCard, resumeAfterSeasonCard;
        private (float Stock, double Delivered, float Health) seasonStart;
        private (float Stock, double Delivered, float Health, int Season, int Year) seasonReport;

        private static readonly NVec4[] SeasonColours =
        {
            new(0.553f, 0.706f, 0.353f, 1), // spring #8DB45A
            new(0.247f, 0.478f, 0.227f, 1), // summer #3F7A3A
            new(0.780f, 0.471f, 0.184f, 1), // autumn #C7782F
            new(0.498f, 0.616f, 0.690f, 1)  // winter #7F9DB0
        };
        private static readonly string[] SeasonNames = { "tavasz", "nyár", "ősz", "tél" };

        /// <summary>The calendar date: the forest year starts with spring (March); twelve 30-day months.</summary>
        private string DateText()
        {
            var date = new ForestWorkCalendar(world.Forest.ForestYear);
            return $"{date.YearNumber}. év {WorkSeasons.MonthNames[date.Month - 1]} {date.DayOfMonth}.";
        }
        private static readonly string[] SeasonArrived = { "a tavasz", "a nyár", "az ősz", "a tél" };
        private static readonly string[] SeasonAdverb = { "Tavasszal", "Nyáron", "Ősszel", "Télen" };

        private const ImGuiWindowFlags PanelFlags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove
            | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav
            | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoBringToFrontOnFocus;

        private static void BeginPanel(string id, NVec2 position, NVec2 pivot, float width = 0, bool scroll = false)
        {
            ImGui.SetNextWindowPos(position, ImGuiCond.Always, pivot);
            if (width > 0) ImGui.SetNextWindowSize(new NVec2(width, 0), ImGuiCond.Always);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 14f);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new NVec2(14, 12));
            var flags = width > 0 ? PanelFlags & ~ImGuiWindowFlags.AlwaysAutoResize : PanelFlags;
            ImGui.Begin(id, scroll ? flags & ~ImGuiWindowFlags.NoScrollbar : flags);
        }

        private void EndPanel()
        {
            // Every terrain label and plate keeps clear of the HUD panels.
            var p = ImGui.GetWindowPos(); var size = ImGui.GetWindowSize();
            haulLabelObstacles.Add(new(p.X - 4, p.Y - 4, size.X + 8, size.Y + 8));
            ImGui.End();
            ImGui.PopStyleVar(2);
        }

        /// <summary>Serif "voice" for names and seasons; falls back to the UI font.</summary>
        private static void TitleText(string text, bool large = false)
        {
            bool pushed = ImGuiController.HasTitleFonts;
            if (pushed) ImGui.PushFont(large ? ImGuiController.LargeTitleFont : ImGuiController.TitleFont);
            ImGui.TextUnformatted(text);
            if (pushed) ImGui.PopFont();
        }

        private (int Year, int Season, float SeasonFraction, float YearFraction) Calendar()
        {
            var environment = world.Environment;
            if (environment == null) return (1, 0, 0, 0);
            double years = environment.Time / environment.ForestYearSeconds;
            float fraction = (float)(years - Math.Floor(years));
            int season = Math.Clamp((int)(fraction * 4), 0, 3);
            return (1 + (int)years, season, fraction * 4 - season, fraction);
        }

        private string CalendarText()
        {
            var (year, season, part, _) = Calendar();
            string phase = part < 0.34f ? "eleje" : part < 0.67f ? "közepe" : "vége";
            return $"{year}. erdőév · {SeasonNames[season]} {phase}";
        }

        // ── Estate card ──────────────────────────────────────────────────────
        private void DrawStatusBar()
        {
            BeginPanel("##estate", new NVec2(Edge, Edge), NVec2.Zero, Width - Edge * 2);
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new NVec2(8, 2));
            if (HudTheme.IconButton("game", GameIcon.GameMenu, 30, ImGui.IsPopupOpen("game-menu"), "Játék menü",
                    null, "Új térkép, mentés, betöltés, beállítások és kilépés."))
                if (plainLaunch) OpenMenu(); else ImGui.OpenPopup("game-menu");   // a switch-started game keeps its corner menu
            DrawGameMenuPopup();
            ImGui.SameLine(0, 10);
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 2);
            if (Width >= 1200) {
                TitleText("Erdőbirtok");
                ImGui.SameLine(0, Width >= 1500 ? 40 : 14);
            }

            var (_, season, _, yearFraction) = Calendar();
            var draw = ImGui.GetWindowDrawList();
            var origin = ImGui.GetCursorScreenPos();
            const float Wheel = 40f;
            var centre = origin + new NVec2(Wheel / 2, Wheel / 2 + 4);
            for (int s = 0; s < 4; s++)
            {
                float a0 = -MathF.PI / 2 + s * MathF.PI / 2 + 0.06f, a1 = a0 + MathF.PI / 2 - 0.12f;
                draw.PathArcTo(centre, Wheel / 2 - 5, a0, a1, 12);
                draw.PathStroke(ImGui.ColorConvertFloat4ToU32(s == season ? SeasonColours[s] : SeasonColours[s] with { W = 0.35f }),
                    ImDrawFlags.None, 7f);
            }
            float marker = -MathF.PI / 2 + yearFraction * MathF.Tau;
            var dot = centre + new NVec2(MathF.Cos(marker), MathF.Sin(marker)) * (Wheel / 2 - 5);
            draw.AddCircleFilled(dot, 5.5f, ImGui.ColorConvertFloat4ToU32(HudTheme.Panel with { W = 1 }));
            draw.AddCircle(dot, 5.5f, ImGui.ColorConvertFloat4ToU32(HudTheme.AmberAccent), 0, 2f);
            ImGui.Dummy(new NVec2(Wheel, Wheel + 8));
            ImGui.SameLine(0, 12);
            ImGui.BeginGroup();
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 6);
            ImGui.TextUnformatted(CalendarText());
            var environment = world.Environment;
            if (environment != null)
                HudTheme.IconText(WeatherIcon(environment.Preset),
                    $"{WeatherName(environment.Preset)} · {HudTheme.Celsius(environment.Temperature, 0)}", HudTheme.Muted);
            ImGui.EndGroup();
            if (Width >= 970) ImGui.SameLine(0, Math.Max(16, (Width - 1160) * .25f));
            DrawLedger();
            ImGui.PopStyleVar();
            toolbarBottom = ImGui.GetWindowPos().Y + ImGui.GetWindowSize().Y;
            EndPanel();
        }

        // ── Ledger and window shortcuts ──────────────────────────────────────
        // Ledger changes float up from their chip and fade (docs/ui-ux-design.md §8). Changes that follow each other
        // quickly (high game speed) merge into one rising value instead of a stack of labels.
        private sealed class LedgerFloater { internal string Key; internal double Value; internal double Started; internal NVec2 Anchor; internal Func<double, string> Text; }
        private readonly List<LedgerFloater> ledgerFloaters = new();
        private double? lastBalance, lastDelivered;
        private const float FloaterSeconds = 1.6f;

        private void TrackLedgerChange(ref double? last, double value, double threshold, string key, NVec2 anchor, Func<double, string> text)
        {
            if (last is not double previous || worldLoad.Pending) { last = value; return; }
            double change = value - previous;
            if (Math.Abs(change) < threshold) return;
            last = value;
            double now = ImGui.GetTime();
            var open = ledgerFloaters.Find(f => f.Key == key && now - f.Started < FloaterSeconds);
            if (open != null) { open.Value += change; open.Started = now; open.Anchor = anchor; return; }
            ledgerFloaters.Add(new LedgerFloater { Key = key, Value = change, Started = now, Anchor = anchor, Text = text });
        }

        private void DrawLedgerFloaters()
        {
            double now = ImGui.GetTime();
            ledgerFloaters.RemoveAll(f => now - f.Started > FloaterSeconds);
            var dl = ImGui.GetForegroundDrawList();
            foreach (var f in ledgerFloaters)
            {
                if (Math.Abs(f.Value) < (f.Key == "balance" ? .5 : .05)) continue;
                float t = (float)((now - f.Started) / FloaterSeconds);
                float rise = 1 - (1 - t) * (1 - t);
                var colour = (f.Value >= 0 ? HudTheme.Good : HudTheme.Bad) with { W = 1 - t * t };
                dl.AddText(f.Anchor + new NVec2(34, 46 - 18 * rise), ImGui.ColorConvertFloat4ToU32(colour), f.Text(f.Value));
            }
        }

        // ── Ledger trends: one sample per forest month over the last two years, the newest one live ──
        private const int TrendSamples = 25;
        private readonly List<(float Stock, float Delivered, float Balance)> trend = new();
        private (object Map, long Month) trendKey;

        private void SampleTrend(float stock)
        {
            var date = new ForestWorkCalendar(world.Forest.ForestYear);
            long month = date.YearNumber * 12L + date.Month;
            var sample = (stock, (float)world.DeliveredTimber, (float)world.Balance);
            if (trendKey.Map != world.Map) trend.Clear();
            if (trendKey.Map != world.Map || trendKey.Month != month || trend.Count == 0) trend.Add(sample);
            else trend[^1] = sample;
            trendKey = (world.Map, month);
            if (trend.Count > TrendSamples) trend.RemoveAt(0);
        }

        /// <summary>A thin line under a ledger value: rising moss, falling clay, flat muted.</summary>
        private void Sparkline(int series)
        {
            const float W = 72, H = 12;   // the ledger and its buttons share one row from 1280 px up
            var p = ImGui.GetCursorScreenPos();
            ImGui.Dummy(new NVec2(W, H));
            float Value(int i) => series switch { 0 => trend[i].Stock, 1 => trend[i].Delivered, _ => trend[i].Balance };
            float min = float.MaxValue, max = float.MinValue;
            for (int i = 0; i < trend.Count; i++) { min = Math.Min(min, Value(i)); max = Math.Max(max, Value(i)); }
            float span = max - min, change = Value(trend.Count - 1) - Value(0);
            var colour = span < 1e-3f || Math.Abs(change) < span * .05f ? HudTheme.Muted : change > 0 ? HudTheme.MossBright : HudTheme.Bad;
            Span<NVec2> points = stackalloc NVec2[TrendSamples];
            for (int i = 0; i < trend.Count; i++)
                points[i] = p + new NVec2(W * i / (TrendSamples - 1), span < 1e-3f ? H / 2 : H - 1 - (H - 2) * (Value(i) - min) / span);
            var dl = ImGui.GetWindowDrawList();
            dl.AddPolyline(ref points[0], trend.Count, ImGui.ColorConvertFloat4ToU32(colour), ImDrawFlags.None, 1.5f);
            dl.AddCircleFilled(points[trend.Count - 1], 2f, ImGui.ColorConvertFloat4ToU32(colour));
        }

        private void DrawLedger()
        {
            var forest = world.ForestStatistics;
            SampleTrend(forest.TotalTimber);
            float gap = Math.Clamp((Width - 1060) * .08f, 16, 86);
            Chip(GameIcon.Timber, "Élőfakészlet", $"{forest.TotalTimber:N0} m³", 0);
            ImGui.SameLine(0, gap);
            var deliveredAt = ImGui.GetCursorScreenPos();
            Chip(GameIcon.Truck, "Leszállítva", HudTheme.Timber(world.DeliveredTimber), 1);
            ImGui.SameLine(0, gap);
            var balanceAt = ImGui.GetCursorScreenPos();
            double credit = world.Tuning[Tune.CreditLimit];
            Chip(GameIcon.Timber, session.Warned ? "Pénz · felszólítás" : credit > 0 ? $"Pénz · hitel még {Math.Clamp(credit + Math.Min(0, world.Balance), 0, credit):N0}" : "Pénz", $"{world.Balance:N0} eFt", 2);
            if (ImGui.IsItemHovered())
                PlainText.Tooltip($"Bevétel a malmokból: {world.Income:N3} eFt\nÉpítés és beszerzés: {world.Expenses:N0} eFt\nÜzemanyag, javítás, szerződéses fuvardíj: {world.Logistics?.RunningCosts ?? 0:N0} eFt");
            ImGui.SameLine(0, gap);
            HealthRing(forest.StandCount > 0 ? forest.AverageHealth : 0);
            const float Small = 30f;
            int toggles = 8 + (world.Career == null ? 0 : 1) + (world.Logistics?.Land == null ? 0 : 1) + (world.Contest ? 1 : 0);
            float buttons = ImGui.GetWindowWidth() - 14 - toggles * Small - (toggles - 1) * ImGui.GetStyle().ItemSpacing.X;
            if (world.Tuning[Tune.ForestWorkReach] > 0 && Width >= 980) {
                if (ImGui.GetItemRectMax().X + 330 < buttons) ImGui.SameLine(0, 24);
                DrawFinanceSummary();
            }
            if (ImGui.GetItemRectMax().X < buttons) ImGui.SameLine(buttons);
            if (world.Career != null) {
                if (HudTheme.IconButton("development", GameIcon.Development, Small, showDevelopment, "Fejlődés", "J", "Mi után mi nyitható meg, milyen feltétellel és mennyiért."))
                    if (showDevelopment) showDevelopment = false; else OpenDevelopment();
                ImGui.SameLine();
            }
            if (world.Logistics?.Land != null) {
                WindowToggle("land", GameIcon.Land, ref showLand, Small, "Birtokok", "N", "Kié a föld, mennyi fa áll rajta, és mennyiért vehető meg.");
                ImGui.SameLine();
            }
            if (world.Contest) {
                WindowToggle("ranking", GameIcon.Ranking, ref showRanking, Small, "Rangsor", "L", "Hogyan állsz a másik erdészettel, és mennyi fér még a közös piacra.");
                ImGui.SameLine();
            }
            WindowToggle("vehicles", GameIcon.Vehicles, ref showVehicles, Small, "Gépek", "V", "Gépvásárlás, saját gépek és rakodók.");
            ImGui.SameLine();
            WindowToggle("forestry", GameIcon.Forestry, ref showForestry, Small, "Erdészet", "F", "Erdőállomány, kitermelés, fűrészmalmok és faanyagmérleg.");
            ImGui.SameLine();
            WindowToggle("environment", GameIcon.Environment, ref showEnvironment, Small, "Környezet", "K", "Időjárás, talaj, gyökérzónavíz csempénként.");
            ImGui.SameLine();
            WindowToggle("graphics", GameIcon.Graphics, ref showGraphics, Small, "Grafika", "G", "Diorama hatások, fény, árnyék és minőség.");
            ImGui.SameLine();
            WindowToggle("compartments", GameIcon.Compartments, ref showCompartmentLayer, Small, "Erdőrészletek", "P", "A felvett erdőrészletek határa és neve a terepen.");
            ImGui.SameLine();
            if (HudTheme.IconButton("camera", GameIcon.Camera, Small, false, "Kamera alaphelyzet", "Home", "Nagy pályán az első telephelyet mutatja, kis pályán a teljes birtokot."))
                ResetCamera();
            ImGui.SameLine();
            bool info = showInfo;
            WindowToggle("info", GameIcon.Info, ref showInfo, Small, "Infó", "I", "Bekapcsolva a kurzor alatti csempe adatait mutatja; kattintással rögzítheted.");
            if (info != showInfo) InfoToggled();
            ImGui.SameLine();
            WindowToggle("help", GameIcon.Help, ref showHelp, Small, "Súgó", "F1", "Irányítás, gyorsbillentyűk és az első lépések.");
            TrackLedgerChange(ref lastBalance, world.Balance, .5, "balance", balanceAt, v => $"{v:+#,0;-#,0} eFt");
            TrackLedgerChange(ref lastDelivered, world.DeliveredTimber, .05, "delivered", deliveredAt, v => $"{v:+0.0;-0.0} m³");
            DrawLedgerFloaters();

            void Chip(GameIcon icon, string label, string value, int series)
            {
                ImGui.BeginGroup();
                var p = ImGui.GetCursorScreenPos();
                GameIcons.Draw(ImGui.GetWindowDrawList(), icon, p + new NVec2(0, 4), 26, GameIcons.Color(HudTheme.Parchment));
                ImGui.Dummy(new NVec2(30, 34));
                ImGui.SameLine(0, 6);
                ImGui.BeginGroup();
                PlainText.Colored(HudTheme.Muted, label);
                ImGui.TextUnformatted(value);
                Sparkline(series);   // from the first month on: a line appearing later would move the whole bar
                ImGui.EndGroup();
                ImGui.EndGroup();
                if (ImGui.IsItemHovered() && trend.Count > 1 && series != 2)
                    PlainText.Tooltip($"{label}: az utolsó {trend.Count - 1} erdőhónap alakulása");
            }

            static void HealthRing(float health)
            {
                ImGui.BeginGroup();
                var p = ImGui.GetCursorScreenPos() + new NVec2(17, 17);
                var dl = ImGui.GetWindowDrawList();
                dl.AddCircle(p, 13, ImGui.ColorConvertFloat4ToU32(new NVec4(0.17f, 0.21f, 0.18f, 1)), 32, 5f);
                dl.PathArcTo(p, 13, -MathF.PI / 2, -MathF.PI / 2 + MathF.Tau * Math.Clamp(health, 0, 1), 32);
                dl.PathStroke(ImGui.ColorConvertFloat4ToU32(health > 0.6f ? HudTheme.MossBright : health > 0.4f ? HudTheme.AmberAccent : HudTheme.Bad),
                    ImDrawFlags.None, 5f);
                ImGui.Dummy(new NVec2(34, 34));
                ImGui.SameLine(0, 6);
                ImGui.BeginGroup();
                ImGui.TextColored(HudTheme.Muted, "Erdőállapot");
                ImGui.TextUnformatted($"{health:P0}");
                ImGui.EndGroup();
                ImGui.EndGroup();
            }
        }

        // ── Missions: authored with the scene in the editor, checked here ────
        private readonly Dictionary<string, MissionState> missionStates = new(StringComparer.Ordinal);
        private readonly List<MissionProgress> missionProgress = new();
        private readonly List<MissionProgress> annualProgress = new();
        private ForestryLogistics missionOwner;

        // ── Water events: lakes spilling over and new ponds, at most one entry of each kind every two minutes ──
        private (object Map, int Floods, int Ponds) waterSeen;
        private double lastFloodNote = double.NegativeInfinity, lastPondNote = double.NegativeInfinity;

        private void TrackWater()
        {
            var map = world.Map;
            if (waterSeen.Map != map) { waterSeen = (map, map.FloodsStarted, map.PondsFormed); return; }
            double now = frameClock.TotalTimeSeconds;
            if (map.FloodsStarted > waterSeen.Floods && now - lastFloodNote > 120) {
                AddJournal("Egy tó vize kilépett a medréből, és elöntötte a mélyebb részeket.", HudTheme.Info, map.LastFloodTile);
                lastFloodNote = now;
            }
            if (map.PondsFormed > waterSeen.Ponds && now - lastPondNote > 120) {
                AddJournal("A tartós esőtől egy mélyedésben kis tó alakult ki.", HudTheme.Info, map.LastPondTile);
                lastPondNote = now;
            }
            waterSeen = (map, map.FloodsStarted, map.PondsFormed);
        }

        // ── Attention: one journal row per survey problem, updated in place and dropped once the survey clears it ──
        private static readonly ManagementIssue[] AttentionIssues =
            { ManagementIssue.Dieback, ManagementIssue.Waterlogging, ManagementIssue.Drought, ManagementIssue.Overstocked };
        private double nextIssueCheck;

        private void TrackIssues()
        {
            double now = frameClock.TotalTimeSeconds;
            if (now < nextIssueCheck) return;
            nextIssueCheck = now + 2;
            management.EnsureSurvey(world);
            var survey = management.Survey;
            if (survey == null) return;
            foreach (var issue in AttentionIssues)
            {
                int count = 0, worst = -1;
                for (int tile = 0; tile < survey.Length; tile++)
                {
                    if (survey[tile].Issue != issue) continue;
                    count++;
                    if (worst < 0 || survey[tile].Severity > survey[worst].Severity) worst = tile;
                }
                string key = "issue:" + issue;
                if (count == 0) journal.RemoveAll(e => e.Key == key);
                else AddJournal($"{ManagementView.IssueText(issue)} · {count} csempe", HudTheme.AmberAccent, worst, key,
                    ManagementView.IssueAdvice(issue));
            }
        }

        private void TrackMissions()
        {
            if (missionOwner != world.Logistics) {
                missionOwner = world.Logistics;
                missionStates.Clear();
            }
            missionProgress.Clear();
            annualProgress.Clear();
            foreach (var m in world.MissionStatus()) {
                if (MissionGoal.IsEstate(m.Goal.Metric)) annualProgress.Add(m);
                else missionProgress.Add(m);
                if (missionStates.TryGetValue(m.Goal.Id, out var before) && before != m.State && m.State != MissionState.Active)
                    AddJournal((m.State == MissionState.Reached ? "Küldetés teljesítve: " : "Küldetés lejárt: ") + m.Goal.Title,
                        m.State == MissionState.Reached ? HudTheme.Good : HudTheme.Bad, sound: m.State == MissionState.Reached ? GameSounds.MissionReached : GameSounds.MissionFailed);
                missionStates[m.Goal.Id] = m.State;
            }
        }

        private void DrawMissions()
        {
            if (annualProgress.Count > 0) { DrawEstateGoals(); return; }
            if (missionProgress.Count == 0) return;
            ImGui.SeparatorText("Küldetések");
            foreach (var m in missionProgress) {
                var colour = m.State switch { MissionState.Reached => HudTheme.Good, MissionState.Failed => HudTheme.Bad, _ => HudTheme.Parchment };
                PlainText.Colored(colour, "• " + m.Goal.Title + m.State switch { MissionState.Reached => " – kész", MissionState.Failed => " – lejárt", _ => "" });
                if (ImGui.IsItemHovered() && m.Goal.Description.Length > 0) PlainText.Tooltip(m.Goal.Description);
                string deadline = m.Goal.DeadlineYear > 0 ? $" · határidő: {m.Goal.DeadlineYear:0.#}. erdőév" : "";
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 16);
                string Display(double value) => m.Goal.Metric == "world.deliveredTimber" ? HudTheme.Timber(value) : value.ToString("N0");
                PlainText.Colored(HudTheme.Muted, m.Error ?? $"{Display(m.Value)} / {(m.Goal.Comparison == "<=" ? "legfeljebb " : "")}{Display(m.Goal.Target)}{deadline}");
            }
            ImGui.Separator();
        }

        // ── Forest journal ───────────────────────────────────────────────────
        /// <param name="tile">Where it happened; the entry then takes the camera there when clicked (−1: nowhere).</param>
        /// <param name="key">A standing notice: a later entry with the same key rewrites it in place instead of adding a row.</param>
        /// <param name="act">One-click action of the entry (instead of the camera flight); the entry is spent once clicked.</param>
        private void AddJournal(string text, NVec4 colour, int tile = -1, string key = null, string hint = null, Action act = null, string sound = null)
        {
            int existing = key == null ? -1 : journal.FindIndex(e => e.Key == key);
            if (existing >= 0) {
                journal[existing] = journal[existing] with { Text = text, Tile = tile, Hint = hint, Act = act };
                return;
            }
            // A standing notice sounds when it first appears; a fire has its own sound.
            if (sound == null && key != null && key != "fire") sound = GameSounds.Notice;
            if (sound != null) presenter.Audio.Raise(sound);
            journal.Insert(0, new(text, colour, frameClock.TotalTimeSeconds, world.Environment != null ? CalendarText() : "", tile, key, hint, act));
            if (journal.Count > JournalLimit) journal.RemoveAt(journal.Count - 1);
        }

        private void DrawJournal()
        {
            if (TrafficOpen || windowSides.TryGetValue(2, out var owner) && windowsOpenLastFrame.Contains(owner)) {
                if (recentToast is {} toast && frameClock.TotalTimeSeconds - toast.Born < ToastSeconds) {
                    BeginPanel("##toast", new NVec2(Width * .5f, toolbarBottom + 10), new NVec2(.5f, 0), 420);
                    ImGui.PushTextWrapPos(0);
                    PlainText.Colored(toast.Color, toast.Text);
                    ImGui.PopTextWrapPos();
                    EndPanel();
                }
                return;
            }
            var goal = RuntimeHud.Objective(annualProgress, missionProgress);
            BeginPanel("##journal", new NVec2(Width - Edge, toolbarBottom + 10), new NVec2(1, 0), 348);
            ImGui.AlignTextToFramePadding();
            PlainText.Colored(HudTheme.Muted, journalOpen ? "ERDŐNAPLÓ" : goal.HasValue ? "AKTÍV CÉL" : world.Career != null ? "KÖVETKEZŐ FEJLESZTÉS" : "ERDŐNAPLÓ");
            ImGui.SameLine(ImGui.GetWindowWidth() - 153);
            if (ImGui.Button(journalOpen ? "Összecsukás" : $"Erdőnapló  ·  {journal.Count}", new NVec2(139, 0))) journalOpen = !journalOpen;
            if (!journalOpen) {
                if (goal is {} current) {
                    ImGui.Separator();
                    ImGui.PushTextWrapPos(0);
                    TitleText(current.Goal.Title);
                    ImGui.PopTextWrapPos();
                    PlainText.Colored(current.Error == null ? HudTheme.Parchment : HudTheme.Bad, current.Error ?? GoalNumbers(current));
                    if (current.Error == null && current.Goal.Comparison == ">=")
                        ImGui.ProgressBar(EstateGoals.Fraction(current.State, current.Goal.Comparison, current.Value, current.Goal.Target), new(-1, 7), "");
                }
                DrawNextDevelopment();
                // Free play has no goal, and still needs the next step.
                if (CurrentLoadStep() is { } nextStep) {
                    ImGui.PushTextWrapPos(0);
                    ImGui.TextColored(HudTheme.AmberAccent, "Következő lépés");
                    ImGui.TextUnformatted(nextStep);
                    ImGui.PopTextWrapPos();
                    ImGui.Spacing();
                }
            } else {
                float bottom = Math.Min(minimapTop, toolsTop);
                ImGui.BeginChild("##journal-list", new NVec2(0, Math.Max(126, bottom - ImGui.GetCursorScreenPos().Y - 24)));
                bool guided = world.Tuning[Tune.ForestWorkReach] > 0;
                if (guided) DrawForestYear();
                DrawMissions();
            }
            if (!goal.HasValue && journal.Count == 0) ImGui.TextColored(HudTheme.Muted, "Csend van az erdőben.");
            double now = frameClock.TotalTimeSeconds;
            var draw = ImGui.GetWindowDrawList();
            for (int i = 0; i < (journalOpen ? journal.Count : Math.Min(1, journal.Count)); i++)
            {
                var entry = journal[i];
                var p = ImGui.GetCursorScreenPos();
                // A new entry briefly glows like a card, then settles into the journal.
                float glow = (float)Math.Clamp(1 - (now - entry.Born) / ToastSeconds, 0, 1);
                if (glow > 0)
                    draw.AddRectFilled(p - new NVec2(6, 3), p + new NVec2(ImGui.GetContentRegionAvail().X + 6, ImGui.GetTextLineHeight() * 2.4f),
                        ImGui.ColorConvertFloat4ToU32(HudTheme.AmberAccent with { W = 0.12f * glow }), 8f);
                draw.AddCircleFilled(p + new NVec2(4, ImGui.GetTextLineHeight() * 0.55f), 4f, ImGui.ColorConvertFloat4ToU32(entry.Color));
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 16);
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 290);
                ImGui.BeginGroup();
                ImGui.TextUnformatted(journalOpen || entry.Text.Length <= CollapsedEntry ? entry.Text : entry.Text[..CollapsedEntry] + "… (Erdőnapló)");
                ImGui.PopTextWrapPos();
                if (journalOpen && (entry.When.Length > 0 || entry.Tile >= 0))
                {
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 16);
                    PlainText.Colored(entry.Tile >= 0 ? HudTheme.AmberAccent : HudTheme.Muted,
                        entry.When + (entry.Tile < 0 ? "" : (entry.When.Length > 0 ? " · " : "") + (entry.Act == null ? "megnézem" : entry.Key == "fire" ? "riasztom" : "kijelölöm")));
                }
                ImGui.EndGroup();
                if (entry.Tile >= 0 && ImGui.IsItemHovered())
                {
                    ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                    PlainText.Tooltip((entry.Hint == null ? "" : entry.Hint + "\n") + (entry.Act != null ? entry.Key == "fire" ? "Kattintás: a tűzoltó riasztása." : "Kattintás: kijelölöm." : "Kattintás: a kamera a helyszínre repül."));
                    if (ImGui.IsMouseClicked(ImGuiMouseButton.Left) && entry.Act != null) {
                        entry.Act();
                        journal.RemoveAt(i);
                        break;
                    }
                    if (ImGui.IsMouseClicked(ImGuiMouseButton.Left) && world.TryGetTileCenter(entry.Tile, out var centre))
                        FocusOn(centre, Math.Max(zoom, 30));
                }
                ImGui.Spacing();
            }
            if (journalOpen) ImGui.EndChild();
            EndPanel();
        }

        // ── Tempo ────────────────────────────────────────────────────────────
        private void DrawTimeControl()
        {
            BeginPanel("##tempo", new NVec2(Edge, Height - Edge), new NVec2(0, 1));
            const float Size = 36f;
            if (HudTheme.IconButton("pause", GameIcon.Pause, Size, simulationClock.IsPaused, "Szünet", "Space",
                    "Megállítja az időt. A kamera és a tervezés működik."))
                simulationClock.IsPaused = !simulationClock.IsPaused;
            ImGui.SameLine();
            SpeedButton("speed1", GameIcon.Play, 1, Size, "Normál tempó");
            ImGui.SameLine();
            SpeedButton("speed4", GameIcon.Fast, 4, Size, "Gyorsabb tempó");
            ImGui.SameLine();
            DrawFastSpeedButton(Size);
            ImGui.SameLine();
            DrawSeasonJump(Size);
            ImGui.SameLine(0, 14);
            var (_, season, part, _) = Calendar();
            ImGui.BeginGroup();
            var tempo = world.EffectiveCalendarSpeed != GameSpeed ? $"1× · követett fa ({GameSpeed}×)"
                : ForestTempoMeter.Lagging(world.MeasuredCalendarSpeed, GameSpeed) ? $"{GameSpeed}× · tényleges ~{world.MeasuredCalendarSpeed:0}×" : $"{GameSpeed}×";
            PlainText.Colored(HudTheme.Muted, (simulationClock.IsPaused ? "Szünet" : tempo) + $" · {DateText()}");
            var p = ImGui.GetCursorScreenPos();
            var dl = ImGui.GetWindowDrawList();
            dl.AddRectFilled(p + new NVec2(0, 4), p + new NVec2(110, 9), ImGui.ColorConvertFloat4ToU32(new NVec4(0.17f, 0.21f, 0.18f, 1)), 3f);
            dl.AddRectFilled(p + new NVec2(0, 4), p + new NVec2(110 * part, 9), ImGui.ColorConvertFloat4ToU32(SeasonColours[season]), 3f);
            // Reserve the longest label: the verb dock beside it must not move with the date or the measured speed.
            ImGui.Dummy(new NVec2(ImGui.CalcTextSize("48× · tényleges ~25× · 88. év márc. 28.").X, 12));
            ImGui.EndGroup();
            tempoRight = ImGui.GetWindowPos().X + ImGui.GetWindowSize().X;
            EndPanel();
        }

        private readonly SeasonJump seasonJump = new();

        private void DrawSeasonJump(float size)
        {
            var next = SeasonJump.Next(ForestYearSurvey.Seasons(world), new ForestWorkCalendar(world.Forest.ForestYear).Month);
            ImGui.BeginDisabled(next == null && !seasonJump.Active);
            bool clicked = HudTheme.IconButton("season-jump", GameIcon.Calendar, size, seasonJump.Active, "Ugrás az idényig", null,
                seasonJump.Active ? "A naptár előreszalad. Kattintásra megáll itt."
                : next is { } at ? $"A naptár előreszalad {WorkSeasons.MonthNames[at.Month - 1]} elejéig, akkor nyílik: {at.Work}. Utána visszaáll 1×-re. A gépek közben a megszokott tempójukban dolgoznak." : "Most minden munka idénye nyitva van.");
            ImGui.EndDisabled();
            if (!clicked) return;
            if (seasonJump.Active) seasonJump.Stop(world);
            else { simulationClock.IsPaused = false; seasonJump.Start(world); }
        }

        // ── Verb dock ────────────────────────────────────────────────────────
        private void SyncVerbWithTool()
        {
            var tool = interaction.ActiveTool;
            verb = tool switch
            {
                TerrainEditTool.TimberHaul => Verb.Transport,
                TerrainEditTool.Compartment => verb == Verb.Observe ? Verb.Observe : Verb.Tend,
                TerrainEditTool.PlantForest or TerrainEditTool.ThinForest or TerrainEditTool.TendPlantation => Verb.Tend,
                TerrainEditTool.HarvestForest or TerrainEditTool.SkidTrail or TerrainEditTool.SkidTrailRemove
                    or TerrainEditTool.PlaceStack or TerrainEditTool.RemoveStack => Verb.Produce,
                TerrainEditTool.RailTrack or TerrainEditTool.RailStation or TerrainEditTool.Road or TerrainEditTool.RoadRemove or TerrainEditTool.RoadRepair or TerrainEditTool.RoadMaintenance or TerrainEditTool.PassingPlace or TerrainEditTool.PlaceSawmill or TerrainEditTool.PlaceDepot or TerrainEditTool.PlaceParking or TerrainEditTool.PlaceForestryOffice or TerrainEditTool.PlaceGameFixture or TerrainEditTool.Bulldoze
                    or TerrainEditTool.Raise or TerrainEditTool.Lower or TerrainEditTool.Canal => Verb.Build,
                // Observe and Transport work with the inspect tool and keep their own state.
                _ => verb == Verb.Transport ? Verb.Transport : verb == Verb.Observe || showManagement ? Verb.Observe : Verb.None
            };
        }

        private void ChooseVerb(Verb chosen)
        {
            if (verb == chosen)
            {
                if (chosen == Verb.Observe) showManagement = false;
                if (chosen == Verb.Transport) showVehicles = false;
                verb = Verb.None;
                SelectTool(TerrainEditTool.Inspect);
                return;
            }
            verb = chosen;
            switch (chosen)
            {
                case Verb.Observe: SelectTool(TerrainEditTool.Inspect); showManagement = true; break;
                case Verb.Tend: SelectTool(TerrainEditTool.PlantForest); break;
                case Verb.Produce: SelectTool(TerrainEditTool.HarvestForest); break;
                case Verb.Build: SelectTool(TerrainEditTool.Road); break;
                case Verb.Transport: OpenTransportOverview(); break;
            }
        }

        private void DrawVerbDock()
        {
            SyncVerbWithTool();
            var layout = RuntimeHud.Layout(Width, tempoRight, minimapLeft);
            BeginPanel("##verbs", new NVec2(layout.DockCentre, Height - Edge), new NVec2(0.5f, 1));
            float width = MathF.Floor((layout.DockWidth - ImGui.GetStyle().WindowPadding.X * 2 - ImGui.GetStyle().ItemSpacing.X * 4) / 5);
            bool badges = width >= ImGui.CalcTextSize("Megfigyel").X + 68; // the longest label decides for all five
            void VerbButton(Verb which, GameIcon icon, string label, string key, string tip)
            {
                if (which != Verb.Observe) ImGui.SameLine();
                var size = new NVec2(Math.Max(34, width), 46);
                var p = ImGui.GetCursorScreenPos();
                bool clicked = ImGui.InvisibleButton(label, size);
                var dl = ImGui.GetWindowDrawList();
                bool hovered = ImGui.IsItemHovered();
                HudTheme.ButtonSkin(dl, label, p, p + size, 8, hovered, verb == which, ImGui.IsItemActive());
                bool withLabel = width >= 100;
                GameIcons.Draw(dl, icon, p + new NVec2(withLabel ? 5 : (size.X - 26) / 2, 10), 26, GameIcons.Color(HudTheme.Parchment));
                if (withLabel) dl.AddText(p + new NVec2(34, badges ? 14 : 20), GameIcons.Color(HudTheme.Parchment), label);
                if (badges) {
                    var badge = p + new NVec2(size.X - 28, 12);
                    dl.AddRect(badge, badge + new NVec2(21, 22), GameIcons.Color(HudTheme.Muted with { W = .45f }), 4);
                    dl.AddText(badge + new NVec2(5, 2), GameIcons.Color(HudTheme.Muted), key);
                } else dl.AddText(p + new NVec2(size.X - 16, 2), GameIcons.Color(HudTheme.Muted), key);
                if (hovered) HudTheme.Tooltip(label, key, tip);
                if (clicked) ChooseVerb(which);
            }
            VerbButton(Verb.Observe, GameIcon.Inspect, "Megfigyel", "Q", "Térképrétegek és vizsgálat");
            VerbButton(Verb.Tend, GameIcon.Plant, "Gondoz", "W", "Ültetés, ápolás és gyérítés");
            VerbButton(Verb.Produce, GameIcon.Harvest, "Termel", "E", "Kitermelés, nyomok és sarangok");
            VerbButton(Verb.Build, GameIcon.Road, "Épít", "R", "Utak, üzemek és terep");
            VerbButton(Verb.Transport, GameIcon.Truck, "Szállít", "T", "Fuvarok és járműpark");
            float dockTop = toolsTop = ImGui.GetWindowPos().Y;
            EndPanel();
            if (verb != shownVerb) { shownVerb = verb; verbShownAt = ImGui.GetTime(); }
            if (verb != Verb.None) DrawVerbTools(dockTop, layout);
        }

        private Verb shownVerb;
        private double verbShownAt;

        private void DrawVerbTools(float dockTop, RuntimeHud layout)
        {
            if (TrafficOpen) {
                BeginPanel("##haul-traffic", new NVec2(Width - Edge, dockTop - 8), new NVec2(1,1), 335);
                ImGui.BeginChild("##traffic-scroll", new NVec2(0, Math.Clamp(dockTop - 190, 160, 385)));
                DrawTimberHaulTools();
                ImGui.EndChild();
                EndPanel();
                return;
            }
            // Glide up 10 px and fade in over 240 ms whenever another verb opens its tools.
            float shown = UiMotion.Progress(verbShownAt, UiMotion.Panel);
            ImGui.PushStyleVar(ImGuiStyleVar.Alpha, .15f + .85f * shown);
            float panelWidth = Math.Min(layout.ToolsWidth, verb switch {
                Verb.Build => 1060, Verb.Observe => 690, Verb.Tend => 820, _ => 840
            });
            float centre = Math.Min(layout.DockCentre, layout.ToolsCentre + (layout.ToolsWidth - panelWidth) / 2);
            ImGui.SetNextWindowSizeConstraints(new NVec2(panelWidth, 0), new NVec2(panelWidth, RuntimeHud.ToolsHeight(dockTop, toolbarBottom)));
            BeginPanel("##verb-tools", new NVec2(centre, dockTop - 8 + 10 * (1 - shown)), new NVec2(.5f, 1), panelWidth, scroll: true);
            toolsTop = ImGui.GetWindowPos().Y;
            // With a tool in hand and the pointer on the map, the panel shrinks to that tool's own line and frees the ground behind it.
            bool overPanel = ImGui.IsMouseHoveringRect(ImGui.GetWindowPos(), new NVec2(ImGui.GetWindowPos().X + panelWidth, Height), false);
            if (overPanel || interaction.ActiveTool == TerrainEditTool.Inspect || interaction.ActiveTool != panelTool) { panelTool = interaction.ActiveTool; panelLeftAt = ImGui.GetTime(); }
            bool compact = captureDirectory == null && verb is Verb.Tend or Verb.Produce or Verb.Build &&
                ImGui.GetTime() - panelLeftAt > .8;
            ImGui.PushTextWrapPos(0);
            TitleText(compact && activeToolName != null ? activeToolName : verb switch {
                Verb.Build => "Építés", Verb.Observe => "Megfigyelés", Verb.Tend => "Gondozás",
                Verb.Produce => "Kitermelés", _ => "Szállítás"
            });
            var tool = interaction.ActiveTool;
            if (compact) {
                ImGui.SameLine(0, 24);
                PlainText.Disabled("Vidd ide az egeret a többi eszközhöz.");
                DrawActiveToolOptions();
                ImGui.PopTextWrapPos();
                EndPanel();
                ImGui.PopStyleVar();
                return;
            }
            activeToolName = null;   // the active button below names it
            ImGui.SameLine(0, 24);
            ImGui.Checkbox("Fák elrejtése (H)", ref hideTrees);
            if (tool == TerrainEditTool.TimberHaul) {
                ImGui.SameLine(panelWidth - 160);
                if (ImGui.Button("Járatok áttekintése")) OpenTransportOverview();
            }
            if (verb == Verb.Build) DrawBuildTabs(tool, panelWidth);
            if (tool == TerrainEditTool.Road && buildTab == BuildTab.Roads) {
                void Button(RoadPaving paving, GameIcon icon, string label, string text) =>
                    SurfaceButton(paving, icon, $"{label} · {RoadCosts.Build(paving, world.Tuning):0} eFt", $"{RoadCosts.Name(paving)} · {RoadCosts.Build(paving, world.Tuning):0} eFt/csempe\n{text}");
                const string narrow = "Egy sáv, széles padkával: a szembejövők a padkára húzódva, lassan férnek el. ";
                Button(RoadPaving.Dirt, GameIcon.DirtRoad, "II. földút", narrow + "Esőben a talaj korlátozza.");
                ImGui.SameLine();
                Button(RoadPaving.Macadam, GameIcon.Macadam, "II. makadám", narrow + "Gyorsan romlik, főleg esőben és vizes talajon.");
                if (panelWidth > 540) ImGui.SameLine();
                Button(RoadPaving.NarrowAsphalt, GameIcon.Road, "II. aszfalt", narrow + "Sokáig bírja.");
                ImGui.SameLine();
                Button(RoadPaving.Asphalt, GameIcon.Road, "I. osztályú", "Két sáv középvonallal. Nagy forgalomra, sokáig bírja.");
                ImGui.SameLine();
                Button(RoadPaving.Public, GameIcon.Road, "Közút", "Két széles sáv közép- és szélvonallal, a legszélesebb padkával.");
            }

            int count = verb switch { Verb.Build => buildTab == BuildTab.Terrain ? 4 : 6, Verb.Produce => 5, Verb.Observe => 3, _ => 4 };
            float space = ImGui.GetContentRegionAvail().X;
            float gap = ImGui.GetStyle().ItemSpacing.X;
            int columns = Math.Min(count, Math.Max(1, (int)((space + gap) / (130 + gap))));
            var tile = new NVec2(MathF.Floor((space + gap) / columns - gap), 59);
            int index = 0;
            bool ActionTile(GameIcon? icon, string label, bool active, string tip, string shortcut = null, string closed = null)
            {
                if (index++ % columns != 0) ImGui.SameLine();
                var p = ImGui.GetCursorScreenPos();
                bool click = ImGui.InvisibleButton("##action-" + label, tile);
                bool hover = ImGui.IsItemHovered();
                var dl = ImGui.GetWindowDrawList();
                HudTheme.ButtonSkin(dl, "action-" + label, p, p + tile, 7, hover, active, ImGui.IsItemActive());
                var pos = p + new NVec2((tile.X - 28) * .5f, 5);
                if (icon is {} art) GameIcons.Draw(dl, art, pos, 28, GameIcons.Color(HudTheme.Parchment));
                else RailIcon(pos, 28);
                dl.AddText(p + new NVec2((tile.X - ImGui.CalcTextSize(label).X) * .5f, 36),
                    GameIcons.Color(active ? HudTheme.AmberAccent : HudTheme.Parchment), label);
                if (closed != null) dl.AddRectFilled(p, p + tile, 0x960d1a17, 7);
                if (hover) HudTheme.Tooltip(label, shortcut, closed == null ? tip : closed + "\n" + tip);
                return click;
            }

            void ToolIcon(GameIcon icon, TerrainEditTool which, string title, string key, string tip, string node = null)
            {
                if (tool == which) activeToolName = title;
                if (!ActionTile(icon, title, tool == which, tip, key, world.Locked(node))) return;
                if (world.Opened(node)) SelectTool(which); else OpenDevelopment(node);
            }

            void CompartmentToolButton()
            {
                if (ActionTile(GameIcon.Inspect, "Erdőrészlet", tool == TerrainEditTool.Compartment,
                    "Részlet kiválasztása vagy szabad részlethatár rajzolása a terepen.")) {
                    SelectTool(TerrainEditTool.Compartment);
                    showManagement = false;
                }
            }

            switch (verb)
            {
                case Verb.Observe:
                    if (ActionTile(GameIcon.Environment, "Térképrétegek", showManagement,
                            "Víz, talaj, egészség, állomány és teendők térképe (M).")) showManagement = !showManagement;
                    if (ActionTile(GameIcon.Inspect, "Vizsgálat", interaction.ActiveTool == TerrainEditTool.Inspect,
                            "Bal húzással forgatod a kamerát. A csempe adatait az Infó gomb (I) mutatja.")) SelectTool(TerrainEditTool.Inspect);
                    CompartmentToolButton();
                    break;
                case Verb.Tend:
                    ToolIcon(GameIcon.Plant, TerrainEditTool.PlantForest, "Ültetés", "6", "Kattintással a határolt részletre, húzással téglalapra telepítesz.");
                    ToolIcon(GameIcon.Tend, TerrainEditTool.TendPlantation, "Ápolás", "", "Húzással jelöld ki az ápolandó telepítést. Az idényt és az ápolható kort a szabályprojekt adja.");
                    ToolIcon(GameIcon.Thin, TerrainEditTool.ThinForest, "Gyérítés", "", "Részletre kattintva előnézet a jelölt fákkal, húzással téglalap. Alsó gyérítés a megadott körlaparányig.");
                    CompartmentToolButton();
                    break;
                case Verb.Produce:
                    ToolIcon(GameIcon.Harvest, TerrainEditTool.HarvestForest, "Kitermelés", "7", "Kattintással a teljes erdőrészletet, húzással téglalapot jelölsz ki. A csörlős vonszoló brigádja kidönti a fát és az út melletti rakodóra vonszolja; a processzor rakásra darabolja, nyom mellől a kihordó viszi az útig. A rakodóról teherautó hordja az üzembe.");
                    ToolIcon(GameIcon.SkidTrail, TerrainEditTool.SkidTrail, "Közelítő nyom", "0",
                        "Húzással jelöld ki a nyomot az úttól a vágásig: ezen jár a processzor és a forwarder. Csak keréknyom: használat nélkül benő.");
                    ToolIcon(GameIcon.SkidTrailRemove, TerrainEditTool.SkidTrailRemove, "Nyom törlése", "", "Húzással megszünteti a közelítő nyomot.");
                    ToolIcon(GameIcon.Timber, TerrainEditTool.PlaceStack, "Sarang", "",
                        "Jelölj ki sarangot nyom vagy út mellett. Kitérővel is építhető, akkor a kocsik nem a közúton rakodnak. A Fuvar részletről eszközzel ide irányíthatod a részlet kitermelt fáját.");
                    ToolIcon(GameIcon.TimberRemove, TerrainEditTool.RemoveStack, "Sarang törlése", "", "Üres sarang helyének törlése.");
                    break;
                case Verb.Build when buildTab == BuildTab.Roads:
                    ToolIcon(GameIcon.Road, TerrainEditTool.Road, "Útépítés", "4",
                        "Az erdei út minden munkát szolgál: ültetést, ápolást, kitermelést és szállítást.");
                    ToolIcon(GameIcon.Macadam, TerrainEditTool.PassingPlace, "Kitérő", "", "Húzd végig egyenes földúton vagy makadámon. A szélesítés külön bontható.", DevelopmentTree.Yard);
                    ToolIcon(GameIcon.RoadRemove, TerrainEditTool.RoadRemove, "Útbontás", "5", "Húzd végig a bontandó szakaszon, majd hagyd jóvá a bontást.");
                    ToolIcon(GameIcon.RoadRepair, TerrainEditTool.RoadRepair, "Útjavítás", "9",
                        "Húzással jelöld ki a kopott szakaszt: a hibás csempék újjá válnak. A makadám gyorsabban romlik.");
                    ToolIcon(GameIcon.Calendar, TerrainEditTool.RoadMaintenance, "Fenntartás", "", "Automatikus útfenntartás. Jelöld ki a fenntartandó fuvarút két végpontját.");
                    if (ActionTile(null, "Vasút", tool is TerrainEditTool.RailTrack or TerrainEditTool.RailStation, "Húzd meg a sínpályát, majd építs állomásokat a két végére.", closed: world.Locked(DevelopmentTree.Railway)))
                        if (world.Opened(DevelopmentTree.Railway)) OpenRailway(true); else OpenDevelopment(DevelopmentTree.Railway);
                    break;
                case Verb.Build when buildTab == BuildTab.Terrain:
                    ToolIcon(GameIcon.Raise, TerrainEditTool.Raise, "Emelés", "2", "Kattintással emeli a terepet.");
                    ToolIcon(GameIcon.Lower, TerrainEditTool.Lower, "Süllyesztés", "3", "Kattintással süllyeszti a terepet.");
                    ToolIcon(GameIcon.Canal, TerrainEditTool.Canal, "Csatorna", "", "Húzd a víztől oda, ahová a vizet vezetnéd. A meder végig lejt, így a tócsa leereszthető, a mélyebb terület feltölthető.");
                    ToolIcon(GameIcon.Bulldoze, TerrainEditTool.Bulldoze, "Buldózer", "B",
                        "Húzással jelölj ki területet: azonnal lebontja a fákat (sarangra), utakat, nyomokat, üres sarangokat és erdészetet. A szűrővel választhatsz.");
                    break;
                case Verb.Build:
                    DrawBuildCards(tool);
                    break;
                case Verb.Transport:
                    bool drafting = interaction.ActiveTool == TerrainEditTool.TimberHaul;
                    bool direct = drafting && haulDraft.Order?.Direct == true;
                    if (ActionTile(GameIcon.Truck, "A–B járat", direct,
                            "Sarangról üzembe vagy egy másik sarangra.")) BeginTimberHaul(direct: true);
                    if (ActionTile(GameIcon.Harvest, "Fuvar részletről", drafting && !direct,
                            "Válaszd ki a részletet, a sarangot és a fogadóüzemet.")) BeginTimberHaul();
                    if (ActionTile(GameIcon.Vehicles, "Járműpark", showVehicles,
                            "Gépek és járművek küldése, hazahívása és beszerzése.", "V")) showVehicles = !showVehicles;
                    if (ActionTile(null, "Kisvasút", showRailway, "Kisvasúti járatok és rakomány")) OpenRailway(false);
                    if (interaction.ActiveTool == TerrainEditTool.TimberHaul) DrawTimberHaulTools();
                    else if (world.Logistics != null) DrawTransportOverview();
                    break;
            }
            DrawActiveToolOptions();
            ImGui.PopTextWrapPos();
            EndPanel();
            ImGui.PopStyleVar();
        }

        private bool hideTrees;
        private TerrainEditTool panelTool;
        private string activeToolName;
        private double panelLeftAt;

        private void DrawActiveToolOptions()
        {
            if (interaction.ActiveTool == TerrainEditTool.Compartment || verb is Verb.Tend or Verb.Produce or Verb.Build && interaction.ActiveTool != TerrainEditTool.Inspect)
            {
                ImGui.Separator();
                if (interaction.Pending != null) DrawWorkConfirmation();
                else {
                    DrawToolOptions(interaction.ActiveTool);
                    if (WorldInteractionController.IsForestryTool(interaction.ActiveTool) && !management.Selection.EditingStems)
                        PlainText.Colored(HudTheme.AmberAccent, ForestryScope());
                }
            }
        }

        // ── Estate minimap ───────────────────────────────────────────────────
        private void DrawMinimap()
        {
            if (TrafficOpen) { minimapLeft = minimapTop = float.MaxValue; return; }
            var grid = world.Soils?.Grid;
            if (grid == null) return;
            management.EnsureSurvey(world);
            if (management.Survey == null || management.Survey.Length != grid.Count) return;
            BeginPanel("##minimap", new NVec2(Width - Edge, Height - Edge), new NVec2(1, 1));
            if (!showRailway) {
                ImGui.TextUnformatted("Birtoktérkép");
                ImGui.SameLine(ImGui.GetWindowWidth() - 14 - ImGui.CalcTextSize("M").X);
                ImGui.TextColored(HudTheme.Muted, "M");
            }
            float mapSize = showRailway ? 104f : 176f;
            int cells = Math.Min(48, Math.Max(grid.Columns, grid.Rows));
            var start = ImGui.GetCursorScreenPos();
            ImGui.InvisibleButton("##minimap-area", new NVec2(mapSize, mapSize));
            var dl = ImGui.GetWindowDrawList();
            float cell = mapSize / cells;
            for (int x = 0; x < cells; x++)
                for (int y = 0; y < cells; y++)
                {
                    int id = grid.TileId((int)((x + 0.5f) * grid.Columns / cells), (int)((y + 0.5f) * grid.Rows / cells));
                    dl.AddRectFilled(start + new NVec2(x * cell, y * cell), start + new NVec2((x + 1) * cell, (y + 1) * cell),
                        ImGui.ColorConvertFloat4ToU32(management.MiniColour(id)));
                }
            DrawMinimapNetwork(dl, start, mapSize, grid.Columns, grid.Rows);
            dl.AddRect(start, start + new NVec2(mapSize), ImGui.ColorConvertFloat4ToU32(new NVec4(0.36f, 0.50f, 0.27f, 0.5f)), 4f);
            minimapLeft = ImGui.GetWindowPos().X;
            minimapTop = ImGui.GetWindowPos().Y;
            if (ImGui.IsItemHovered())
            {
                var local = ImGui.GetMousePos() - start;
                int column = Math.Clamp((int)(local.X / mapSize * grid.Columns), 0, grid.Columns - 1);
                int row = Math.Clamp((int)(local.Y / mapSize * grid.Rows), 0, grid.Rows - 1);
                if (ImGui.IsMouseClicked(ImGuiMouseButton.Left) && world.TryGetTileCenter(grid.TileId(column, row), out var centre))
                {
                    FocusOn(centre, zoom);
                }
                // Beside the map: the hint must not cover what it explains.
                ImGui.SetNextWindowPos(new NVec2(minimapLeft - 8, minimapTop), ImGuiCond.Always, new NVec2(1, 0));
                ImGui.SetTooltip("Kattintással a helyszínre ugorhatsz.\nVilágos út · sárga nyom · piros sérült szakasz\nTürkiz kisvasút · arany pont a rakott vonat");
            }
            EndPanel();
        }

        private void DrawMinimapNetwork(ImDrawListPtr dl, NVec2 start, float mapSize, int columns, int rows)
        {
            if (world.Logistics == null) return;
            NVec2 Centre(int tile) => start + mapSize * new NVec2((tile / rows + .5f) / columns, (tile % rows + .5f) / rows);
            dl.PushClipRect(start, start + new NVec2(mapSize), true);
            uint road = GameIcons.Color(HudTheme.Parchment), trail = GameIcons.Color(HudTheme.AmberAccent);
            uint rail = GameIcons.Color(new NVec4(.35f, .9f, .81f, 1)), rim = GameIcons.Color(HudTheme.PanelLight);
            double minimum = world.Tuning[Tune.MinimumServiceCondition];
            void Network(IEnumerable<int> tiles, uint colour, float thickness)
            {
                Span<int> neighbours = stackalloc int[4];
                foreach (int tile in tiles) {
                    NVec2 centre = Centre(tile);
                    uint ink = ForestAccess.Condition(world.Map, tile) < minimum ? GameIcons.Color(HudTheme.Bad) : colour;
                    int count = world.Map.GetNetworkNeighbours(tile, neighbours);
                    if (count == 0) dl.AddCircleFilled(centre, thickness, ink);
                    for (int i = 0; i < count; i++)
                        dl.AddLine(centre, (centre + Centre(neighbours[i])) * .5f, ink, thickness);
                }
            }
            var lines = world.Logistics.AllTracks;
            int total = world.Map.RoadCount + world.Map.SkidTrailCount;
            foreach (var line in lines) total += line.Tiles.Length;
            if (total <= 900) {
                Network(world.Map.RoadTiles, road, 2.5f);
                Network(world.Map.SkidTrailTiles, trail, 1.5f);
                foreach (var line in lines)
                    for (int i = 1; i < line.Tiles.Length; i++)
                        dl.AddLine(Centre(line.Tiles[i - 1]), Centre(line.Tiles[i]), rail, 2);
            } else {
                // Bound the vertex count on dense networks, keeping damaged roads visible at low resolution.
                const int size = 48;
                Span<uint> pixels = stackalloc uint[size * size];
                pixels.Clear();
                int Pixel(int t) => t / rows * size / columns + (t % rows * size / rows) * size;
                uint bad = GameIcons.Color(HudTheme.Bad);
                foreach (var line in lines)
                    foreach (int tile in line.Tiles) pixels[Pixel(tile)] = rail;
                foreach (int tile in world.Map.SkidTrailTiles)
                    if (ForestAccess.Condition(world.Map, tile) < minimum) pixels[Pixel(tile)] = bad;
                    else if (pixels[Pixel(tile)] == 0) pixels[Pixel(tile)] = trail;
                foreach (int tile in world.Map.RoadTiles)
                    if (ForestAccess.Condition(world.Map, tile) < minimum) pixels[Pixel(tile)] = bad;
                    else if (pixels[Pixel(tile)] != bad && pixels[Pixel(tile)] != rail) pixels[Pixel(tile)] = road;
                for (int i = 0; i < pixels.Length; i++) {
                    if (pixels[i] == 0) continue;
                    var corner = start + new NVec2(i % size, i / size) * (mapSize / size);
                    dl.AddRectFilled(corner, corner + new NVec2(mapSize / size), pixels[i]);
                }
            }
            foreach (var line in world.Logistics.Railways) {
                int k = (int)line.Position;
                var p = NVec2.Lerp(Centre(line.Tiles[k]), Centre(line.Tiles[Math.Min(k + 1, line.Tiles.Length - 1)]), (float)(line.Position - k));
                dl.AddCircleFilled(p, 4.5f, rim);
                dl.AddCircleFilled(p, 3, line.Cargo > 0 ? trail : rail);
            }
            dl.PopClipRect();
        }

        // ── Season summary ───────────────────────────────────────────────────
        private EstateYear yearCardShown;

        private void TrackSeason()
        {
            if (world.Environment == null) return;
            // March 1: the estate year closes in the simulation; its balance and this year's frame go into the journal once.
            if (world.YearClosing is { } closing && closing.Opened != yearCardShown) {
                yearCardShown = closing.Opened;
                AddYearCard(closing.Closed, closing.Opened);
                ReviewYear(closing.Closed, closing.Opened);
            }
            var (year, season, _, _) = Calendar();
            int index = year * 4 + season;
            var forest = world.ForestStatistics;
            var now = (forest.TotalTimber, world.DeliveredTimber, forest.AverageHealth);
            if (lastSeason < 0) { lastSeason = index; seasonStart = now; return; }
            if (index == lastSeason) return;
            seasonReport = (now.Item1 - seasonStart.Stock, now.DeliveredTimber - seasonStart.Delivered, now.AverageHealth, season, year);
            seasonStart = now;
            lastSeason = index;
            AddJournal($"Beköszöntött {SeasonArrived[season]}.", SeasonColours[season]);
            if (season == 3) AddFellingPlan();
            // Scripted captures and smoke tests must never stop on a card.
            if (!seasonCards || captureDirectory != null || smokeTestFrameLimit.HasValue || GameSpeed > 16) return;
            seasonCardDue = true;
        }

        // The card stops the game, so it waits until the player has put the tool down.
        private bool seasonCardDue;
        private bool ToolInHand => interaction.ActiveTool != TerrainEditTool.Inspect || management.Selection.Drawing || popupOpen;
        private void ShowDueSeasonCard()
        {
            if (!seasonCardDue || yearReview != null || ToolInHand) return;
            seasonCardDue = false;
            showSeasonCard = true;
            resumeAfterSeasonCard = !simulationClock.IsPaused;
            simulationClock.IsPaused = true;
        }

        private void AddYearCard(EstateYear closed, EstateYear opened)
        {
            double income = (opened.OpeningIncome - closed.OpeningIncome) ?? 0;
            double spent = income - ((opened.OpeningBalance - closed.OpeningBalance) ?? 0);
            double planted = closed.PlantedTiles * world.TileArea / 10000;
            string goals = annualProgress.Count == 0 ? "" : "\nIdei célok: " + string.Join("; ", annualProgress.Select(m => m.Goal.Title));
            AddJournal($"{closed.Year}. erdőév mérlege: bevétel {income:N0} eFt, kiadás {spent:N0} eFt, {HudTheme.Timber(opened.OpeningDeliveries - closed.OpeningDeliveries)} leszállítva, {planted:0.##} ha telepítve." +
                $"\nIdei keret: egyenleg {world.Balance:N0} eFt, hitelkeret {world.Tuning[Tune.CreditLimit]:N0} eFt.{goals}" + (ContestAtYearClose(closed.Year).Line is { } standing ? "\n" + standing : ""), HudTheme.AmberAccent);
        }

        // Winter opens felling: one row per connected compartment due for final felling, each marked with one click.
        private void AddFellingPlan()
        {
            var l = world.Logistics;
            if (l == null) return;
            int count = 0, unsurveyed = 0;
            foreach (var parcel in l.Compartments) {
                var due = world.DueWork(parcel);
                var state = world.StateOf(parcel, due);
                if (state == CompartmentState.NeedsSurvey) unsurveyed++;
                if (due.Work != CompartmentWork.Harvest || state != CompartmentState.Due) continue;
                var g = l.GradeEstimate(parcel.Tiles);
                int tile = parcel.Tiles.First();
                AddJournal($"Vágási terv · {l.CompartmentName(parcel.Number)}: fűrészrönk {g.Sawlog.Volume:N0}, papírfa {g.Pulp.Volume:N0}, tűzifa {g.Fuel.Volume:N0} m³.",
                    HudTheme.AmberAccent, tile, "fell:" + parcel.Number, due.Reason, () => world.QueueCompartmentOrder(tile, CompartmentWork.Harvest));
                count++;
            }
            var demand = l.Mills.Where(m => l.YearlyDemand(m) > 0)
                .Select(m => $"{m.Kind.Label()} {Math.Max(0, l.YearlyDemand(m).Value - m.YearReceived):N0} m³").ToList();
            AddJournal((count == 0 ? "Vágási terv: nincs úthoz kötött, esedékes véghasználat." : $"Vágási terv: {count} részlet esedékes, a sorára kattintva kijelölöd.") +
                (unsurveyed == 0 ? "" : $" Felmérésre vár: {unsurveyed} részlet.") +
                (demand.Count == 0 ? "" : $"\nTeljes áron még átveszik: {string.Join(", ", demand)}."), HudTheme.Info);
        }

        private void DrawSeasonCard()
        {
            ShowDueSeasonCard();
            if (!showSeasonCard) return;
            var (stock, delivered, health, season, year) = seasonReport;
            ImGui.SetNextWindowPos(new NVec2(Width * 0.5f, Height * 0.45f), ImGuiCond.Always, new NVec2(0.5f, 0.5f));
            ImGui.SetNextWindowSize(new NVec2(520, 0), ImGuiCond.Always);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 18f);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new NVec2(28, 24));
            ImGui.PushStyleColor(ImGuiCol.WindowBg, HudTheme.Panel with { W = 0.97f });
            ImGui.Begin("##season-card", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings);
            PlainText.Colored(SeasonColours[season], $"{year}. ERDŐÉV");
            TitleText($"Beköszöntött {SeasonArrived[season]}", large: true);
            ImGui.Spacing();
            ImGui.TextColored(HudTheme.Muted, "Az elmúlt évszak");
            Stat("Élőfakészlet", $"{(stock >= 0 ? "+" : "")}{stock:N0} m³", stock >= 0 ? HudTheme.Good : HudTheme.Bad);
            Stat("Leszállított faanyag", HudTheme.Timber(delivered), HudTheme.Parchment);
            Stat("Erdőállapot", $"{health:P0}", health > 0.6f ? HudTheme.Good : HudTheme.AmberAccent);
            ImGui.Spacing();
            PlainText.Colored(HudTheme.Muted, $"{SeasonAdverb[season]} érdemes");
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 460);
            ImGui.TextUnformatted(season switch
            {
                0 => "Ültetni, amíg a talaj nedves; figyelni a tavaszi fagyokra.",
                1 => "Figyelni az aszályt a Megfigyel lencséin; a sűrű állományokat gyéríteni.",
                2 => "Ültetni és gyéríteni: a csemeték ősszel eresztenek gyökeret a legbiztosabban.",
                _ => "Kitermelni és szállítani: lombtalan erdőben kíméletesebb a vágás."
            });
            ImGui.PopTextWrapPos();
            ImGui.Spacing(); ImGui.Spacing();
            if (ImGui.Button($"Tovább: {SeasonNames[season]}", new NVec2(220, 40)))
            {
                showSeasonCard = false;
                if (resumeAfterSeasonCard) simulationClock.IsPaused = false;
            }
            ImGui.SameLine(0, 18);
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 10);
            ImGui.Checkbox("Évszakkártyák", ref seasonCards);
            ImGui.End();
            ImGui.PopStyleColor();
            ImGui.PopStyleVar(2);

            static void Stat(string label, string value, NVec4 colour)
            {
                ImGui.TextUnformatted(label);
                ImGui.SameLine(240);
                PlainText.Colored(colour, value);
            }
        }
    }
}
