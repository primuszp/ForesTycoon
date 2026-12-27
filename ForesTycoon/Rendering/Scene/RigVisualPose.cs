using System;
using OpenTK.Mathematics;

namespace ForesTycoon;

internal sealed class RigVisualPose
{
    private readonly SuspensionPose suspension;
    internal RigProfile Profile { get; }
    internal RigAppearance Appearance { get; }
    internal RigUnitPose[] Units { get; }
    internal PlanPoint[] Hitches { get; }
    internal RigWheelPose[] Wheels { get; }

    internal RigVisualPose(VehicleKinematics rig, RigAppearance appearance, RigUnitPose? tractor = null)
    {
        Profile = rig.Profile;
        Appearance = appearance;
        suspension = rig.SprungBody();
        Units = new RigUnitPose[rig.Units.Count];
        Hitches = new PlanPoint[Math.Max(0, Units.Length - 1)];
        var lead = tractor ?? rig.Units[0];
        Units[0] = new(lead.Axle * Engine.WorldScale.MetresToWorld, lead.Yaw);
        int start = 1;
        if (rig.Profile.Steering == SteeringGeometry.Articulated) {
            Hitches[0] = Units[0].Axle - PlanPoint.Forward(Units[0].Yaw) *
                (rig.Profile.FrontLength * appearance.LongScale + appearance.FrontLengthBias);
            Units[1] = new(Hitches[0] - PlanPoint.Forward(rig.Units[1].Yaw) *
                (rig.Profile.RearLength * appearance.LongScale + appearance.RearLengthBias), rig.Units[1].Yaw);
            start++;
        }
        for (int i = 0; i < rig.Profile.Trailers.Length; i++) {
            int j = start + i; var trailer = rig.Profile.Trailers[i];
            Hitches[j - 1] = Units[j - 1].Axle + PlanPoint.Forward(Units[j - 1].Yaw) *
                (trailer.HitchX * appearance.LongScale + (i == 0 ? appearance.HitchBias : 0));
            float scale = i == rig.Profile.Trailers.Length - 1 && appearance.TrailerLengthScale > 0 ? appearance.TrailerLengthScale : appearance.LongScale;
            double yaw = rig.Units[j].Yaw;
            Units[j] = new(Hitches[j - 1] - PlanPoint.Forward(yaw) * (trailer.Length * scale), yaw);
        }
        Wheels = rig.Wheels(fit: appearance);
        for (int i = 0; i < Wheels.Length; i++) {
            var axle = rig.Profile.Axles[i / 2]; var unit = Units[axle.Unit];
            Wheels[i] = Wheels[i] with { Yaw = Wheels[i].Yaw + unit.Yaw - rig.Units[axle.Unit].Yaw, Position = unit.Axle + PlanPoint.Forward(unit.Yaw) * (axle.X * appearance.LongScale) +
                PlanPoint.Left(unit.Yaw) * ((Wheels[i].Left ? 1 : -1) * axle.Track * .5 * appearance.TrackScale) };
        }
    }

    private const float Metre = Engine.WorldScale.MetresToWorld;
    internal static readonly RigAppearance MetreScale = new(Metre, Metre, Metre, Metre);

    internal static (Matrix4 Body, RigVisualPose Pose) ServiceFrames(ServiceCar car, Vector3 at, Vector3 direction,
        Func<float, float, float> height, float alpha = 1)
    {
        var axle = car.RearAxle(at, direction);
        var rig = car.VisualRide(alpha) ?? new VehicleKinematics(car.Profile, axle.Axle, axle.Yaw);
        var (body, pose) = ChassisFrames(rig, height, axle);
        // Fire engine axles are not symmetric about its model origin.
        float shift = (float)(car.RearAxleOffset - .5 * car.Profile.FrontLength) * Metre;
        return (Matrix4.CreateTranslation(shift, 0, 0) * body, pose);
    }

    internal static (Matrix4 Body, RigVisualPose Pose) ChassisFrames(VehicleKinematics rig, Func<float, float, float> height, RigUnitPose? axle = null)
    {
        var pose = new RigVisualPose(rig, MetreScale, tractor: axle);
        var (body, _) = pose.MachineFrames(rig.Profile, Vector3.Zero, height);
        return (body, pose);
    }

    internal Func<float, float, float> Surface;
    // Keep each authored hub, including the third trailer axle on a two-axle physics bogie.
    internal Matrix4 ModelWheel(Vector3 hub, int unit, float radius, double animation)
    {
        var point = new PlanPoint(hub.X, hub.Y);
        int nearest = 0;
        double best = double.PositiveInfinity;
        for (int i = 0; i < Wheels.Length; i++) {
            if (Profile.Axles[i / 2].Unit != unit) continue;
            var delta = point - Wheels[i].Position;
            double distance = delta.Dot(delta);
            if (distance < best) { best = distance; nearest = i; }
        }
        var wheel = Wheels[nearest] with { Position = point };
        float ground = Surface(hub.X, hub.Y);
        return Matrix4.CreateRotationY((float)(wheel.Roll * animation)) * WheelContact(wheel, radius, ground, Surface);
    }

    internal Matrix4[] WheelFrames { get; private set; }

    internal static Matrix4 WheelContact(RigWheelPose w, float radius, float ground, Func<float, float, float> height)
    {
        float x = (float)w.Position.X, y = (float)w.Position.Y;
        Vector2 f = new((float)Math.Cos(w.Yaw), (float)Math.Sin(w.Yaw));
        float Grade(Vector2 d) {
            var shift = d * (.5f * radius);
            return (height(x + shift.X, y + shift.Y) - height(x - shift.X, y - shift.Y)) / radius;
        }
        float along = Grade(f), across = Grade(new(-f.Y, f.X));
        float rise = radius * MathF.Sqrt(1 + along * along + across * across);
        return RigUnitPose.Support(w.Yaw, along, across, new(x, y, ground + rise));
    }

    // Sample the rendered road/trail at each tyre, including the curved estate. Bogies
    // support the frame at their mean height but never average the individual hubs.
    internal (Matrix4 Front, Matrix4 Rear) MachineFrames(RigProfile profile, Vector3 pivot, Func<float, float, float> height)
    {
        Surface = height;
        WheelFrames = new Matrix4[Wheels.Length];
        bool articulated = profile.Steering == SteeringGeometry.Articulated;
        Span<float> level = stackalloc float[2], bank = stackalloc float[2];
        Span<int> count = stackalloc int[2];
        level.Clear(); bank.Clear(); count.Clear();
        for (int i = 0; i < Wheels.Length; i++) {
            var w = Wheels[i];
            var axle = profile.Axles[i / 2];
            int group = profile.SupportGroup(axle);
            float x = (float)w.Position.X, y = (float)w.Position.Y;
            float z = height(x, y), radius = (float)axle.Radius * Appearance.RadiusScale;
            WheelFrames[i] = WheelContact(w, radius, z, height);
            level[group] += z;
            bank[group] += (w.Left ? 2 : -2) * z / ((float)axle.Track * Appearance.TrackScale);
            count[group]++;
        }
        for (int j = 0; j < 2; j++) {
            level[j] /= count[j];
            bank[j] /= count[j];
        }
        if (!articulated) {
            float span = (float)profile.FrontLength * Appearance.LongScale;
            var at = Units[0].Axle;
            if (profile.Steering == SteeringGeometry.Axle) at += PlanPoint.Forward(Units[0].Yaw) * (.5 * span);
            var body = RigUnitPose.Support(Units[0].Yaw, (level[0] - level[1]) / span, (bank[0] + bank[1]) * .5f,
                new((float)at.X, (float)at.Y, (level[0] + level[1]) * .5f));
            return suspension.Apply(body, body, Vector3.Zero, Appearance.BodyScale);
        }
        float front = (float)(Units[0].Axle - Hitches[0]).Length;
        float rear = (float)(Units[1].Axle - Hitches[0]).Length;
        float grade = (level[0] - level[1]) / Math.Max(.01f, front + rear);
        Vector3 joint = new((float)Hitches[0].X, (float)Hitches[0].Y, level[0] - grade * front + pivot.Z);
        Matrix4 Frame(int unit, float tilt) => Matrix4.CreateTranslation(-pivot) * RigUnitPose.Support(Units[unit].Yaw, grade, tilt, joint);
        return suspension.Apply(Frame(0, bank[0]), Frame(1, bank[1]), pivot, Appearance.BodyScale);
    }
}
