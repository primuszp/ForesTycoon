using System;

namespace ForesTycoon.Engine;

/// <summary>
/// Position and speed along a route: gathers speed, slows for what lies ahead and stops exactly before it.
/// Lengths are in the route's own unit; both rates are per second squared.
/// </summary>
public struct RouteMotion
{
    public double Position, Previous, Speed;

    /// <summary>Drawing interpolates from here to the position the coming step reaches.</summary>
    public void Begin() => Previous = Position;

    /// <summary>Puts it somewhere at a standstill.</summary>
    public void Place(double position) { Position = Previous = position; Speed = 0; }

    public readonly double At(float alpha) => Previous + (Position - Previous) * Math.Clamp(alpha, 0f, 1f);

    public static double StoppingDistance(double speed, double braking) => speed * speed / (2 * braking);

    /// <summary>The highest speed that can still be brought down to <paramref name="limit"/> within a distance.</summary>
    public static double SpeedFor(double limit, double distance, double braking) =>
        Math.Sqrt(limit * limit + 2 * braking * Math.Max(0, distance));

    /// <summary>
    /// One step towards the target speed, never further than <paramref name="free"/>, and never so fast that the rest of it
    /// is shorter than the stopping distance. Returns the distance covered; adding it to the position is left to the caller.
    /// </summary>
    public double Step(double target, double free, double acceleration, double braking, double seconds)
    {
        free = Math.Max(0, free);
        double next = Speed < target ? Math.Min(target, Speed + acceleration * seconds) : Math.Max(target, Speed - braking * seconds);
        // The end speed v that leaves v²/2b of the free way after covering (speed + v)/2 · t of it.
        double half = braking * seconds / 2, square = half * half + 2 * braking * (free - Speed * seconds / 2);
        next = Math.Max(0, Math.Min(next, square > 0 ? Math.Sqrt(square) - half : 0));
        double covered = Math.Min(free, (Speed + next) / 2 * seconds);
        Speed = covered >= free ? 0 : next;
        return covered;
    }
}
