using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ForesTycoon.Audio;
using ForesTycoon.Models;
using ForesTycoon.Rules;
using ImGuiNET;
using OpenTK.Mathematics;
using Vec2 = System.Numerics.Vector2;

namespace ForesTycoon.Editor;

/// <summary>The Könyvtár page: browse the content library, look at a model, listen to a sound and give it a role in the game.</summary>
internal sealed class ContentLibraryView(PresentationSession session, EditorPageContext context) : IDisposable
{
    private static readonly (string Key, string Name)[] Machines = { ("harvester", "Harveszter"), ("forwarder", "Forwarder") };

    private int group;
    private string filter = "", selected, error, clip;
    private string[] files;
    private AnimatedGlbModel model;
    private AnimatedGlbModel.Pose pose;
    private AnimatedModelRenderer renderer;
    private readonly PreviewTarget target = new();
    private Vector3 low, high;
    private float yaw = -.6f, pitch = .5f, zoom = 1;
    private int texture;
    private Vec2 textureSize;
    private AmbientSoundscape audition;

    internal string Error => error;
    internal bool IsPlaying => audition != null;

    /// <summary>Leaving the page ends the sound.</summary>
    internal void Poll() { if (context.Ui.Page != EditorPage.Content) StopAudio(); }
    internal void StopAudio() { audition?.Dispose(); audition = null; }

    internal void Show(ContentGroup next, string file = null) { group = (int)next; files = null; if (file == null) Clear(); else Select(file); }

    internal void Draw()
    {
        if (ContentFiles.Root == null)
            EditorStyle.Text(HudTheme.AmberAccent, $"Nincs beállítva külső könyvtár ({ContentFiles.Variable}): csak a játékkal szállított és a telepített fájlok látszanak.");
        else if (!Directory.Exists(ContentFiles.Root)) EditorStyle.Text(HudTheme.Bad, "A beállított könyvtár nem található: " + ContentFiles.Root);
        EditorStyle.ListDetail("library-list", "library-detail", ImGui.GetFontSize() * 20, List, Detail);
    }

    private void List()
    {
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##library-group", ContentLibrary.Labels[group])) {
            for (int i = 0; i < ContentLibrary.Labels.Length; i++) if (ImGui.Selectable(ContentLibrary.Labels[i], i == group) && i != group) Show((ContentGroup)i);
            ImGui.EndCombo();
        }
        string wanted = EditorStyle.Search("##library-search", "Keresés név szerint", ref filter);
        if (ImGui.Button("Újraolvasás", new Vec2(-1, 0))) { files = null; ModelParts.Reload(); if (selected != null) Select(selected); }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Az új és az újragenerált fájlok betöltése.");
        if (files == null)
            try { files = ContentLibrary.Files((ContentGroup)group, ContentFiles.Root); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { files = Array.Empty<string>(); error = e.Message; }
        var shown = files.Where(f => wanted.Length == 0 || Path.GetFileName(f).Contains(wanted, StringComparison.OrdinalIgnoreCase)).ToArray();
        EditorStyle.Text(HudTheme.Muted, $"{shown.Length} fájl");
        ImGui.BeginChild("library-files");
        foreach (string file in shown)
            // Sounds keep their folder: it is their theme.
            if (ImGui.Selectable((ContentGroup)group == ContentGroup.Sounds ? file[(ContentFiles.Library.Length + ContentFiles.Sounds.Length + 1)..] : Path.GetFileName(file), file == selected)) Select(file);
        ImGui.EndChild();
    }

    private void Clear()
    {
        StopAudio(); renderer?.Dispose(); renderer = null; model = null; pose = null; selected = null; error = null; clip = null;
        if (texture != 0) { PanelPicture.Delete(texture); texture = 0; }
    }

    private void Select(string file)
    {
        Clear(); selected = file;
        try {
            string path = ContentFiles.Find(file);
            if (file.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)) {
                model = AnimatedGlbModel.Load(path); pose = model.CreatePose(); pose.Evaluate(null, 0); Measure(); zoom = 1;
            }
            else if (file.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) Upload(PngImage.Decode(File.ReadAllBytes(path)));
        }
        catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException) { model = null; error = e.Message; }
    }

    private void Measure()
    {
        low = new(float.MaxValue); high = new(float.MinValue);
        foreach (var mesh in model.Meshes)
            for (int i = 0; i < mesh.Vertices.Length; i += 16) {
                var v = mesh.Vertices; Vector4 p = new(v[i], v[i + 1], v[i + 2], 1), at = Vector4.Zero;
                if (mesh.Skin < 0) at = Vector4.TransformRow(p, pose.World[mesh.Node]);
                else for (int j = 0; j < 4; j++) at += Vector4.TransformRow(p, pose.JointMatrix(mesh.Skin, (int)v[i + 8 + j])) * v[i + 12 + j];
                Vector3 up = new(at.X, -at.Z, at.Y);   // glTF is Y up
                low = Vector3.ComponentMin(low, up); high = Vector3.ComponentMax(high, up);
            }
    }

    private void Upload(PngImage image)
    {
        if (!RenderDevice.Ready) return;
        texture = PanelPicture.Upload(image.Width, image.Height, image.Pixels); textureSize = new(image.Width, image.Height);
    }

    private void Detail()
    {
        if (selected == null) { EditorStyle.Text(HudTheme.Muted, "Válassz egy fájlt a listából."); if (error != null) EditorStyle.Text(HudTheme.Bad, error); return; }
        EditorStyle.Section(Path.GetFileName(selected));
        EditorStyle.Text(HudTheme.Muted, selected);
        if (error != null) { ImGui.TextWrapped("Nem tölthető be: " + error); return; }
        if (model != null) ModelDetail();
        else if (texture != 0) {
            float side = Math.Min(512, ImGui.GetContentRegionAvail().X);
            ImGui.Image((IntPtr)texture, new Vec2(side, side * textureSize.Y / textureSize.X));
            EditorStyle.Text(HudTheme.Muted, $"{textureSize.X:0} × {textureSize.Y:0} képpont. A játék a következő indításkor veszi át.");
        }
        else SoundDetail();
    }

    private void ModelDetail()
    {
        try {
            renderer ??= new(model);
            pose.Evaluate(clip, ImGui.GetTime());
            Vector3 size = high - low; float scale = 2 / Math.Max(size.Length, 1e-6f);
            Matrix4 camera = Matrix4.CreateTranslation(-(low + high) * .5f) * Matrix4.CreateScale(scale) * Matrix4.CreateRotationZ(yaw)
                * Matrix4.CreateRotationX(pitch - MathF.PI / 2) * Matrix4.CreateOrthographic(2.1f * PreviewTarget.Width / PreviewTarget.Height / zoom, 2.1f / zoom, -10, 10);
            target.Render(() => renderer.Draw(pose, Matrix4.CreateRotationX(MathF.PI / 2),
                new ModelRenderFrame(new(camera, Matrix4.Identity, Vector4.Zero, 45, 55, true, false, false, true, Crafted: true), true, 0)));
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException) { error = e.Message; return; }
        Vec2 room = ImGui.GetContentRegionAvail();
        float width = Math.Max(160, Math.Min(room.X, (room.Y - ImGui.GetFrameHeight() * 13) * PreviewTarget.Width / PreviewTarget.Height));
        ImGui.Image((IntPtr)target.Texture, new Vec2(width, width * PreviewTarget.Height / PreviewTarget.Width), new Vec2(0, 1), new Vec2(1, 0));
        // An invisible button over the picture keeps the drag from moving anything else.
        ImGui.SetCursorScreenPos(ImGui.GetItemRectMin()); ImGui.InvisibleButton("library-turn", new Vec2(width, width * PreviewTarget.Height / PreviewTarget.Width));
        var io = ImGui.GetIO();
        if (ImGui.IsItemActive()) { yaw += io.MouseDelta.X * .01f; pitch = Math.Clamp(pitch + io.MouseDelta.Y * .01f, -1.5f, 1.5f); }
        if (ImGui.IsItemHovered() && io.MouseWheel != 0) zoom = Math.Clamp(zoom * MathF.Pow(1.15f, io.MouseWheel), .5f, 12);
        EditorStyle.Text(HudTheme.Muted, "Húzás: forgatás · görgő: nagyítás");
        if (EditorStyle.BeginFacts("library-facts")) {
            Vector3 s = high - low;
            EditorStyle.Fact("Méret a fájlban", $"{s.X:0.##} × {s.Y:0.##} × {s.Z:0.##}");
            EditorStyle.Fact("Háromszög", $"{model.Meshes.Sum(m => m.Indices.Length / 3):N0}");
            EditorStyle.Fact("Textúra", $"{model.Images.Length}");
            EditorStyle.Fact("Csont", $"{model.Skins.Sum(k => k.Joints.Length)}");
            EditorStyle.Fact("Animáció", model.Clips.Count == 0 ? "nincs" : string.Join(", ", model.Clips.Keys));
            ImGui.EndTable();
        }
        ImGui.SetNextItemWidth(200);
        if (model.Clips.Count > 0 && ImGui.BeginCombo("Lejátszás", clip ?? "áll")) {
            if (ImGui.Selectable("áll", clip == null)) clip = null;
            foreach (string name in model.Clips.Keys) if (ImGui.Selectable($"{name}  ({model.Clips[name].Duration:0.#} s)", name == clip)) clip = name;
            ImGui.EndCombo();
        }
        EditorStyle.Section("Szerep");
        MachineRoles();
        SceneRoles();
    }

    private void SceneRoles()
    {
        var bound = session.Read().SceneModels;
        ImGui.SetNextItemWidth(Math.Min(420, ImGui.GetContentRegionAvail().X));
        if (ImGui.BeginCombo("##library-role", "Válassz épületet vagy járművet")) {
            foreach (var (key, name) in SceneModels.Roles) {
                string file = Path.GetFileName(selected);
                if (key == SceneModels.TruckCab && file is not ("truck_001.glb" or "truck_002.glb" or "truck_003.glb" or "truck_004.glb" or "truck-tractor.glb")) continue;
                if (key == SceneModels.TruckTrailer && file is not ("truck_trailer_001.glb" or "truck_trailer_004.glb" or "semi-log.glb")) continue;
                if (ImGui.Selectable($"{name}  ({(bound.TryGetValue(key, out var now) ? Path.GetFileName(now.File) : "alap")})", now?.File == selected)) Bind(key, name, new() { File = selected });
            }
            ImGui.EndCombo();
        }
        foreach (var (key, name) in SceneModels.Roles) {
            if (!bound.TryGetValue(key, out var binding) || binding.File != selected) continue;
            ImGui.PushID(key);
            EditorStyle.Text(HudTheme.AmberAccent, name);
            float turn = (float)binding.Turn, scale = (float)binding.Scale;
            if (SceneModels.Turns(key)) {
                ImGui.SetNextItemWidth(200);
                if (ImGui.SliderFloat("Elfordítás", ref turn, -180, 180, "%.0f°", ImGuiSliderFlags.AlwaysClamp)) Bind(key, name, binding with { Turn = Math.Round(turn) });
            }
            if (!SceneModels.TruckPart(key)) {
                ImGui.SetNextItemWidth(200);
                if (ImGui.SliderFloat("Méretszorzó", ref scale, (float)SceneModels.SmallestScale, (float)SceneModels.LargestScale, "%.2f", ImGuiSliderFlags.AlwaysClamp)) Bind(key, name, binding with { Scale = Math.Round(scale, 2) });
            }
            if (ImGui.Button("Vissza az alapmodellre")) Bind(key, name, null);
            ImGui.PopID();
        }
    }

    private void Bind(string role, string name, SceneModelBinding binding)
    {
        if (context.Try(() => session.Edit(p => { if (binding == null) p.SceneModels.Remove(role); else p.SceneModels[role] = binding; })))
            context.SetMessage($"{name}: {(binding == null ? "alapmodell" : Path.GetFileName(binding.File))}");
    }

    private void MachineRoles()
    {
        if (model.Nodes.Count(n => (n.Name ?? "").StartsWith("wheel", StringComparison.Ordinal)) < 2) return;
        var bound = session.Read().MachineModels;
        foreach (var (key, name) in Machines) {
            bool current = bound[key].File == selected;
            ImGui.BeginDisabled(current);
            if (ImGui.Button(current ? name + ": ez a modell" : name + " legyen")) {
                string file = selected;
                if (context.Try(() => session.Edit(p => p.MachineModels[key] = new() { File = file }))) context.SetMessage($"{name}: {Path.GetFileName(file)}. A csontokat a Járművek oldalon ellenőrizheted.");
            }
            ImGui.EndDisabled(); ImGui.SameLine();
        }
        ImGui.NewLine();
    }

    private void SoundDetail()
    {
        if (ImGui.Button("Lejátszás")) Play();
        ImGui.SameLine(); ImGui.BeginDisabled(audition == null); if (ImGui.Button("Leállítás")) StopAudio(); ImGui.EndDisabled();
        EditorStyle.Section("Kötés eseményhez");
        var profile = session.Read();
        ImGui.SetNextItemWidth(Math.Min(420, ImGui.GetContentRegionAvail().X));
        if (!ImGui.BeginCombo("##library-cue", "Válassz eseményt")) return;
        foreach (string id in profile.Sounds.Keys.Concat(profile.MachineSounds.Keys)) {
            bool ambient = profile.Sounds.ContainsKey(id);
            string now = ambient ? profile.Sounds[id].File : profile.MachineSounds[id].File;
            if (!ImGui.Selectable($"{SoundBookView.LoopNames.GetValueOrDefault(id, id)}  ({(now.Length == 0 ? "alap" : Path.GetFileName(now))})", now == selected)) continue;
            string file = selected;
            if (context.Try(() => session.Edit(p => {
                if (ambient) p.Sounds[id] = p.Sounds[id] with { File = file, Enabled = true };
                else p.MachineSounds[id] = profile.MachineSounds[id] with { File = file, Enabled = true };
            }))) context.SetMessage($"{SoundBookView.LoopNames.GetValueOrDefault(id, id)}: {Path.GetFileName(file)}");
        }
        void Append(string key, string name, string[] now, Action<PresentationBindings, string[]> write)
        {
            string file = selected;
            if (ImGui.Selectable($"{name}  ({now.Length} fájl)##{key}", now.Contains(file)) && !now.Contains(file) && context.Try(() => session.Edit(p => write(p, now.Append(file).ToArray()))))
                context.SetMessage($"{name}: hozzáadva {Path.GetFileName(file)}");
        }
        foreach (var e in GameSounds.Events) Append(e.Key, e.Name, profile.EventSounds[e.Key].Files, (p, files) => p.EventSounds[e.Key] = profile.EventSounds[e.Key] with { Files = files, Enabled = true });
        foreach (var m in MusicMoods.All) Append("music:" + m.Key, "Zene: " + m.Name, profile.Music.Mood(m.Key).Tracks, (p, files) => p.Music.Moods[m.Key] = profile.Music.Mood(m.Key) with { Tracks = files, Enabled = true });
        ImGui.EndCombo();
    }

    internal void Play()
    {
        StopAudio(); error = null;
        // The game's own output plays it: a loop in a looping cue, anything else once.
        string cue = Path.GetFileName(selected).Contains("Loop", StringComparison.OrdinalIgnoreCase) ? nameof(AmbientCue.Wind) : nameof(AmbientCue.Thunder), problem = null;
        var data = new PresentationBindings();
        foreach (string key in data.Sounds.Keys.ToArray()) data.Sounds[key] = data.Sounds[key] with { Enabled = key == cue, File = key == cue ? selected : "" };
        audition = OpenAlAudioOutput.TryCreate(AudioContent.Root, text => problem = text, new(data));
        if (audition == null) { error = problem ?? "Nincs hangeszköz."; return; }
        audition.Audition(Enum.Parse<AmbientCue>(cue));
    }

    public void Dispose() { Clear(); target.Dispose(); }
}
