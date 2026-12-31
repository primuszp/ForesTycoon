using System;
using System.Collections.Generic;
using System.IO;
using ForesTycoon.Models;
using ForesTycoon.Rules;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>Draws the buildings and vehicles a project gives its own model; the caller draws the usual one when this cannot.</summary>
internal sealed class BoundSceneModels : IDisposable
{
    private readonly Dictionary<string, (SceneModelBinding From, ImportedSceneAsset Asset)> loaded = new(StringComparer.Ordinal);

    /// <summary>The mouth of a chimney: smoke comes out of it, or steam.</summary>
    internal readonly record struct Vent(Vector3 Position, float Radius, bool Steam);

    /// <param name="at">The middle of the place, on the ground.</param>
    /// <param name="room">The place's sides along X and Y; a vehicle's length and width.</param>
    /// <param name="own">The game's own model for a role the project does not bind, when the content library holds it.</param>
    /// <param name="vents">Takes the model's chimneys: its empties named smoke… and steam…, whose scale is the radius.</param>
    /// <param name="work">How long the place has been at work, in seconds: the moment of the model's clip "work".</param>
    /// <returns>The drawn height; 0 when the role has no usable model.</returns>
    internal float Draw(PresentationProfile profile, string role, Vector3 at, Vector2 room, GraphicsSettings settings, float heading = 0, Matrix4? placement = null, RigVisualPose wheels = null, string own = null, List<Vent> vents = null, double work = 0)
    {
        var binding = profile?.SceneModels.GetValueOrDefault(role)
            ?? (own != null && settings.Enhanced && settings.Textures ? new SceneModelBinding { File = $"Assets/Models/{own}.glb" } : null);
        string slot = own ?? role;
        if (!loaded.TryGetValue(slot, out var entry) || entry.From != binding) {
            entry.Asset?.Dispose();
            loaded[slot] = entry = (binding, binding == null ? null : Load(binding.File, role));
        }
        if (entry.Asset == null) return 0;
        float turn = MathHelper.DegreesToRadians((float)binding.Turn);
        float fit = Fit(entry.Asset.Size, room, turn) * (float)binding.Scale, height = entry.Asset.Size.Z * fit;
        if (entry.Asset.Model.Clips.ContainsKey("work")) entry.Asset.Pose.Evaluate("work", work);
        if (vents != null) {
            var nodes = entry.Asset.Model.Nodes;
            for (int i = 0; i < nodes.Length; i++) {
                bool steam = nodes[i].Name?.StartsWith("steam", StringComparison.Ordinal) == true;
                if (!steam && nodes[i].Name?.StartsWith("smoke", StringComparison.Ordinal) != true) continue;
                var mouth = entry.Asset.Pose.World[i] * entry.Asset.Normalization * Matrix4.CreateScale(fit) * Matrix4.CreateRotationZ(turn + heading) * (placement ?? Matrix4.CreateTranslation(at));
                vents.Add(new(mouth.Row3.Xyz, mouth.Row0.Xyz.Length, steam));
            }
        }
        if (RenderDevice.ObjectVisible(at, entry.Asset.Size.Length * fit))
        {
            var scale = Matrix4.CreateScale(fit) * Matrix4.CreateRotationZ(turn + heading);
            var frame = placement ?? Matrix4.CreateTranslation(at);
            if (wheels != null) RigRenderer.ImportedWheels(entry.Asset, wheels, scale, frame);
            entry.Asset.Draw(scale * frame, settings);
        }
        return height;
    }

    /// <summary>The largest scale at which a turned model stays inside the place.</summary>
    internal static float Fit(Vector3 size, Vector2 room, float turn)
    {
        float cos = Math.Abs(MathF.Cos(turn)), sin = Math.Abs(MathF.Sin(turn));
        return Math.Min(room.X / (cos * size.X + sin * size.Y), room.Y / (sin * size.X + cos * size.Y));
    }

    private static ImportedSceneAsset Load(string file, string role)
    {
        try {
            var model = AnimatedGlbModel.Load(ContentFiles.Find(file));
            if (role is SceneModels.ForesterCar or SceneModels.ForesterVan) VehicleModelSurvey.PrepareCar(model);
            return new ImportedSceneAsset(model, 1);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException) {
            System.Diagnostics.Trace.WriteLine($"Skipping bound model {file}: {e.Message}");
            return null;
        }
    }

    public void Dispose() { foreach (var entry in loaded.Values) entry.Asset?.Dispose(); loaded.Clear(); }
}
