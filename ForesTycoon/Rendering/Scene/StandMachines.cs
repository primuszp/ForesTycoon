using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ForesTycoon.Models;
using ForesTycoon.Rules;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>What stands at a receiving lane: the weighbridge, and at its goods stand the pit under a tipper, the filling arm of a tanker, and the forklift or loader that serves the lorry there.</summary>
internal sealed class StandMachines : IDisposable
{
    /// <summary>Metres in the stand's frame: X the way the lorry drives, the plant at -Y. One that drives turns to the lorry and comes from Y to Side.</summary>
    private readonly record struct Place(string File, float X, float Y, float Side = 0, float Step = 0);
    private static readonly Place Pit = new("tip-pit", -9, 0), Arm = new("tank-loader", 0, -2.6f), Forklift = new("forklift", -4.5f, -7, -3.5f, 2.6f);

    private static Place[] At(ForestIndustry kind) => kind switch {
        // Its forklift works between the pit and the arm.
        ForestIndustry.PaperMill => [Pit, Arm, new("forklift-clamp", -4.1f, -7, -3.2f)],
        ForestIndustry.PowerPlant => [Pit],
        ForestIndustry.CoalMine => [new("loading-chute", 0, 0)],
        ForestIndustry.KaolinPit => [new("loader-bucket", -3, -9, -5.2f, 2)],
        ForestIndustry.ChemicalWorks => [Arm],
        ForestIndustry.Sawmill or ForestIndustry.TimberMerchant => [Forklift],
        ForestIndustry.PrintWorks => [Forklift with { File = "forklift-clamp", Side = -3.2f }],
        _ => [] };

    private static bool Serves(string file, IndustrySupply cargo) => file switch {
        "tank-loader" => cargo == IndustrySupply.Chemicals, "loader-bucket" => cargo == IndustrySupply.Kaolin,
        _ => cargo is IndustrySupply.Export or IndustrySupply.ConstructionMaterials };

    private readonly Dictionary<string, (AnimatedGlbModel.Pose Pose, AnimatedModelRenderer Renderer)?> models = new();
    private readonly Dictionary<int, Vehicle> served = new();

    internal void Draw(Terrain terrain, ForestryLogistics logistics, GraphicsSettings settings)
    {
        DrawWeighbridges(terrain, logistics, settings);
        served.Clear();
        if (logistics.Vehicles != null) foreach (var v in logistics.Vehicles.Vehicles)
            if (v.Freight != null && v.LocalCargo) served[v.TransportState == VehicleTransportState.Loading ? v.Route[0] : v.Route[^1]] = v;
        foreach (var mill in logistics.Mills) {
            if (mill.Lane == null || mill.Works is { Operational: false }) continue;
            var places = At(mill.Kind);
            if (places.Length == 0) continue;
            var stand = TimberFrames.Stand(terrain.Map, mill, goods: true);
            if (!RenderDevice.ObjectVisible(stand.Row3.Xyz, 17 * WorldScale.MetresToWorld)) continue;
            served.TryGetValue(TimberFrames.StandTile(terrain.Map, mill, goods: true), out var lorry);
            foreach (var place in places) {
                if (Load(place.File) is not var (pose, renderer)) continue;
                var at = Pose(pose, place, lorry != null && Serves(place.File, lorry.Freight.Cargo) ? lorry : null);
                renderer.Draw(pose, Matrix4.CreateRotationX(MathF.PI / 2) * at * stand, settings, sourceMaterial: true);
            }
        }
    }

    /// <summary>The weighbridges set flush in the receiving lanes. The light is red while a lorry stands on the deck.</summary>
    private void DrawWeighbridges(Terrain terrain, ForestryLogistics logistics, GraphicsSettings settings)
    {
        foreach (var mill in logistics.Mills) {
            if (mill.Lane == null || mill.Works is { Operational: false } || mill.Kind is ForestIndustry.EstateSawmill or ForestIndustry.TimberMerchant or ForestIndustry.PrintWorks) continue;
            var place = Matrix4.CreateTranslation(1.2f, 0, -.31f) * TimberFrames.Stand(terrain.Map, mill);
            if (!RenderDevice.ObjectVisible(place.Row3.Xyz, 14 * WorldScale.MetresToWorld)) continue;
            if (Load("weighbridge") is not var (pose, renderer)) return;
            int stand = TimberFrames.StandTile(terrain.Map, mill);
            bool taken = logistics.Vehicles?.Vehicles.Any(v => {
                if (v.TransportState is not (VehicleTransportState.Loading or VehicleTransportState.Unloading)) return false;
                v.GetSegment(v.RoutePosition, out int from, out int to, out float fraction);
                return (fraction < .5f ? from : to) == stand;
            }) == true;
            pose.Evaluate("weigh", taken ? 0 : 7.9);
            renderer.Draw(pose, Matrix4.CreateRotationX(MathF.PI / 2) * place, settings, sourceMaterial: true);
        }
    }

    private static Matrix4 Pose(AnimatedGlbModel.Pose pose, Place place, Vehicle lorry)
    {
        const int trips = 4; // as many as the seconds of a stand leave time for: in, set down, back, take up
        float done = lorry?.TransferProgress ?? 0;
        if (place.Side == 0) {
            bool moves = place.File == "tank-loader";
            pose.Evaluate(moves ? "work" : null, moves ? done * VehicleSystem.FreightTransferSeconds * .999 : 0);
            return Matrix4.CreateTranslation(place.X, place.Y, 0);
        }
        bool loading = lorry?.TransportState == VehicleTransportState.Loading;
        int trip = Math.Min(trips - 1, (int)(done * trips));
        float t = lorry == null ? 0 : done * trips - trip;
        float y = place.Y + (place.Side - place.Y) * (t < .3f ? MathHelper.Clamp(t / .3f, 0, 1) : t < .5f ? 1 : t < .8f ? (.8f - t) / .3f : 0);
        bool full = lorry != null && (t < .4f || t >= .9f) == loading;
        var (clip, second) = lorry == null ? ("drive_empty", 0f) : t is >= .3f and < .5f ? (loading ? "place" : "pick", (t - .3f) / .2f * 3.99f)
            : t >= .8f ? (loading ? "pick" : "place", (t - .8f) / .2f * 3.99f) : (full ? "drive" : "drive_empty", Math.Abs(y - place.Y) * .4f);
        pose.Evaluate(clip, second);
        return Matrix4.CreateRotationZ(MathF.PI / 2) * Matrix4.CreateTranslation(place.X + trip * place.Step, y, 0);
    }

    private (AnimatedGlbModel.Pose Pose, AnimatedModelRenderer Renderer)? Load(string file)
    {
        if (models.TryGetValue(file, out var known)) return known;
        string path = ContentFiles.Find("Assets/Models/" + file + ".glb");
        if (!File.Exists(path)) return models[file] = null;
        var model = AnimatedGlbModel.Load(path);
        return models[file] = (model.CreatePose(), new AnimatedModelRenderer(model) { Crafted = true });
    }

    public void Dispose() { foreach (var model in models.Values.Where(m => m != null)) model.Value.Renderer.Dispose(); models.Clear(); }
}
