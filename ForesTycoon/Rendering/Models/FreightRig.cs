using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenTK.Mathematics;
using ForesTycoon.Models;

namespace ForesTycoon;

/// <summary>
/// The rig of a contract lorry: the tractor of every rig with the trailer its goods need. The load and the parts that move with it
/// are drawn from the trailer's own model, so it fills and empties at the stands, and the tipper tips.
/// </summary>
internal sealed class FreightRig : IDisposable
{
    internal readonly TexturedTruckModel Truck;
    private readonly AnimatedModelRenderer renderer;
    private readonly AnimatedGlbModel.Pose pose;
    private readonly Matrix4 frame;
    private readonly bool[] still;
    private readonly int[] cargo, tipping;
    private readonly bool tips;
    private static readonly Matrix4 Hidden = Matrix4.CreateScale(0);

    /// <summary>The model file of the trailer for an order.</summary>
    internal static string Trailer(IndustryFreight order) => order.Cargo switch {
        IndustrySupply.Coal => "semi-tipper", IndustrySupply.Kaolin => "semi-tipper-kaolin", IndustrySupply.Chemicals => "semi-tank",
        IndustrySupply.Export when order.Paper => "semi-paper",
        // shortcut: crews and building material travel on the flat trailer, give them a small lorry when rigid contract lorries exist.
        _ => "semi-flat" };

    /// <summary>Null when the installation lacks a part of the rig.</summary>
    internal static FreightRig Load(TruckParts parts, string trailer)
    {
        string path = "Assets/Models/" + trailer + ".glb";
        if (parts.Cab == null || !File.Exists(ContentFiles.Find(path))) return null;
        return (parts with { Trailer = path }).LoadEmpty() is var (model, frame) ? new(model, AnimatedGlbModel.Load(ContentFiles.Find(path)), frame) : null;
    }

    private FreightRig(AnimatedGlbModel truck, AnimatedGlbModel trailer, Matrix4 frame)
    {
        Truck = new TexturedTruckModel(truck);
        this.frame = frame;
        renderer = new AnimatedModelRenderer(trailer) { Crafted = true };
        pose = trailer.CreatePose();
        tips = trailer.Clips.ContainsKey("tip");
        int[] Named(params string[] names) => Enumerable.Range(0, trailer.Nodes.Length).Where(n => names.Any(name => trailer.Nodes[n].Name?.StartsWith(name, StringComparison.Ordinal) == true)).ToArray();
        cargo = Named("cargo_");
        tipping = Named("bulk", "slope", "pour", "spray");
        still = Array.ConvertAll(trailer.Nodes, n => !TruckParts.Moves(n.Name));
    }

    /// <param name="bed">The trailer's frame, as the logs of a timber rig use it.</param>
    internal void DrawLoad(Matrix4 bed, TruckLoad load, GraphicsSettings settings)
    {
        float left = load.Amount > 0 ? Math.Clamp(load.Fill * load.Capacity / load.Amount, 0, 1) : 0;
        bool pours = tips && load.State == VehicleTransportState.Unloading && load.Amount > 0;
        if (!tips && left <= 0) return;
        pose.Evaluate(pours ? "tip" : null, pours ? (1 - left) * VehicleSystem.FreightTransferSeconds : 0);
        for (int n = 0; n < still.Length; n++) if (still[n]) pose.World[n] = Hidden;
        if (!pours) {
            foreach (int n in tipping) pose.World[n] = Hidden;
            for (int k = (int)MathF.Ceiling(left * cargo.Length); k < cargo.Length; k++) pose.World[cargo[k]] = Hidden;
        }
        renderer.Draw(pose, frame * bed, settings, sourceMaterial: true);
    }

    public void Dispose() { Truck.Dispose(); renderer.Dispose(); }
}
