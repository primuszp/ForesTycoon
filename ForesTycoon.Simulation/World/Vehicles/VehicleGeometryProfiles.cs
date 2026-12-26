using System;
using System.Collections.Generic;

namespace ForesTycoon;

/// <summary>What a model depicts, in physical metres. The renderer maps these onto the mesh, so a profile equal to its
/// binding puts every axle exactly under the model's own wheels; the simulation never reads it.</summary>
internal sealed record RigModelBinding(double FrontLength, double RearLength, double Track, double WheelRadius, double Hitch = 0, double TrailerLength = 0);

internal static class VehicleGeometryProfiles
{
    internal static RigModelBinding TruckBinding(GameTuning tuning) => new(tuning[Tune.TruckModelWheelbase], 0, tuning[Tune.TruckModelTrack],
        tuning[Tune.TruckModelWheelRadius], tuning[Tune.TruckModelHitch], tuning[Tune.TruckModelTrailerLength]);
    internal static RigModelBinding MachineBinding(GameTuning tuning, ForestMachineKind kind)
    {
        bool forwarder = kind == ForestMachineKind.Forwarder;
        double V(Tune f, Tune p) => tuning[forwarder ? f : p];
        return new(V(Tune.ForwarderModelFrontLength, Tune.ProcessorModelFrontLength), V(Tune.ForwarderModelRearLength, Tune.ProcessorModelRearLength),
            V(Tune.ForwarderModelTrack, Tune.ProcessorModelTrack), V(Tune.ForwarderModelWheelRadius, Tune.ProcessorModelWheelRadius));
    }

    internal static readonly RigProfile Forester = Chassis(2.7, 1.64, .431);
    internal static readonly RigProfile FireEngine = Chassis(5.31, 2.26, .528);

    // Blade and track centres, then the three axle centres of dump_truck_001.
    internal static readonly RigProfile Dozer = new(SteeringGeometry.Tracked, 3.6, 0, 1, 1.4,
        [new("track.front", 0, 1.8, 2.2, .5), new("track.rear", 0, -1.8, 2.2, .5)], []);
    internal static readonly RigProfile Tipper = new(SteeringGeometry.Axle, 4.9, 0, .68, .85,
        [new("wheel_f", 0, 4.9, 2.16, .6, true), new("wheel_r.0", 0, .63, 2.02, .6), new("wheel_r.1", 0, -.63, 2.02, .6)], []);

    private static RigProfile Chassis(double length, double track, double radius) =>
        new(SteeringGeometry.Axle, length, 0, .61, .8,
            [new("wheel_f", 0, length, track, radius, true), new("wheel_r", 0, 0, track, radius)], []);

    private const double Degrees = Math.PI / 180;
    internal static RigProfile Truck(GameTuning tuning)
    {
        double V(Tune key) => tuning[key];
        var axles = new List<RigAxle>(); var trailers = new List<RigTrailer>();
        double track = V(Tune.TruckTrack), radius = V(Tune.TruckWheelRadius);
        Group(axles, "truck.rear", 0, 0, (int)Math.Round(V(Tune.TruckRearAxles)), V(Tune.TruckAxleSpacing), track, radius);
        axles.Add(new("truck.front", 0, V(Tune.TruckWheelbase), track, radius, true));
        int layout = (int)Math.Round(V(Tune.TruckTrailerLayout));
        if (layout != 0) {
            int unit = 1;
            double hitch = V(Tune.TruckHitchOffset), max = V(Tune.TruckTrailerMaxAngle) * Degrees;
            if (layout == 2) {
                // A turntable drawbar trailer is two passive constraints, not a long semi-trailer.
                trailers.Add(new(hitch, V(Tune.TruckDrawbarLength), max));
                axles.Add(new("trailer.turntable", unit++, 0, track, radius)); hitch = 0;
            }
            trailers.Add(new(hitch, V(Tune.TruckTrailerLength), max));
            Group(axles, "trailer.rear", unit, 0, (int)Math.Round(V(Tune.TruckTrailerAxles)), V(Tune.TruckTrailerAxleSpacing), track, radius);
        }
        ConfigureTrailerAxles(axles, trailers.Count);
        return new(SteeringGeometry.Axle, V(Tune.TruckWheelbase), 0, V(Tune.TruckMaxSteer) * Degrees,
            V(Tune.TruckSteerRate) * Degrees, axles.ToArray(), trailers.ToArray());
    }

    // Older checkpoints store the former fixed-axle flags. Apply the same
    // rule to their private copies, preserving the drawbar's two passive joints.
    internal static void ConfigureTrailerAxles(IList<RigAxle> axles, int joints)
    {
        if (joints != 1) return;
        for (int i = 0; i < axles.Count; i++)
            if (axles[i] is { Unit: 1, Steered: false } axle)
                axles[i] = axle with { Steered = true };
    }

    /// <summary>A skidder is the forwarder's rig with the tractor's two axles in front; its rear unit is the dragged load.</summary>
    internal static RigProfile Machine(GameTuning tuning, ForestMachineKind kind, bool skidder = false)
    {
        bool forwarder = kind == ForestMachineKind.Forwarder;
        double V(Tune f, Tune p) => tuning[forwarder ? f : p];
        var axles = new List<RigAxle>();
        double track = V(Tune.ForwarderTrack, Tune.ProcessorTrack), radius = V(Tune.ForwarderWheelRadius, Tune.ProcessorWheelRadius);
        double spacing = V(Tune.ForwarderAxleSpacing, Tune.ProcessorAxleSpacing);
        if (!forwarder && tuning[Tune.ProcessorSteeringModel] < .5) {
            double length = tuning[Tune.ProcessorWheelbase];
            Group(axles, "rear", 0, 0, (int)Math.Round(tuning[Tune.ProcessorRearAxles]), spacing, track, radius);
            int count = Math.Clamp((int)Math.Round(tuning[Tune.ProcessorFrontAxles]), 1, 3);
            for (int i = 0; i < count; i++) axles.Add(new("front." + i, 0, length + (i - (count - 1) * .5) * spacing, track, radius, true));
            return new(SteeringGeometry.Axle, length, 0, tuning[Tune.ProcessorMaxSteer] * Degrees,
                tuning[Tune.ProcessorSteerRate] * Degrees, axles.ToArray(), []);
        }
        if (skidder) {
            // tractor_001 has a larger tyre and a narrower track on its rear axle.
            axles.Add(new("front.0", 0, -1.247, 2.006, .931));
            axles.Add(new("front.1", 0, 1.247, 2.202, .719, true));
        } else Group(axles, "front", 0, 0, (int)Math.Round(V(Tune.ForwarderFrontAxles, Tune.ProcessorFrontAxles)), spacing, track, radius);
        Group(axles, "rear", 1, 0, (int)Math.Round(V(Tune.ForwarderRearAxles, Tune.ProcessorRearAxles)), spacing, track, radius);
        return new(SteeringGeometry.Articulated, V(Tune.ForwarderFrontLength, Tune.ProcessorFrontLength),
            V(Tune.ForwarderRearLength, Tune.ProcessorRearLength), V(Tune.ForwarderMaxSteer, Tune.ProcessorMaxSteer) * Degrees,
            V(Tune.ForwarderSteerRate, Tune.ProcessorSteerRate) * Degrees, axles.ToArray(), []);
    }

    private static void Group(List<RigAxle> axles, string name, int unit, double centre, int count, double spacing, double track, double radius)
    {
        count = Math.Clamp(count, 1, 3);
        for (int i = 0; i < count; i++) axles.Add(new(name + "." + i, unit, centre + (i - (count - 1) * .5) * spacing, track, radius));
    }
}
