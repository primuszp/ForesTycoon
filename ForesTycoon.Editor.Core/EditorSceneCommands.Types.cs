#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;
namespace ForesTycoon.Editor.Core;

internal enum SoilWaterLevel { WiltingPoint, FieldCapacity, Saturation }
internal enum SpeciesPart { Life, Shape, Colours }

internal sealed partial class EditorSceneCommands
{
    /// <summary>Sets one water level of a soil; it stops 1 mm from its neighbours, so the order never breaks.</summary>
    internal void SetSoilWater(SoilTypeDefinition soil, SoilWaterLevel level, double value)
    {
        RequireTarget(soil);
        if (!double.IsFinite(value)) throw new ArgumentException("A vízszint véges szám legyen.", nameof(value));
        Edit(soil, s =>
        {
            // Lower bound last: a soil that was already broken is repaired from the bottom up.
            if (level == SoilWaterLevel.WiltingPoint) s.WiltingPoint = Math.Max(0, Math.Min(value, s.FieldCapacity - 1));
            else if (level == SoilWaterLevel.FieldCapacity) s.FieldCapacity = Math.Max(s.WiltingPoint + 1, Math.Min(value, s.Saturation - 1));
            else s.Saturation = Math.Max(s.FieldCapacity + 1, value);
        });
    }

    private static readonly Lazy<WorldScenario> builtIn = new(() => SimulationWorld.DefaultScenario());
    internal static bool HasBuiltIn(SoilTypeDefinition soil) => builtIn.Value.SoilTypes.Any(s => s.Id == soil.Id);
    internal static bool HasBuiltIn(BiomeDefinition biome) => builtIn.Value.Biomes.Any(b => b.Id == biome.Id);
    internal void RestoreSoil(SoilTypeDefinition soil)
    {
        RequireTarget(soil);
        var original = SimulationWorld.DefaultScenario().SoilTypes.Find(s => s.Id == soil.Id) ?? throw new InvalidOperationException("A talajtípusnak nincs beépített mintája.");
        Edit(soil, _ => World.SoilTypes[World.SoilTypes.IndexOf(soil)] = original);
    }
    /// <summary>A zone or ground the map no longer has is replaced by one it has.</summary>
    internal void RestoreBiome(BiomeDefinition biome)
    {
        RequireTarget(biome);
        var original = SimulationWorld.DefaultScenario().Biomes.Find(b => b.Id == biome.Id) ?? throw new InvalidOperationException("A biomnak nincs beépített mintája.");
        if (!World.ElevationZones.Any(z => z.Id == original.Zone))
            original.Zone = World.ElevationZones.Any(z => z.Id == biome.Zone) ? biome.Zone : World.ElevationZones[0].Id;
        ResolveGrounds(original);
        Edit(biome, _ => World.Biomes[World.Biomes.IndexOf(biome)] = original);
    }
    /// <summary>Restores one tab of a species: its numbers and texts, its shape, or its colours.</summary>
    internal void RestoreSpecies(SpeciesDefinition species, SpeciesPart part)
    {
        RequireTarget(species);
        var original = SimulationWorld.DefaultScenario().Species.Find(s => s.Id == species.Id) ?? throw new InvalidOperationException("A fafajnak nincs beépített mintája.");
        if (part == SpeciesPart.Shape) { Edit(species, s => s.Shape = original.Shape); return; }
        if (part == SpeciesPart.Colours) { Edit(species, s => s.Colours = original.Colours); return; }
        original.Shape = species.Shape; original.Colours = species.Colours;
        Edit(species, _ => World.Species[World.Species.IndexOf(species)] = original);
    }

    internal SoilTypeDefinition CopySoil(SoilTypeDefinition source)
    {
        if (World.SoilTypes.Count >= WorldScenario.MaximumSoilTypes) throw new InvalidOperationException($"Legfeljebb {WorldScenario.MaximumSoilTypes} talajtípus lehet.");
        var copy = new RuleProject { World = new() { SoilTypes = new() { source } } }.Clone().World!.SoilTypes[0];
        copy.Id = "soil" + Guid.NewGuid().ToString("N")[..6]; copy.Name += " (másolat)";
        Edit(source, _ => World.SoilTypes.Add(copy));
        return copy;
    }
    /// <summary>Names the first field that keeps the soil out of the game, with the limits of <see cref="WorldScenario.Validate"/>.</summary>
    internal static string? SoilProblem(SoilTypeDefinition type)
        => !(type.WiltingPoint >= 0) ? "Hervadáspont: nem lehet negatív."
            : !(type.FieldCapacity > type.WiltingPoint) ? "Hervadáspont: legyen kisebb a szabadföldi vízkapacitásnál."
            : !(type.Saturation > type.FieldCapacity) ? "Telítettség: legyen nagyobb a szabadföldi vízkapacitásnál."
            : !(type.InfiltrationPerHour >= 0) ? "Beszivárgás: nem lehet negatív."
            : !(type.DrainagePerHour >= 0) ? "Drénezés: nem lehet negatív." : null;
    internal void DeleteSoil(SoilTypeDefinition soil, bool usedInRuntime)
    {
        if (World.SoilTypes.Count <= 1 || World.SoilPaint.ContainsValue(soil.Id) || usedInRuntime)
            throw new InvalidOperationException("A talajtípus használatban van, vagy az utolsó típus.");
        Edit(soil, _ => World.SoilTypes.Remove(soil));
    }
    internal void EditHorizons(SoilTypeDefinition soil, Action<List<SoilHorizon>> edit)
        => Edit(soil, value =>
        {
            if (value.Horizons is not { Count: > 0 }) value.Horizons = SoilHorizon.Defaults(value.Id, value.Color);
            edit(value.Horizons);
        });

    internal void EditShape(SpeciesDefinition species, string? phase, Action<Dictionary<string, double>> edit)
        => Edit(species, value =>
        {
            value.Shape ??= new();
            value.Shape.All ??= new(); value.Shape.Phases ??= new();
            var values = value.Shape.All;
            if (phase != null && !value.Shape.Phases.TryGetValue(phase, out values)) value.Shape.Phases[phase] = values = new();
            edit(values!);
            foreach (string key in value.Shape.Phases.Where(p => p.Value.Count == 0).Select(p => p.Key).ToArray()) value.Shape.Phases.Remove(key);
            if (value.Shape.IsEmpty) value.Shape = null;
        });
    internal void EditColours(SpeciesDefinition species, Action<TreeColoursDefinition> edit)
        => Edit(species, value =>
        {
            value.Colours ??= new(); edit(value.Colours);
            if (value.Colours.IsEmpty) value.Colours = null;
        });

    internal MissionGoal AddMission()
    {
        if (World.Missions.Count >= 32) throw new InvalidOperationException("Legfeljebb 32 küldetés lehet.");
        int n = World.Missions.Count + 1;
        while (World.Missions.Any(m => m.Id == $"kuldetes-{n}")) n++;
        var mission = new MissionGoal { Id = $"kuldetes-{n}", Title = $"Küldetés {n}" };
        EditWorld(world => world.Missions.Add(mission)); return mission;
    }
    internal void DeleteMission(MissionGoal mission) => Edit(mission, _ => World.Missions.Remove(mission));

    internal void ResetMaterials()
    {
        var defaults = GroundMaterialDefinition.Defaults();
        var keep = World.GroundMaterials.Where(m => !defaults.Any(d => d.Id == m.Id) && MaterialUsed(m)).ToList();
        if (defaults.Count + keep.Count > WorldScenario.MaximumGroundMaterials)
            throw new InvalidOperationException($"A használt felszínekkel együtt több mint {WorldScenario.MaximumGroundMaterials} anyag lenne.");
        EditWorld(world => world.GroundMaterials = defaults.Concat(keep).ToList());
    }
    internal bool MaterialUsed(GroundMaterialDefinition material) => World.Biomes.Any(b => b.DryGround == material.Id || b.WetGround == material.Id || b.SteepGround == material.Id);
    internal void DeleteMaterial(GroundMaterialDefinition material)
    {
        if (World.GroundMaterials.Count <= 1 || MaterialUsed(material)) throw new InvalidOperationException("A felszínanyagot biom használja, vagy az utolsó anyag.");
        Edit(material, _ => World.GroundMaterials.Remove(material));
    }
}
