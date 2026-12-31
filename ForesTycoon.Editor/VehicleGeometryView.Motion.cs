using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;
using ImGuiNET;
using OpenTK.Mathematics;
using Vec2 = System.Numerics.Vector2;

namespace ForesTycoon.Editor;

/// <summary>
/// Watching a motion under the edited rules: the game's own simulation and renderer show the vehicle, the numbers that
/// shape the motion stand beside it, and the same moment under the rules in force can run next to it.
/// </summary>
internal sealed partial class VehicleGeometryView
{
    /// <summary>One picture: a trial under one set of rules. Rules are compiled again only when something besides the numbers changed.</summary>
    private sealed class MotionPicture : IDisposable
    {
        private readonly MotionTrialRenderer renderer = new();
        private MotionRules rules;
        private string rulesKey;
        internal MotionTrial Trial { get; private set; }
        internal string Key { get; private set; }
        internal string Error { get; private set; }
        internal string Model { get; private set; }
        internal bool OutOfReach => renderer.CraneOutOfReach;
        internal IntPtr Texture => renderer.Texture;

        internal void Build(string key, int kind, TrialMotion motion, bool loaded, RuleProject project)
        {
            Key = key; Error = null;
            double time = Trial?.Kind == kind && Trial.Motion == motion ? Trial.Time : 0;
            Trial?.Dispose(); Trial = null;
            try {
                var tuning = GameTuning.FromOverrides(project.Tuning);
                var bare = project.Clone(); bare.Tuning.Clear(); bare.World = null;
                string next = bare.ToJson();
                if (rules == null || next != rulesKey) { rules?.Dispose(); rules = null; rules = new(bare); rulesKey = next; }
                Trial = new(kind, motion, rules, loaded, tuning);
                Model = MotionModel(kind, motion, Trial.World.Presentation);
                Trial.Seek(time);
            } catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.IO.InvalidDataException) { Error = ex.Message; }
        }

        internal void Render(Vector2i pixels, Vector3 focus, float yaw, float tilt, float half) => renderer.Render(Trial, pixels, focus, yaw, tilt, half);
        public void Dispose() { Trial?.Dispose(); rules?.Dispose(); renderer.Dispose(); Trial = null; rules = null; }
    }

    private static readonly float[] MotionRates = { .125f, .25f, 1, 4 };
    private MotionPicture edited, applied;
    private TrialMotion motion;
    private bool motionLoaded = true, motionPlaying = true, motionCompare, motionScrubbing;
    private int motionRate = 2;
    private float motionYaw = -.785f, motionTilt = 1.05f, motionHalf = 4.5f;
    private double motionPending, motionCarry;
    private Vector3? motionFocus;
    private string motionWanted;
    private GameTuning motionInForce;

    internal MotionTrial MotionForTest => edited?.Trial;
    internal void SelectMotionForTest(int kind, TrialMotion chosen) { geometryPreviewKind = kind; geometryTab = GeometryMotionTab; motion = chosen; }
    internal void CompareMotionForTest(bool compare) => motionCompare = compare;

    public void Dispose() { edited?.Dispose(); applied?.Dispose(); edited = applied = null; }

    /// <summary>The numbers that shape a motion, most telling first; every one is the same tunable its own page edits.</summary>
    internal static Tune[] MotionNumbers(int kind, TrialMotion motion)
    {
        if (motion is TrialMotion.Following or TrialMotion.Braking or TrialMotion.SingleTrack or TrialMotion.PassingPlace
            or TrialMotion.BlockedExit or TrialMotion.MixedConvoy or TrialMotion.Breakdown or TrialMotion.Crossing)
            return [Tune.StandstillGap, Tune.FollowingTime, Tune.FollowingAcceleration, Tune.ComfortableBraking, Tune.Braking, Tune.Power];
        bool driving = motion is TrialMotion.Curve or TrialMotion.SCurve or TrialMotion.Slope or TrialMotion.Meeting or TrialMotion.Parking;
        Tune[] sway = { Tune.TimberSway, Tune.TimberSwayDamping };
        return (kind, driving) switch {
            (MotionTrial.FireEngine, _) => [Tune.FireTruckSpeed, Tune.FireTruckWater],
            (MotionTrial.Car, _) => [Tune.ForesterSpeed],
            (MotionTrial.Skidder, false) => [Tune.SkidderHandling, Tune.SkidderCapacity, Tune.SkidderRope],
            (MotionTrial.Skidder, true) => [Tune.SkidderCapacity, Tune.ForwarderSpeed, Tune.ForwarderLoadedSpeed, Tune.TimberDensity, Tune.ForwarderMaxSteer],
            (MotionTrial.Tipper, _) => [Tune.Power, Tune.MaxTractiveForce, Tune.EmptyMass, Tune.Braking],
            (MotionTrial.Dozer, _) => [],
            (MotionTrial.Truck, true) when motion == TrialMotion.Slope => new[] { Tune.Power, Tune.MaxTractiveForce, Tune.Braking, Tune.EmptyMass, Tune.TimberDensity, Tune.TruckMaxSteer },
            (MotionTrial.Truck, true) => new[] { Tune.LateralAcceleration, Tune.TruckMaxSteer, Tune.TruckSteerRate, Tune.TruckWheelbase, Tune.TruckTrailerLength, Tune.TruckTrailerMaxAngle, Tune.Power, Tune.Braking },
            (MotionTrial.Truck, false) => sway,
            (MotionTrial.Forwarder, true) => new[] { Tune.ForwarderMaxSteer, Tune.ForwarderSteerRate, Tune.ForwarderFrontLength, Tune.ForwarderRearLength, Tune.ForwarderSpeed, Tune.ForwarderLoadedSpeed },
            (MotionTrial.Forwarder, false) => sway.Prepend(motion == TrialMotion.Loading ? Tune.ForwarderLoadRate : Tune.ForwarderUnloadRate).ToArray(),
            (MotionTrial.Harvester, true) => new[] { Tune.ProcessorMaxSteer, Tune.ProcessorSteerRate, Tune.ProcessorFrontLength, Tune.ProcessorRearLength, Tune.HarvesterSpeed },
            (MotionTrial.Harvester, false) when motion == TrialMotion.Felling => new[] { Tune.ProcessorCutTime, Tune.FellingRate },
            (MotionTrial.Harvester, false) => sway.Prepend(Tune.ProcessorUnloadRate).ToArray(),
            _ => new[] { Tune.TrainLoadedSpeed, Tune.TrainEmptySpeed, Tune.TrainAcceleration, Tune.TrainBraking, Tune.TrainCapacity } };
    }

    private void DrawMotionTrial(GameWorld world)
    {
        var motions = MotionTrial.Motions(Kind);
        if (!motions.Contains(motion)) motion = motions[0];
        DrawMotionChoices(motions);
        RefreshMotion(world);
        float height = Math.Max(420, ImGui.GetContentRegionAvail().Y), side = Math.Clamp(ImGui.GetContentRegionAvail().X * .3f, 290, 400);
        ImGui.BeginChild("motion-stage", new Vec2(Math.Max(240, ImGui.GetContentRegionAvail().X - side - ImGui.GetStyle().ItemSpacing.X), height), ImGuiChildFlags.Borders,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        if (edited.Trial is { } trial) {
            AdvanceMotion(trial);
            const float timeline = 118;
            DrawMotionPictures(trial, Math.Max(200, ImGui.GetContentRegionAvail().Y - timeline - ImGui.GetStyle().ItemSpacing.Y));
            DrawMotionTimeline(trial, timeline);
        } else { ImGui.PushTextWrapPos(); EditorStyle.Text(HudTheme.Bad, edited.Error ?? "A próba még nem futott le."); ImGui.PopTextWrapPos(); }
        ImGui.EndChild(); ImGui.SameLine();
        ImGui.BeginChild("motion-numbers", new Vec2(0, height), ImGuiChildFlags.Borders);
        DrawMotionReadout();
        ImGui.EndChild();
    }

    private void DrawMotionChoices(TrialMotion[] motions)
    {
        if (motions.Length > 6) {
            ImGui.SetNextItemWidth(250);
            if (ImGui.BeginCombo("##motion", MotionTrial.Name(motion))) {
                foreach (var choice in motions)
                    if (ImGui.Selectable(MotionTrial.Name(choice), motion == choice)) motion = choice;
                ImGui.EndCombo();
            }
        } else for (int i = 0; i < motions.Length; i++) {
            if (i > 0) ImGui.SameLine(0, 4);
            if (ImGui.RadioButton(MotionTrial.Name(motions[i]) + "##motion", motion == motions[i])) motion = motions[i];
        }
        if (Kind is not (MotionTrial.Car or MotionTrial.Dozer or MotionTrial.Tipper) &&
            motion is not (TrialMotion.Loading or TrialMotion.Unloading or TrialMotion.Felling or TrialMotion.Parking or TrialMotion.Bulk or TrialMotion.Tank)) {
            ImGui.SameLine(0, 18); ImGui.Checkbox("Rakottan", ref motionLoaded);
        }
        ImGui.SameLine(0, 18); ImGui.Checkbox("Összevetés az érvényes szabályokkal", ref motionCompare);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Mellette ugyanaz a pillanat a játékban most futó, még nem módosított szabályokkal.");
    }

    /// <summary>Rebuilds a picture when its rules or motion changed; an edit waits until the slider rests.</summary>
    private void RefreshMotion(GameWorld world)
    {
        edited ??= new();
        bool loaded = motion is TrialMotion.Bulk or TrialMotion.Tank || motionLoaded;
        string situation = $"{Kind}|{motion}|{loaded}|";
        string revision = context.Revision() ?? string.Join(';', context.Tuning.Capture().OrderBy(p => p.Key).Select(p => p.Key + "=" + p.Value));
        bool other = edited.Key?.StartsWith(situation, StringComparison.Ordinal) != true;
        if (motionWanted != situation + revision) { motionWanted = situation + revision; motionPending = other ? 0 : .3; }
        if (ImGui.IsAnyItemActive() && !motionScrubbing && !other) motionPending = Math.Max(motionPending, .3);
        else motionPending -= ImGui.GetIO().DeltaTime;
        if (edited.Key != motionWanted && motionPending <= 0) {
            var project = context.Draft();
            if (project == null) { project = world.RuleProjectDocument; project.Tuning = context.Tuning.Capture(); }
            edited.Build(motionWanted, Kind, motion, loaded, project);
            if (other) motionFocus = null;
        }
        if (!motionCompare) return;
        applied ??= new();
        if (applied.Key != situation || motionInForce != world.Tuning) {
            motionInForce = world.Tuning;
            applied.Build(situation, Kind, motion, loaded, world.RuleProjectDocument);
        }
        if (edited.Trial != null && applied.Trial != null) applied.Trial.Seek(edited.Trial.Time);
    }

    private void AdvanceMotion(MotionTrial trial)
    {
        if (motionPlaying && !motionScrubbing) {
            motionCarry += Math.Min(.1, ImGui.GetIO().DeltaTime) * MotionRates[motionRate];
            double whole = Math.Floor(motionCarry / MotionTrial.Step) * MotionTrial.Step;
            motionCarry -= whole;
            if (whole > 0) {
                if (trial.Time >= trial.Duration) SeekMotion(0);
                else { trial.Advance(whole); if (motionCompare) applied?.Trial?.Advance(whole); }
            }
        }
        var focus = trial.Focus;
        float follow = 1 - MathF.Exp(-ImGui.GetIO().DeltaTime * 6);
        motionFocus = motionFocus is { } at && (at - focus).LengthSquared < 100 ? Vector3.Lerp(at, focus, motionScrubbing ? 1 : follow) : focus;
    }

    private void SeekMotion(double time)
    {
        edited.Trial.Seek(time);
        if (motionCompare) applied?.Trial?.Seek(time);
    }

    private void DrawMotionPictures(MotionTrial trial, float height)
    {
        bool both = motionCompare && applied?.Trial != null;
        float gap = 6, width = both ? (ImGui.GetContentRegionAvail().X - gap) * .5f : ImGui.GetContentRegionAvail().X;
        void Picture(MotionPicture picture, string caption, Vector3 focus) {
            var at = ImGui.GetCursorScreenPos(); var area = new Vec2(width, height);
            picture.Render(new((int)area.X, (int)area.Y), focus, motionYaw, motionTilt, motionHalf);
            ImGui.Image(picture.Texture, area, new Vec2(0, 1), new Vec2(1, 0));
            ImGui.SetCursorScreenPos(at); ImGui.InvisibleButton("motion-orbit" + caption, area);
            var io = ImGui.GetIO();
            if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0)) {
                motionYaw += io.MouseDelta.X * .008f; motionTilt = Math.Clamp(motionTilt - io.MouseDelta.Y * .006f, .15f, 1.5f);
            }
            if (ImGui.IsItemHovered()) {
                if (io.MouseWheel != 0) motionHalf = Math.Clamp(motionHalf * MathF.Exp(-io.MouseWheel * .12f), 1.2f, 16);
                if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) { motionYaw = -.785f; motionTilt = 1.05f; motionHalf = 4.5f; }
                if (!ImGui.IsItemActive()) ImGui.SetTooltip("Húzás: körbeforgatás · görgő: nagyítás · dupla kattintás: alaphelyzet");
            }
            if (both) ImGui.GetWindowDrawList().AddText(at + new Vec2(8, 6), EditorStyle.TextBright, caption);
        }
        Picture(edited, "Szerkesztett szabályok", motionFocus ?? trial.Focus);
        if (!both) return;
        ImGui.SameLine(0, gap); Picture(applied, "Érvényes szabályok", applied.Trial.Focus);
    }

    private void DrawMotionTimeline(MotionTrial trial, float height)
    {
        if (TrialIconButton("motion-restart", 0)) { SeekMotion(0); motionPlaying = true; }
        ImGui.SameLine(0, 6);
        if (TrialIconButton("motion-play", motionPlaying ? 2 : 1)) motionPlaying = !motionPlaying;
        ImGui.SameLine(0, 10); ImGui.SetNextItemWidth(74); ImGui.Combo("##motion-rate", ref motionRate, "×1/8\0×1/4\0×1\0×4\0");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("×1: ahogy a játékban, normál sebességnél látszik.");
        ImGui.SameLine(0, 14); ImGui.AlignTextToFramePadding(); EditorStyle.Text(HudTheme.Parchment, $"{trial.Time:F1} / {trial.Duration:F1} s");
        bool steering = trial.Steering.Count > 1;
        if (steering) {
            int now = Math.Clamp((int)Math.Round(trial.Time / MotionTrial.Step), 0, trial.Steering.Count - 1);
            string angle = trial.Rig?.Profile.Steering switch {
                SteeringGeometry.Articulated => "csuklószög", SteeringGeometry.Tracked => "fordulás", _ => "kormányszög" };
            ImGui.SameLine(0, 14);
            EditorStyle.Text(HudTheme.Muted, $"{angle} {trial.Steering[now]:F1}° · legfeljebb {trial.SteeringLimit:F0}°");
        }
        var at = ImGui.GetCursorScreenPos(); var size = new Vec2(ImGui.GetContentRegionAvail().X, Math.Max(40, height - ImGui.GetFrameHeightWithSpacing() - 6));
        ImGui.InvisibleButton("motion-scrub", size);
        motionScrubbing = ImGui.IsItemActive();
        if (motionScrubbing) SeekMotion(Math.Clamp((ImGui.GetMousePos().X - at.X) / size.X, 0, 1) * trial.Duration);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Kattintás vagy húzás: ugrás a mozdulat egy pillanatára.");
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + size, EditorStyle.Canvas, 4);
        float X(double time) => at.X + (float)(time / trial.Duration) * size.X;
        if (steering) {
            float middle = at.Y + size.Y * .5f, unit = size.Y * .42f / (float)Math.Max(1, trial.SteeringLimit);
            draw.AddLine(new Vec2(at.X, middle), new Vec2(at.X + size.X, middle), EditorStyle.GridMajor);
            foreach (int sign in new[] { -1, 1 })
                draw.AddLine(new Vec2(at.X, middle + sign * (float)trial.SteeringLimit * unit), new Vec2(at.X + size.X, middle + sign * (float)trial.SteeringLimit * unit), EditorStyle.Fade(EditorStyle.Selection, .35f));
            int stride = Math.Max(1, trial.Steering.Count / Math.Max(60, (int)size.X));
            for (int i = stride; i < trial.Steering.Count; i += stride)
                draw.AddLine(new Vec2(X((i - stride) * MotionTrial.Step), middle - trial.Steering[i - stride] * unit),
                    new Vec2(X(i * MotionTrial.Step), middle - trial.Steering[i] * unit), EditorStyle.U(GeometryColours[0]), 1.5f);
        }
        foreach (var warning in trial.Warnings) draw.AddLine(new Vec2(X(warning.Time), at.Y), new Vec2(X(warning.Time), at.Y + size.Y), EditorStyle.U(HudTheme.AmberAccent), 2);
        draw.AddLine(new Vec2(X(trial.Time), at.Y), new Vec2(X(trial.Time), at.Y + size.Y), EditorStyle.TextBright, 1.5f);
    }

    private static void TrafficReadout(MotionTrial trial, string title)
    {
        EditorStyle.Section(title);
        ImGui.PushTextWrapPos();
        void Truck(Vehicle truck) {
            string speed = truck.TransitArrived ? "megérkezett" : truck.Broken ? "lerobbant" :
                $"{truck.CurrentSpeed * truck.MetresPerTile * 3.6:F1} km/h";
            EditorStyle.Text(HudTheme.Parchment, $"{truck.Id}. jármű · {speed}");
            if (truck.Leader is { } lead)
                EditorStyle.Text(HudTheme.Muted, $"Szabad rés {lead.Gap:F1} m · kívánt {lead.DesiredGap:F1} m");
            if (!truck.TransitArrived && truck.TrafficReason != null) {
                string obstacle = truck.BlockingVehicle >= 0 ? $" · {truck.BlockingVehicle}. jármű" : "";
                EditorStyle.Text(HudTheme.AmberAccent, $"{truck.TrafficReason}{obstacle} · várakozás {truck.TrafficWait:F1} s");
            }
        }
        Truck(trial.Driver);
        if (trial.Other != null) Truck(trial.Other);
        ImGui.PopTextWrapPos();
    }

    private void DrawMotionReadout()
    {
        var trial = edited.Trial;
        if (trial != null) {
            EditorStyle.Section("A próba modellje");
            ImGui.PushTextWrapPos();
            EditorStyle.Text(HudTheme.Muted, edited.Model);
            if (motionCompare && applied?.Trial != null && applied.Model != edited.Model)
                EditorStyle.Text(HudTheme.Muted, "Érvényes modell: " + applied.Model);
            ImGui.PopTextWrapPos();
            if (trial.Driver != null) {
                TrafficReadout(trial, motionCompare ? "Szerkesztett szabályok" : "Forgalom");
                if (motionCompare && applied?.Trial != null) TrafficReadout(applied.Trial, "Érvényes szabályok");
            }
        }
        if (Kind != MotionTrial.Dozer) EditorStyle.Section("Ami ezt a mozgást alakítja");
        foreach (var key in MotionNumbers(Kind, motion)) {
            var spec = GameTuning.Spec(key);
            GeometryNumber(spec.Id, spec.Name, "A módosítás a próbában azonnal látszik, a játékba az Alkalmazás viszi át.", (float)Math.Max(.01, spec.Default / 100));
        }
        if (Kind == MotionTrial.Truck && motion is TrialMotion.Loading or TrialMotion.Unloading) {
            ImGui.PushTextWrapPos();
            EditorStyle.Text(HudTheme.Muted, "A rakodás idejét a teherautó rakodási szabálygráfja adja; fent, a „Munkaciklus és szabályok” sorban nyílik meg.");
            ImGui.PopTextWrapPos();
        }
        EditorStyle.Section("Mire figyelj");
        ImGui.PushTextWrapPos();
        if (trial != null)
            foreach (var (time, text) in trial.Warnings) {
                EditorStyle.Text(HudTheme.AmberAccent, $"{time:F1} s · {text}");
                if (ImGui.IsItemClicked()) { SeekMotion(time); motionPlaying = false; }
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Kattintás: ugrás erre a pillanatra.");
            }
        if (edited.OutOfReach) EditorStyle.Text(HudTheme.AmberAccent, "A daru most nem éri el a rönköt: a modell gémje rövid ehhez a távolsághoz.");
        if (trial != null && trial.Warnings.Count == 0 && !edited.OutOfReach) EditorStyle.Text(HudTheme.Good, "Nincs gond ezzel a mozgással.");
        if (motionCompare && applied?.Error is { } problem) EditorStyle.Text(HudTheme.Bad, "Érvényes szabályok: " + problem);
        ImGui.PopTextWrapPos();
    }
}
