using System;
using ForesTycoon.Rules;

namespace ForesTycoon
{
    /// <summary>Running surface of a road: sets the rolling resistance.</summary>
    internal enum RoadSurface : byte { Asphalt, Gravel, Dirt }

    // SI units. Offset is the body height relative to the empty, level ride height.
    internal readonly record struct WheelSuspension(double Ground, double Offset, double Velocity, double Newtons, double Slip);

    /// <summary>A timber truck's physical data (SI units).</summary>
    /// <param name="EmptyMass">Tractor and trailer, kg.</param>
    /// <param name="Power">Engine power at the wheels' disposal, W.</param>
    /// <param name="MaxTractiveForce">Grip-limited pulling force, N.</param>
    /// <param name="DragArea">Drag coefficient × frontal area, m².</param>
    /// <param name="TimberDensity">Fresh round wood, kg per cargo m³.</param>
    /// <param name="FuelPerKilowattHour">Diesel per engine kWh (brake-specific consumption), litres.</param>
    /// <param name="IdleFuelPerHour">Diesel while running without load, litres per hour.</param>
    internal sealed record TruckSpec(float EmptyMass = 16000, float Power = 330000, float MaxTractiveForce = 170000,
        float DragArea = 7.5f, float Drivetrain = 0.9f, float TimberDensity = 800, float FuelPerKilowattHour = 0.235f,
        float IdleFuelPerHour = 2.5f, float Braking = 2.5f)
    {
        internal static TruckSpec Default { get; } = new();
        internal VehicleRuleProgram Rules { get; init; }
        internal VehicleRuleProgram Responses => Rules ?? VehicleRuleProgram.Default;
        internal float StandstillGap { get; init; } = 2;
        internal float FollowingTime { get; init; } = 1.7f;
        internal float FollowingAcceleration { get; init; } = .3f;
        internal float ComfortableBraking { get; init; } = 2;
        internal float LateralAcceleration { get; init; } = 2;
        internal float RollingAsphalt { get; init; } = VehicleDynamics.DefaultRollingAsphalt;
        internal float RollingGravel { get; init; } = VehicleDynamics.DefaultRollingGravel;
        internal float RollingDirt { get; init; } = VehicleDynamics.DefaultRollingDirt;
        internal float RoughnessRolling { get; init; } = VehicleDynamics.DefaultRoughnessRolling;
        internal RigProfile Geometry { get; init; }
        internal RigModelBinding ModelBinding { get; init; }
    }

    /// <summary>
    /// Longitudinal truck dynamics: the engine's tractive force (power-limited, grip-capped) against rolling,
    /// grade and air resistance. A loaded truck therefore slows on a climb until its power just holds the
    /// resistance, and its fuel use follows the work its engine really does.
    /// </summary>
    internal static class VehicleDynamics
    {
        internal const float Gravity = 9.81f, AirDensity = 1.2f;

        internal const float DefaultRollingAsphalt = 0.008f, DefaultRollingGravel = 0.02f, DefaultRollingDirt = 0.04f, DefaultRoughnessRolling = 1.5f;

        /// <summary>The share of the cruising speed a truck dares on a surface in good condition.</summary>
        internal static double SurfacePace(RoadSurface surface) => surface switch {
            RoadSurface.Asphalt => 1.15, RoadSurface.Dirt => .45, _ => .75 };

        internal static float RollingCoefficient(TruckSpec spec, RoadSurface surface, float roughness) =>
            (float)spec.Responses.Evaluate(VehicleResponse.Rolling,
                [(int)surface, roughness, spec.RollingAsphalt, spec.RollingGravel, spec.RollingDirt, spec.RoughnessRolling]);

        internal static float Mass(TruckSpec spec, float cargoCubicMetres) =>
            (float)spec.Responses.Evaluate(VehicleResponse.Mass, [spec.EmptyMass, spec.TimberDensity, cargoCubicMetres]);

        /// <summary>Total driving resistance at speed <paramref name="speed"/> (m/s) on a grade (rise/run, + uphill), N.</summary>
        internal static float Resistance(TruckSpec spec, float mass, float speed, float grade, RoadSurface surface, float roughness)
        {
            float angle = MathF.Atan(grade);
            return (float)spec.Responses.Evaluate(VehicleResponse.Resistance,
                [RollingCoefficient(spec, surface, roughness), mass, speed, MathF.Sin(angle), MathF.Cos(angle), spec.DragArea, Gravity, AirDensity]);
        }

        // A preloaded spring and viscous damper per wheel. Solve the forces at the
        // end of the step so a sharp change of slope cannot excite an unstable bounce.
        internal static WheelSuspension Spring(WheelSuspension? previous, double ground, double preload, double load, double dt)
        {
            double stiffness = preload / .09; // 90 mm of compression at empty weight
            double mass = load / Gravity;
            double damping = .7 * Math.Sqrt(stiffness * mass); // 35% of critical damping
            double equilibrium = (preload - load) / stiffness;
            if (previous is not { } last) return new(ground, Math.Clamp(equilibrium, -.19, .13), 0, load, 0);
            double rise = ground - last.Ground;
            double offset = last.Offset - rise;
            double velocity = (mass * last.Velocity + dt * (preload - load - stiffness * offset) + damping * rise) /
                (mass + dt * (damping + dt * stiffness));
            velocity = Math.Clamp(velocity, -6, 6);
            offset += velocity * dt;
            // Bump stops take the remaining load at the limits of suspension travel.
            double normal = preload - stiffness * offset + damping * (rise / dt - velocity);
            if (offset is < -.19 or > .13) {
                offset = Math.Clamp(offset, -.19, .13);
                velocity = Math.Clamp(rise / dt, -6, 6);
                normal = offset < 0 ? Math.Max(normal, load) : 0;
            }
            return new(ground, offset, velocity, Math.Clamp(normal, 0, 3 * load), 0);
        }

        // Positive slip is drive spin, negative slip is braking on a descent.
        // Equal drive torque does not give equal grip on a lightly loaded wheel.
        internal static double MudSlip(double softness, double normal, double preload, double demand, double weightPerWheel)
        {
            if (softness <= 0) return 0;
            double pressure = Math.Clamp(normal / preload, 0, 3);
            double grip = normal * (.68 - .5 * softness) / (1 + .35 * softness * pressure);
            double pull = weightPerWheel * (demand + .05 * softness * pressure);
            return .40 * softness * Math.Tanh(pull / Math.Max(1, grip));
        }

        // Roughly half the bundle's weight rests on the tail. On soft ground
        // the ends also displace soil. Return the additional drawbar pull in N.
        internal static double SkiddingForce(double timberKg, double softness) =>
            .5 * timberKg * Gravity * (.32 + .35 * Math.Clamp(softness, 0, 1));

        // Diesel for the positive wheel work over the actual distance, additional to machine operating fuel.
        internal static double TractionFuel(TruckSpec spec, float mass, float grade, RoadSurface surface, float condition, double metres, double drag = 0)
        {
            double force = Math.Max(0, drag + Resistance(spec, mass, 0, grade, surface, 1 - Math.Clamp(condition, 0, 1)));
            return force * metres / (3_600_000 * spec.Drivetrain) * spec.FuelPerKilowattHour;
        }

        /// <summary>The authored power/grip response; the integrator only applies the returned force.</summary>
        internal static float AvailableForce(TruckSpec spec, float speed) =>
            (float)spec.Responses.Evaluate(VehicleResponse.Force, [spec.MaxTractiveForce, spec.Power, spec.Drivetrain, speed]);

        /// <summary>Steady speed where full power just balances the resistance (bisection), m/s.</summary>
        internal static float BalanceSpeed(TruckSpec spec, float mass, float grade, RoadSurface surface, float roughness)
        {
            float lo = 0, hi = 60;
            for (int i = 0; i < 40; i++)
            {
                float mid = (lo + hi) * 0.5f;
                if (AvailableForce(spec, mid) > Resistance(spec, mass, mid, grade, surface, roughness)) lo = mid; else hi = mid;
            }
            return lo;
        }

        // A Dijkstra edge has no entry speed or incoming heading. Estimate its steady straight-line time.
        internal static double SegmentTime(TruckSpec spec, double metres, float grade, RoadSurface surface,
            float damage, float cargo, float capacity, double remaining)
        {
            double fill = capacity > 0 ? Math.Clamp(cargo / capacity, 0, 1) : 0;
            double cruise = spec.Responses.Evaluate(VehicleResponse.RouteSpeed, [1.5, grade, fill, 0]);
            double target = spec.Responses.Evaluate(VehicleResponse.TargetSpeed,
                [cruise * SurfacePace(surface), damage, spec.Braking, metres, remaining]);
            float speed = (float)(target * metres);
            float mass = Mass(spec, cargo);
            if (AvailableForce(spec, speed) < Resistance(spec, mass, speed, grade, surface, damage))
                speed = BalanceSpeed(spec, mass, grade, surface, damage);
            return speed > 0 ? Math.Min(1e6, metres / speed) : 1e6;
        }

        internal static double DesiredGap(TruckSpec spec, double speed, double leaderSpeed)
        {
            double divisor = 2 * Math.Sqrt(spec.FollowingAcceleration * Math.Min(spec.Braking, spec.ComfortableBraking));
            if (!(divisor > 0) || !double.IsFinite(divisor)) return double.PositiveInfinity;
            return spec.StandstillGap + Math.Max(0, speed * spec.FollowingTime + speed * (speed - leaderSpeed) / divisor);
        }

        // IDM supplies a speed request only. Step still owns the brakes, traction and fuel.
        internal static double FollowingTarget(TruckSpec spec, double speed, double target, double gap, double leaderSpeed, double dt)
        {
            if (!(gap > 0 && target > 0) || !double.IsFinite(gap) || !double.IsFinite(target)) return 0;
            double ratio = speed / target;
            double need = DesiredGap(spec, speed, leaderSpeed) / gap;
            double acceleration = spec.FollowingAcceleration * (1 - ratio * ratio * ratio * ratio - need * need);
            return double.IsFinite(acceleration) ? Math.Clamp(speed + dt * acceleration, 0, target) : 0;
        }

        /// <summary>One integration step toward <paramref name="target"/> speed; returns the new speed and the fuel burnt.</summary>
        internal static (float Speed, float Fuel) Step(TruckSpec spec, float mass, float speed, float target, float grade,
            RoadSurface surface, float roughness, float dt, float grip = 1)
        {
            float resistance = Resistance(spec, mass, speed, grade, surface, roughness);
            float drive, next;
            if (target > speed)
            {
                // Full throttle: on a steep climb the net force is negative and the truck slows down.
                drive = AvailableForce(spec, speed) * grip;
                next = Math.Max(0, speed + (drive - resistance) / mass * dt);
                if (next > target) { next = target; drive = Math.Clamp(resistance + mass * (next - speed) / dt, 0, drive); }
            }
            else
            {
                // Hold or brake: the engine only covers what the resistance takes; brakes do the rest.
                next = Math.Max(target, speed - spec.Braking * dt);
                float needed = resistance + mass * (next - speed) / dt;
                drive = Math.Clamp(needed, 0, AvailableForce(spec, speed));
            }
            float power = drive * (speed + next) * 0.5f / (spec.Drivetrain * grip);
            float fuel = (float)spec.Responses.Evaluate(VehicleResponse.Fuel, [power, dt, spec.FuelPerKilowattHour, spec.IdleFuelPerHour]);
            return (next, fuel);
        }
    }
}
