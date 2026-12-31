using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using ForesTycoon.Rules;

namespace ForesTycoon.Editor;

internal sealed partial class VehicleGeometryView
{
    internal static string BoneIssues(string key, MachineModelBinding binding, string[] bones)
    {
        var pairs = MachineModels.Pair(key, binding, bones);
        var missing = MachineModels.Parts[key].Where((_, i) => pairs[i] < 0).Select(p => p.Bone).ToArray();
        var shared = pairs.Where(i => i >= 0).GroupBy(i => i).Where(g => g.Count() > 1).Select(g => bones[g.Key]).ToArray();
        return (missing.Length > 0 ? "\nHiányzó kötés: " + string.Join(", ", missing) : "") +
            (shared.Length > 0 ? "\nTöbbször kötött csont: " + string.Join(", ", shared) : "");
    }

    // Resolve only files bound to the role. Other installed models are candidates in the binding picker.
    internal static string MotionModel(int kind, TrialMotion motion, PresentationProfile profile)
    {
        static string Local(string file, string fallback) => File.Exists(ContentFiles.Find("Assets/Licensed/" + file))
            ? file : $"{fallback} ({file} nincs telepítve)";
        string Scene(string key, string fallback) => !profile.SceneModels.TryGetValue(key, out var bound) ? fallback :
            File.Exists(ContentFiles.Find(bound.File)) ? bound.File : $"{fallback} ({bound.File} hiányzik)";
        try {
            switch (kind) {
                case MotionTrial.Truck:
                    var truck = VehicleModelSurvey.Truck(TruckParts.From(profile));
                    return $"{truck.File} · {truck.Axles(0).Length} tengely · " + (truck.Jointed
                        ? $"csuklós, {truck.Axles(1).Length} pótkocsitengely"
                        : "merev modell, nincs külön pótkocsikötés");
                case MotionTrial.Car:
                    string car = Scene(SceneModels.ForesterCar, "forester-car.glb");
                    return profile.SceneModels.ContainsKey(SceneModels.ForesterVan)
                        ? car + "\n" + Scene(SceneModels.ForesterVan, "forester-car.glb") : car;
                case MotionTrial.FireEngine: return "fire-truck.glb";
                case MotionTrial.Dozer: return Local("bulldozer_001.glb", "Egyszerűsített dózer");
                case MotionTrial.Tipper: return Local("dump_truck_001.glb", "Egyszerűsített billencs");
                case MotionTrial.Train:
                    string engine = Scene(SceneModels.RailEngine, Local("locomotive_002.glb", "rail-engine.glb"));
                    string platform = Local("train_platform_003.glb", "rail-wagon.glb");
                    string wagon = Scene(SceneModels.RailWagon, motion switch {
                        TrialMotion.Bulk => Local("gondola_car_001.glb", platform),
                        TrialMotion.Tank => Local("tank_001.glb", platform), _ => platform });
                    return $"{engine}\n{wagon}";
                default:
                    string key = kind == MotionTrial.Skidder ? MachineModelFile.Skidder :
                        MachineModelFile.Key(kind == MotionTrial.Forwarder ? ForestMachineKind.Forwarder : ForestMachineKind.Harvester);
                    var binding = profile.MachineModels[key];
                    string path = MachineModelFile.FullPath(binding.File);
                    if (!File.Exists(path)) return $"Egyszerűsített gép ({binding.File} hiányzik)";
                    string[] nodes = MachineModelFile.Bones(binding.File);
                    int wheels = nodes.Count(n => n?.StartsWith("wheel", StringComparison.Ordinal) == true);
                    bool own = nodes.Contains("cable_pivot"); // it moves its own parts, there is nothing to bind
                    string body = own || nodes.Contains("trailer") ? "csuklós" : "merev";
                    return $"{Path.GetFileName(path)} · {body} · {wheels} kerékcsomópont" + (own ? "" : BoneIssues(key, binding, nodes));
            }
        } catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or JsonException or UnauthorizedAccessException) {
            return "A modell nem olvasható: " + ex.Message;
        }
    }
}
