using System;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>
/// The swing of a log hanging from the crane tip: a damped pendulum driven by the tip's own motion. It is worked out from
/// the grip to the asked moment each time, so scrubbing, saves and any frame rate show the same swing. Presentation only.
/// </summary>
internal static class TimberSway
{
    /// <summary>A real crane cycle takes about this long; the swing runs on that clock however fast the game plays it.</summary>
    internal const double CycleSeconds = 24;
    /// <summary>Metres from the log's axis up to the rotator it hangs from.</summary>
    internal const float Hanger = .6f;
    private const float Gravity = 9.81f, Length = 1.4f, Limit = .4f, Step = .1f;

    /// <summary>Lean of the hanging log, radians along the ground axes.</summary>
    /// <param name="tip">Crane tip in metres at an animation phase.</param>
    internal static Vector2 Lean(Func<float, Vector3> tip, float phase, float strength, float damping)
    {
        const float lift = (float)ForwarderLoading.Grip, down = .71f;
        if (strength <= 0 || phase <= lift || phase >= down) return default;
        float seconds = (float)CycleSeconds;
        Vector2 lean = default, speed = default, before = tip(lift).Xy, at = before;
        int steps = Math.Max(1, (int)MathF.Ceiling((phase - lift) * seconds / Step));
        float dt = (phase - lift) * seconds / steps;
        for (int i = 1; i <= steps; i++) {
            Vector2 next = tip(lift + (phase - lift) * i / steps).Xy;
            Vector2 push = (next - 2 * at + before) / (dt * dt);
            speed += (-push / Length - lean * (Gravity / Length) - speed * damping) * dt;
            lean += speed * dt; before = at; at = next;
        }
        // The ground holds the log while it is picked up and steadies it before the jaws open.
        lean *= strength * TimberHandlingPose.Ease((phase - lift) / .05f) * TimberHandlingPose.Ease((down - phase) / .045f);
        return lean.Length > Limit ? lean * (Limit / lean.Length) : lean;
    }

    /// <summary>The turn that leans a hanging body along <paramref name="lean"/>.</summary>
    internal static Matrix4 Turn(Vector2 lean) => lean.LengthSquared < 1e-10f ? Matrix4.Identity
        : Matrix4.CreateFromAxisAngle(new Vector3(lean.Y, -lean.X, 0).Normalized(), lean.Length);

    /// <summary>The held log after leaning about the rotator.</summary>
    internal static TimberHandlingPose Hang(TimberHandlingPose grip, Vector2 lean)
    {
        if (lean == default) return grip;
        var turn = Turn(lean); var hanger = Vector3.UnitZ * (Hanger * TimberHandlingPose.Scale);
        return grip with { Contact = grip.Contact + hanger + Vector3.TransformVector(-hanger, turn), Axis = Vector3.TransformVector(grip.Axis, turn).Normalized() };
    }
}
