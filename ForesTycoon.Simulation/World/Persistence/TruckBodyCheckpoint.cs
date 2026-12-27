using System;

namespace ForesTycoon;

// Optional bounds represent an absent trailer/load without serialising infinities.
internal sealed record TruckBodyCheckpoint(TruckBodyCheckpoint.Bounds Cab, TruckBodyCheckpoint.Bounds Trailer,
    TruckBodyCheckpoint.Bounds Cargo, float Width, float Rear, float Wheelbase, float Kingpin,
    float TrailerAxle, float RoadScale, float WheelTrack, float WheelRadius)
{
    internal sealed record Bounds(CheckpointPosition Min, CheckpointPosition Max)
    {
        internal static Bounds From(BodyBounds b) => b == BodyBounds.Empty ? null : new(new(b.Min), new(b.Max));

        internal BodyBounds Restore()
        {
            Min.Validate(); Max.Validate();
            var size = Max.Vector - Min.Vector;
            CheckpointGuard.Require(size.X > 0 && size.Y > 0 && size.Z > 0 &&
                Min.Vector.Length < 1000 && Max.Vector.Length < 1000, "truck body bounds");
            return new(Min.Vector, Max.Vector);
        }
    }

    internal static TruckBodyCheckpoint From(TruckGeometry model) => model == TruckGeometry.Standard ? null :
        new(Bounds.From(model.Cab), Bounds.From(model.Trailer), Bounds.From(model.Cargo), model.Width,
            model.Rear, model.Wheelbase, model.Kingpin, model.TrailerAxle, model.RoadScale, model.WheelTrack, model.WheelRadius);

    internal TruckGeometry Restore()
    {
        CheckpointGuard.Require(Cab != null && Width is > 0 and < 1000 && Wheelbase is > 0 and < 1000 &&
            Math.Abs(Rear) < 1000 && Math.Abs(Kingpin) < 1000 && Math.Abs(TrailerAxle) < 1000 &&
            (Kingpin > TrailerAxle) == (Trailer != null) && RoadScale is > 0 and < 1000 &&
            WheelTrack is >= 0 and < 1000 && WheelRadius is >= 0 and < 1000, "truck model dimensions");
        return new(Cab.Restore(), Trailer?.Restore() ?? BodyBounds.Empty, Cargo?.Restore() ?? BodyBounds.Empty,
            Width, Rear, Wheelbase, Kingpin, TrailerAxle, RoadScale) { WheelTrack = WheelTrack, WheelRadius = WheelRadius };
    }
}
