using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ForesTycoon.Rules;

/// <summary>One moving part the game needs from a machine's model: the bone name it looks for, other spellings it accepts and what moves it.</summary>
public sealed record ModelPart(string Bone, string Name, string MovedBy, params string[] Aliases);

/// <summary>The model a machine is drawn with. A bone listed here replaces the automatic pairing by name.</summary>
public sealed record MachineModelBinding
{
    public string File { get; init; } = "";
    /// <summary>Part (its usual bone name) → the bone of this model that plays it.</summary>
    public Dictionary<string, string> Bones { get; init; } = new(StringComparer.Ordinal);
}

public static class MachineModels
{
    public static IReadOnlyDictionary<string, IReadOnlyList<ModelPart>> Parts { get; } = new Dictionary<string, IReadOnlyList<ModelPart>>(StringComparer.Ordinal) {
        ["forwarder"] = new ModelPart[] {
            new("trailer", "Hátsó váz", "Csuklókormányzás"),
            new("knee_1", "Daruoszlop", "Daru: forgás"), new("knee_2", "Főgém", "Daru: emelés"), new("knee_3", "Külső gém", "Daru: kinyúlás"),
            new("knee_4", "Függesztés a gém végén", "Daru: függőlegesen tartja a markolót"), new("knee_5", "Forgató a markoló felett", "Daru: a rönk iránya és kilengése"),
            new("calw.L", "Bal markolókar", "Daru: megfogás", "claw.L", "claw_L"), new("claw,R", "Jobb markolókar", "Daru: megfogás", "claw.R", "claw_R") },
        // The skidding tractor carries the forwarder's crane on a rigid frame: no rear unit, the stems drag behind it.
        ["skidder"] = new ModelPart[] {
            new("knee_1", "Daruoszlop", "Daru: forgás"), new("knee_2", "Főgém", "Daru: emelés"), new("knee_3", "Külső gém", "Daru: kinyúlás"),
            new("knee_4", "Függesztés a gém végén", "Daru: függőlegesen tartja a markolót"), new("knee_5", "Forgató a markoló felett", "Daru: a rönk iránya és kilengése"),
            new("calw.L", "Bal markolókar", "Daru: megfogás", "claw.L", "claw_L"), new("claw,R", "Jobb markolókar", "Daru: megfogás", "claw.R", "claw_R") },
        ["harvester"] = new ModelPart[] {
            new("knee_1", "Főgém", "Gém: nyúlás a fához"), new("knee_2", "Külső gém", "Gém: nyúlás a fához"),
            new("knee_3", "Fejfüggesztés", "Gém: a fej tartása"), new("knee_4", "Processzorfej", "Megfogás, vágás, döntés"),
            new("claw.L", "Bal kés", "Megfogás", "calw.L", "claw_L"), new("claw.R", "Jobb kés", "Megfogás", "claw,R", "claw_R"),
            new("disk.L", "Bal előtoló görgő", "Áthúzás a fejen", "disk_L"), new("disk.R", "Jobb előtoló görgő", "Áthúzás a fejen", "disk_R") } };

    public static Dictionary<string, MachineModelBinding> Defaults() => new(StringComparer.Ordinal) {
        ["forwarder"] = new() { File = "Assets/Licensed/forwarder.glb" }, ["harvester"] = new() { File = "Assets/Licensed/harvester.glb" },
        ["skidder"] = new() { File = "Assets/Models/timberjack-winch.glb" } }; // drawn by OwnSkidder; a tractor with the forwarder's crane can be bound instead

    /// <summary>The bone index that plays each part of a machine, −1 where the model has none.</summary>
    public static int[] Pair(string machine, MachineModelBinding binding, IReadOnlyList<string> bones)
    {
        int Find(string name) { for (int i = 0; i < bones.Count; i++) if (bones[i] == name) return i; return -1; }
        return Parts[machine].Select(part => {
            if (binding.Bones.TryGetValue(part.Bone, out string chosen)) return Find(chosen);
            return part.Aliases.Prepend(part.Bone).Select(Find).FirstOrDefault(i => i >= 0, -1);
        }).ToArray();
    }

    internal static void Validate(Dictionary<string, MachineModelBinding> models)
    {
        if (models == null || models.Keys.Any(key => !Parts.ContainsKey(key))) throw new InvalidDataException("Ismeretlen vagy hiányzó gépmodellkötés.");
        // A project saved before a machine existed gets that machine's usual model.
        foreach (var (machine, model) in Defaults()) models.TryAdd(machine, model);
        foreach (var (machine, model) in models) {
            if (model?.Bones == null) throw new InvalidDataException("Hibás gépmodellkötés: " + machine);
            PresentationBindings.ValidateAssetPath(model.File, ".glb");
            foreach (var (part, bone) in model.Bones)
                if (!Parts[machine].Any(p => p.Bone == part) || string.IsNullOrEmpty(bone) || bone.Length > 256)
                    throw new InvalidDataException($"Hibás csontkötés: {machine}, {part}");
            if (model.Bones.Values.Distinct(StringComparer.Ordinal).Count() != model.Bones.Count) throw new InvalidDataException("Egy csont csak egy szerepet kaphat: " + machine);
        }
    }

    internal static Dictionary<string, MachineModelBinding> Copy(Dictionary<string, MachineModelBinding> models) =>
        models.ToDictionary(p => p.Key, p => p.Value with { Bones = new(p.Value.Bones, StringComparer.Ordinal) }, StringComparer.Ordinal);
}
