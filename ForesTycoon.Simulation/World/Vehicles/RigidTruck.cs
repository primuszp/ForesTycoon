using System;

namespace ForesTycoon;

/// <summary>The kinds of timber truck. The first two are the same articulated rig, with and without its own crane.</summary>
internal enum TruckKind : byte { Crane, Semi, Old, CraneRear }

/// <summary>A timber truck without a trailer: its own load, body, axles and engine on top of the fleet's shared rules.</summary>
internal sealed record RigidTruck(float Capacity, TruckGeometry Body, RigProfile Profile, float EmptyMass, float Power, float Traction)
{
    private const float M = Engine.WorldScale.MetresToWorld;

    // Measured on truck-old.glb and truck-crane-rear.glb, metres; the crane's cabin stands out behind the frame.
    private static readonly RigidTruck old = new(6,
        new(new(new(-3.75f, -1.47f, 0), new(4.45f, 1.47f, 2.96f)), BodyBounds.Empty, new(new(-3.75f, -1.07f, 1.39f), new(1.15f, 1.07f, 3.31f)),
            2.94f, -.68f, 4.04f, 0, 0, M) { WheelTrack = 1.98f, WheelRadius = .61f },
        new(SteeringGeometry.Axle, 4.04, 0, .66, .8, [new("truck.rear.0", 0, 0, 1.98, .61), new("truck.front", 0, 4.04, 1.98, .61, true)], []),
        5500, 110000, 55000);
    private static readonly RigidTruck craneRear = new(12,
        new(new(new(-6.15f, -1.56f, 0), new(5.14f, 1.56f, 3.68f)), BodyBounds.Empty, new(new(-3.6f, -1.11f, 1.14f), new(1.7f, 1.11f, 3.16f)),
            3.12f, -2.4f, 6.08f, 0, 0, M) { WheelTrack = 2.08f, WheelRadius = .56f },
        new(SteeringGeometry.Axle, 6.08, 0, .74, .8, [new("truck.rear.0", 0, 1.4, 1.88, .56), new("truck.rear.1", 0, 0, 1.88, .56), new("truck.rear.2", 0, -1.4, 1.88, .56),
            new("truck.front", 0, 6.08, 2.08, .56, true)], []),
        14500, 260000, 130000);

    internal static RigidTruck Of(TruckKind kind) => kind switch { TruckKind.Old => old, TruckKind.CraneRear => craneRear, _ => null };

    internal TruckSpec Fit(TruckSpec fleet) => fleet with { EmptyMass = EmptyMass, Power = Power, MaxTractiveForce = Traction, Geometry = Profile,
        ModelBinding = new(Body.Wheelbase, 0, Body.WheelTrack, Body.WheelRadius) };
}
