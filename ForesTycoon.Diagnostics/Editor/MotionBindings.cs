using System;
using System.IO;
using System.Linq;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;

namespace ForesTycoon.Editor;

/// <summary>Exercise the installed models in temporary rule projects. Never rewrite a model or the user's bindings.</summary>
internal static class MotionBindings
{
    internal static void Run(string output)
    {
        if (ContentFiles.Root == null) throw new InvalidOperationException("A modellpróbához állítsd be a " + ContentFiles.Variable + " változót.");
        Directory.CreateDirectory(output);
        using var report = new StreamWriter(Path.Combine(output, "bindings.tsv"));
        report.WriteLine("Fájl\tSzerep\tPróba\tKötés\tKép");
        using var window = new NativeWindow(new NativeWindowSettings { StartVisible = false, ClientSize = new(720, 480),
            API = ContextAPI.OpenGL, APIVersion = new(3, 3), Profile = ContextProfile.Core });
        window.Context.MakeCurrent();
        RenderDevice.Initialize();
        int copy = GL.GenFramebuffer();
        try {
            foreach (var dir in new[] { ContentFiles.BoughtModels, ContentFiles.DerivedModels, ContentFiles.OwnModels }) {
                string folder = Path.Combine(ContentFiles.Root, dir);
                if (!Directory.Exists(folder)) continue;
                foreach (string path in Directory.GetFiles(folder, "*.glb").Order(StringComparer.Ordinal)) {
                    string file = ContentFiles.Library + dir + "/" + Path.GetFileName(path);
                    string name = Path.GetFileNameWithoutExtension(path);
                    string family = name.Length > 4 && name[^4] == '_' && int.TryParse(name[^3..], out _) ? name[..^4] : name;
                    var (kind, motion, role) = family switch {
                        "car" or "cargo_car" => (MotionTrial.Car, TrialMotion.Curve, SceneModels.ForesterCar),
                        "forester-car" => (MotionTrial.Car, TrialMotion.Curve, ""),
                        "fire-truck" => (MotionTrial.FireEngine, TrialMotion.Curve, ""),
                        "forestry_vehicle" or "forwarder" => (MotionTrial.Forwarder, TrialMotion.Loading, "forwarder"),
                        "harvester_vehicle" or "harvester" or "excavator" => (MotionTrial.Harvester, TrialMotion.Felling, "harvester"),
                        "tractor" or "skidder" => (MotionTrial.Skidder, TrialMotion.Curve, "skidder"),
                        "locomotive" or "rail-engine" => (MotionTrial.Train, TrialMotion.Curve, SceneModels.RailEngine),
                        "train_platform" or "rail-wagon" => (MotionTrial.Train, TrialMotion.Curve, SceneModels.RailWagon),
                        "gondola_car" => (MotionTrial.Train, TrialMotion.Bulk, SceneModels.RailWagon),
                        "tank" => (MotionTrial.Train, TrialMotion.Tank, SceneModels.RailWagon),
                        "bulldozer" => (MotionTrial.Dozer, TrialMotion.Curve, ""),
                        "dump_truck" => (MotionTrial.Tipper, TrialMotion.Curve, ""),
                        "log-truck-textured" => (MotionTrial.Truck, TrialMotion.Curve, ""),
                        "cart" or "forklift" or "wheeldozer" => (MotionTrial.Truck, TrialMotion.Unloading, "udvar"),
                        "truck" => (MotionTrial.Truck, TrialMotion.Curve, SceneModels.TruckCab),
                        "truck_trailer" => (MotionTrial.Truck, TrialMotion.Curve, SceneModels.TruckTrailer),
                        _ => (-1, default, "")
                    };
                    if (kind < 0) continue;
                    var model = AnimatedGlbModel.Load(path);
                    if (model.Meshes.Length == 0) throw new InvalidDataException(file);
                    var project = RuleProject.CreateDefault();
                    string issue = "";
                    if (MachineModels.Parts.ContainsKey(role)) {
                        var binding = project.Presentation.MachineModels[role] = new() { File = file };
                        issue = VehicleGeometryView.BoneIssues(role, binding, MachineModelFile.Bones(file));
                        if (family == "excavator") issue += " Lánctalpas változat, kerékkötés nélkül.";
                    } else if (role != "" && role != "udvar") {
                        project.Presentation.SceneModels[role] = new() { File = file };
                        if (SceneModels.TruckPart(role)) {
                            var pair = TruckParts.From(new PresentationProfile(project.Presentation));
                            var rig = pair.Load(out string label);
                            if (rig == null || rig.Nodes.Count(n => n.Name.StartsWith("wheel_")) != 6 ||
                                rig.Nodes.Count(n => n.Name.StartsWith("trailer_wheel_")) != 6 ||
                                rig.Nodes.Count(n => n.Name.StartsWith("cargo_")) != 18)
                                throw new InvalidDataException(label);
                        } else if (kind == MotionTrial.Train) {
                            using var car = new RailCar(path, Matrix4.Identity);
                            if (car.Gears.Count(g => g.Rolls) != 4) issue = "Merev modell, nincs négy külön tengely.";
                        } else {
                            VehicleModelSurvey.PrepareCar(model);
                            if (model.Nodes.Count(n => n.Name?.StartsWith("Wheel_") == true) != 4) issue = "Merev modell, nincs négy külön kerék.";
                        }
                    }
                    using var rules = new MotionRules(project);
                    using var trial = new MotionTrial(kind, motion, rules);
                    trial.Seek(trial.Duration * .5);
                    string selected = VehicleGeometryView.MotionModel(kind, motion, trial.World.Presentation);
                    if (role != "udvar" && !selected.Contains(Path.GetFileName(path), StringComparison.Ordinal))
                        throw new InvalidDataException($"{file} → {selected}");
                    var focus = trial.Focus;
                    if (role == "udvar") {
                        if (ContentFiles.Find("Assets/Licensed/" + Path.GetFileName(path)) != path) throw new InvalidDataException(file);
                        float tile = trial.World.Map.TileWidth;
                        var spot = family == "cart" ? ForestMachineRenderer.CartSpot : family == "forklift" ? ForestMachineRenderer.ForkliftSpot : ForestMachineRenderer.LoaderSpot;
                        focus = Vector3.TransformPosition(new(spot.X * tile, spot.Y * tile, 0), TimberFrames.Site(trial.World.Map, trial.World.Logistics.Mills[0].Position));
                    }
                    using var renderer = new MotionTrialRenderer();
                    renderer.Render(trial, new(720, 480), focus, -.785f, family == "cart" ? .55f : 1.05f,
                        kind == MotionTrial.Train ? 8 : family == "cart" ? 1 : SceneModels.TruckPart(role) ? 3 : 5);
                    GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, copy);
                    GL.FramebufferTexture2D(FramebufferTarget.ReadFramebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, renderer.Texture, 0);
                    FramebufferCapture.SavePng(Path.Combine(output, name + ".png"), 720, 480);
                    GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, 0);
                    if (GL.GetError() != ErrorCode.NoError) throw new InvalidOperationException("OpenGL: " + file);
                    string result = issue.Length == 0 ? "OK" : issue.Trim().Replace('\n', ' ');
                    report.WriteLine($"{file}\t{(role == "" ? "alapmodell" : role)}\t{MotionTrial.Name(motion)}\t{result}\t{name}.png");
                    Console.WriteLine($"{name} · {result}");
                }
            }
        } finally { GL.DeleteFramebuffer(copy); RenderDevice.Dispose(); }
    }
}
