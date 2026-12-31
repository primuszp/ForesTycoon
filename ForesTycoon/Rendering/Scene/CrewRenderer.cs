using System;
using System.Collections.Generic;
using System.IO;
using ForesTycoon.Models;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>The people of the skidders: figures whose motion follows the task, the place and the time the simulation publishes.</summary>
internal sealed class CrewRenderer : IDisposable
{
    private const float Metre = WorldScale.MetresToWorld, BlendSeconds = .2f, TurnSpeed = 7;
    /// <summary>A figure lower than this many pixels is left out.</summary>
    private const float SmallestPixels = 12, Height = 1.8f;
    private static readonly Matrix4 Axis = Matrix4.CreateRotationX(MathF.PI / 2);
    // Metres a second the legs of each gait were made for: the clip runs by the way covered, so no foot slides.
    private static readonly Dictionary<string, double> Pace = new() { ["walk"] = 1.435, ["walk-saw"] = 1.26, ["haul"] = .822 };

    private sealed record Figure(AnimatedGlbModel Model, AnimatedModelRenderer Renderer, AnimatedGlbModel.Pose Pose, int Hand);
    private sealed class Look
    {
        internal string Clip, Before;
        internal double Time, BeforeTime, Since, Walked, Seen = double.NaN, Yaw;
        internal PlanPoint At;
    }

    private readonly Figure[] figures = new Figure[3];
    private readonly Dictionary<(int Machine, CrewRole Role), Look> looks = new();
    private bool tried;

    internal static string FileOf(CrewRole role) => role == CrewRole.Choker ? "man-choker.glb" : "man-faller.glb";

    /// <summary>What a figure does for a task, and whether it goes round. Standing or on the way is told by <paramref name="moving"/>.</summary>
    internal static (string Clip, bool Loop) ClipOf(CrewRole role, CrewTask task, bool moving = true) => task switch {
        CrewTask.Walk when moving => (role == CrewRole.Choker ? "walk" : "walk-saw", true),
        CrewTask.HaulRope when moving => ("haul", true),
        CrewTask.Fell => ("fell", true),
        CrewTask.Limb => ("limb", false),
        CrewTask.Choke => ("choke", false),
        CrewTask.Unhook => ("unhook", false),
        CrewTask.Buck => ("buck", false),
        _ => ("idle", true)
    };

    private Figure Load(CrewRole role)
    {
        if (!tried) {
            tried = true;
            foreach (var r in new[] { CrewRole.Faller, CrewRole.Choker }) {
                string path = ContentFiles.Find("Assets/Models/" + FileOf(r));
                if (!File.Exists(path)) continue;   // the work goes on without the figures
                try {
                    var model = AnimatedGlbModel.Load(path);
                    figures[(int)r] = new(model, new AnimatedModelRenderer(model), model.CreatePose(), Array.FindIndex(model.Nodes, n => n.Name == "handR"));
                } catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException) { System.Diagnostics.Trace.WriteLine($"Skipping figure {path}: {e.Message}"); }
            }
            figures[(int)CrewRole.Bucker] = figures[(int)CrewRole.Faller];
        }
        return figures[(int)role];
    }

    /// <summary>Draws the people of one machine. Returns where the choker's right hand is while it holds the rope, in metres.</summary>
    internal Vector3? Draw(Terrain terrain, ForestMachine machine, GraphicsSettings settings, float alpha, double seconds)
    {
        if (!machine.Crew.Presentation.Published) return null;
        seconds *= machine.Tuning[Tune.VehicleTimeScale];   // the people's own clock
        var (from, to, amount) = machine.Crew.Presentation.At(alpha);
        Vector3? hand = null;
        for (int i = 0; i < to.People.Length; i++) {
            var now = to.People[i];
            if (now.Task == CrewTask.Aboard || Load((CrewRole)i) is not { } figure) { looks.Remove((machine.Id, (CrewRole)i)); continue; }
            var before = from.People[i].Task == CrewTask.Aboard ? now : from.People[i];
            var at = before.At + (now.At - before.At) * amount;
            double time = before.Task == now.Task && before.Time <= now.Time ? before.Time + (now.Time - before.Time) * amount : now.Time;
            if (!looks.TryGetValue((machine.Id, (CrewRole)i), out var look)) looks[(machine.Id, (CrewRole)i)] = look = new() { At = at, Yaw = now.Yaw, Seen = seconds, Time = i * 1.7 };
            double passed = Math.Clamp(seconds - look.Seen, 0, .5);
            if (passed > 0 || look.Clip == null) Advance(look, (CrewRole)i, now, at, time, passed, seconds);
            look.Seen = seconds;
            float x = (float)at.X * Metre, y = (float)at.Y * Metre;
            if (!terrain.TryGetVisualDrivingSurface(x, y, out float z)) continue;
            var foot = new Vector3(x, y, z);
            bool holds = i == (int)CrewRole.Choker && now.Task is CrewTask.HaulRope or CrewTask.Choke;
            if (!holds && (!RenderDevice.ObjectVisible(foot + Vector3.UnitZ * (.9f * Metre), 1.3f * Metre) || Pixels(foot) < SmallestPixels)) continue;
            var clip = figure.Model.Clips[look.Clip]; var old = look.Before != null && figure.Model.Clips.ContainsKey(look.Before) ? look.Before : null;
            float blend = old == null ? 1 : (float)Math.Clamp((seconds - look.Since) / BlendSeconds, 0, 1);
            if (blend < 1) figure.Pose.Evaluate(old, look.BeforeTime, look.Clip, look.Time, blend); else figure.Pose.Evaluate(look.Clip, look.Time);
            var place = Matrix4.CreateRotationZ((float)look.Yaw) * Matrix4.CreateScale(Metre) * Matrix4.CreateTranslation(foot);
            figure.Renderer.Draw(figure.Pose, Axis * place, settings, sourceMaterial: true);
            if (holds && figure.Hand >= 0) hand = (figure.Pose.World[figure.Hand] * Axis * place).Row3.Xyz / Metre + new Vector3(0, 0, .02f);
        }
        return hand;
    }

    private void Advance(Look look, CrewRole role, CrewPose now, PlanPoint at, double time, double passed, double seconds)
    {
        double way = (at - look.At).Length;
        look.At = at;
        var (clip, loop) = ClipOf(role, now.Task, way > .15 * passed);
        if (clip != look.Clip && figures[(int)role].Model.Clips.ContainsKey(clip)) {
            (look.Before, look.BeforeTime, look.Since) = (look.Clip, look.Time, seconds);
            look.Clip = clip; look.Walked = 0;
        }
        double length = figures[(int)role].Model.Clips[look.Clip].Duration;
        if (Pace.TryGetValue(look.Clip, out double pace)) { look.Walked += way; look.Time = look.Walked / pace; }
        else if (look.Clip == "idle") look.Time += passed;
        // Each stroke of a felling cut is one round of the clip; the others end where the task does.
        else look.Time = loop ? time : Math.Min(time, length - .001);
        double turn = VehicleKinematics.Wrap(now.Yaw - look.Yaw);
        look.Yaw += Math.Clamp(turn, -TurnSpeed * passed, TurnSpeed * passed);
    }

    // The height of a standing figure on the screen.
    private static float Pixels(Vector3 foot)
    {
        if (RenderDevice.Visuals?.ShadowPass == true) return SmallestPixels;
        float Y(Vector3 p) { var c = new Vector4(p, 1) * RenderDevice.ViewProjection; return c.Y / Math.Max(1e-5f, c.W); }
        return Math.Abs(Y(foot + Vector3.UnitZ * (Height * Metre)) - Y(foot)) * .5f * RenderDevice.ViewportHeight;
    }

    internal void Keep(List<ForestMachine> machines)
    {
        if (looks.Count == 0) return;
        foreach (var key in new List<(int Machine, CrewRole)>(looks.Keys)) if (!machines.Exists(m => m.Id == key.Machine)) looks.Remove(key);
    }

    public void Dispose()
    {
        figures[(int)CrewRole.Faller]?.Renderer.Dispose(); figures[(int)CrewRole.Choker]?.Renderer.Dispose();
        Array.Clear(figures); looks.Clear(); tried = false;
    }
}
