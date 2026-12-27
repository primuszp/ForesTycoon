using System;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>Model binding in world units. Changing axle data never stretches a body mesh.</summary>
internal readonly record struct RigAppearance(float BodyScale, float LongScale, float TrackScale, float RadiusScale,
    float TrailerLengthScale = 0, float HitchBias = 0, float FrontLengthBias = 0, float RearLengthBias = 0);

// Coordinates are those of the imported model after the node's rest transform.
internal readonly record struct BodyBounds(Vector3 Min, Vector3 Max)
{
    internal static BodyBounds Empty => new(Vector3.PositiveInfinity, Vector3.NegativeInfinity);
    internal BodyBounds Include(Vector3 p) => new(Vector3.ComponentMin(Min, p), Vector3.ComponentMax(Max, p));
    internal BodyBounds Union(BodyBounds b) => new(Vector3.ComponentMin(Min, b.Min), Vector3.ComponentMax(Max, b.Max));

    internal RigBox Place(Matrix4 frame, float pivot, float scale)
    {
        var local = ((Min + Max) * .5f - Vector3.UnitX * pivot) * scale;
        return new(Vector3.TransformPosition(local, frame), frame.Row0.Xyz, frame.Row1.Xyz, frame.Row2.Xyz, (Max - Min) * (.5f * scale));
    }
}

// One immutable measurement per loaded truck. Never retain mesh data or a graphics context here.
internal sealed record TruckGeometry(BodyBounds Cab, BodyBounds Trailer, BodyBounds Cargo,
    float Width, float Rear, float Wheelbase, float Kingpin, float TrailerAxle, float RoadScale)
{
    internal float WheelTrack { get; init; }
    internal float WheelRadius { get; init; }

    internal RigAppearance Fit(RigModelBinding binding, float scale, float wheelTrack, float wheelRadius)
    {
        var fit = Scales(binding, scale);
        return new(scale, fit.Long, wheelTrack * scale / (float)binding.Track,
            wheelRadius * scale / (float)binding.WheelRadius, fit.Trailer, fit.HitchBias);
    }

    // A graphics-free simulation uses the same articulated layout, expressed in metres.
    internal static readonly TruckGeometry Standard = new(
        new(new(1.56f, -1.65f, 0), new(8.21f, 1.65f, 4.17f)),
        new(new(-8.21f, -1.275f, 0), new(4.07f, 1.275f, 4.08f)), BodyBounds.Empty,
        3.3f, 2.89f, 3.875f, 2.89f, -5.85f, WorldScale.MetresToWorld) { WheelTrack = 2, WheelRadius = .5f };

    internal bool Articulated => Kingpin > TrailerAxle;

    // Keep the installed mesh proportional, including wheels and cargo. A
    // different asset must fit the footprint of the saved vehicle.
    internal float DisplayScale(TruckGeometry saved)
    {
        if (saved == null || saved == this) return RoadScale;
        var source = Cab.Union(Trailer).Union(Cargo);
        var target = saved.Cab.Union(saved.Trailer).Union(saved.Cargo);
        float scale = Math.Min(RoadScale, saved.Width * saved.RoadScale / Width);
        Fit(source.Max.X - Rear, target.Max.X - saved.Rear);
        Fit(Rear - source.Min.X, saved.Rear - target.Min.X);
        return scale;

        void Fit(float extent, float room)
        {
            if (extent > 0 && room > 0) scale = Math.Min(scale, saved.RoadScale * room / extent);
        }
    }
    // Both the wheel animation and the clearance forecast must use the same hitch bias.
    internal (float Long, float Trailer, float HitchBias) Scales(RigModelBinding binding, float scale)
    {
        float longitudinal = Wheelbase * scale / (float)binding.FrontLength;
        return (longitudinal, Articulated ? (Kingpin - TrailerAxle) * scale / (float)binding.TrailerLength : longitudinal,
            Articulated ? (Kingpin - Rear) * scale - (float)binding.Hitch * longitudinal : 0);
    }

    internal int YardBoxes(Depot.YardPose pose, Span<RigBox> boxes, TruckSpec spec = null)
    {
        float scale = RoadScale;
        var frame = Matrix4.CreateRotationZ(pose.Yaw) * Matrix4.CreateTranslation(pose.Position);
        boxes[0] = Cab.Place(frame, Rear, scale);
        if (!Articulated) return 1;
        float offset = (Kingpin - Rear) * scale;
        if (spec?.Geometry?.Trailers is [var joint]) {
            var fit = Scales(spec.ModelBinding ?? GameTuning.Default.Truck.ModelBinding, scale);
            offset = (float)(joint.HitchX * fit.Long + fit.HitchBias);
        }
        var pin = pose.Position + frame.Row0.Xyz * offset;
        var trailer = Matrix4.CreateRotationZ(pose.Yaw + pose.Articulation) * Matrix4.CreateTranslation(pin);
        boxes[1] = Trailer.Place(trailer, Kingpin, scale);
        return 2;
    }
}
