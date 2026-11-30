using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon.Rules;

public enum MeadowFlower { Daisy, Buttercup, SweetViolet, Poppy, Cowslip, AutumnCrocus, Aster, Yarrow }

public static class MeadowHerbs
{
    public const string PatchDensity = "herb.patchDensity";
    public readonly record struct Appearance(float Growth, float Bloom, int Petals);

    public readonly record struct Understory(float GrassDensity, float GrassGrowth, float Spike,
        float ShrubDensity, float Foliage, float Blossom, float Fruit);

    public static Understory SampleUnderstory(GameplayProgram rules, int month)
    {
        float Value(string id) => (float)rules.Evaluate(id, month);
        return new(Value("herb.timothy.density"), Value("herb.timothy.growth"), Value("herb.timothy.spike"),
            Value("shrub.hawthorn.density"), Value("shrub.hawthorn.foliage"), Value("shrub.hawthorn.bloom"), Value("shrub.hawthorn.fruit"));
    }

    private sealed record Species(string Prefix, string Name)
    {
        public string Growth { get; } = Prefix + ".growth";
        public string Bloom { get; } = Prefix + ".bloom";
        public string Petals { get; } = Prefix + ".petals";
    }

    private static readonly Dictionary<MeadowFlower, Species> species = new() {
        [MeadowFlower.Yarrow] = new("herb.yarrow", "Közönséges cickafark"),
        [MeadowFlower.Daisy] = new("herb.daisy", "Réti margitvirág"),
        [MeadowFlower.Buttercup] = new("herb.buttercup", "Réti boglárka"),
        [MeadowFlower.SweetViolet] = new("herb.sweetViolet", "Illatos ibolya"),
        [MeadowFlower.Poppy] = new("herb.poppy", "Pipacs"),
        [MeadowFlower.Cowslip] = new("herb.cowslip", "Tavaszi kankalin"),
        [MeadowFlower.AutumnCrocus] = new("herb.autumnCrocus", "Őszi kikerics"),
        [MeadowFlower.Aster] = new("herb.aster", "Csillagőszirózsa")
    };

    internal static readonly BehaviorHook[] Hooks = BuildHooks().ToArray();
    private static IEnumerable<BehaviorHook> BuildHooks()
    {
        BehaviorHook Hook(string id, string name, string unit, double min, double max) =>
            new(id, name, "gameplay", unit, min, max, "", "", "A naptári hónap vagy a projektszabály változásakor",
                false, new[] { "calendar.month" });

        yield return Hook(PatchDensity, "Lágyszárúfoltok sűrűsége", "arány", 0, 1);
        yield return Hook("herb.timothy.density", "Réti komócsin – Foltsűrűség", "arány", 0, 1);
        yield return Hook("herb.timothy.growth", "Réti komócsin – Növekedés", "arány", 0, 1);
        yield return Hook("herb.timothy.spike", "Réti komócsin – Buga fejlettsége", "arány", 0, 1);
        yield return Hook("shrub.hawthorn.density", "Egybibés galagonya – Foltsűrűség", "arány", 0, 1);
        yield return Hook("shrub.hawthorn.foliage", "Egybibés galagonya – Lombosodás", "arány", 0, 1);
        yield return Hook("shrub.hawthorn.bloom", "Egybibés galagonya – Virágnyílás", "arány", 0, 1);
        yield return Hook("shrub.hawthorn.fruit", "Egybibés galagonya – Piros termés", "arány", 0, 1);
        foreach (var plant in species.Values) {
            yield return Hook(plant.Growth, plant.Name + " – Növekedés", "arány", 0, 1);
            yield return Hook(plant.Bloom, plant.Name + " – Virágnyílás", "arány", 0, 1);
            yield return Hook(plant.Petals, plant.Name + " – Sziromszám", "db", 3, 16);
        }
    }

    internal static ResponseRuleDescription Describe(BehaviorHook hook)
    {
        string meaning = hook.Id.Split('.')[^1] switch {
            "foliage" => "A levelek mérete. Télen nulla mellett a fás ágváz látszik.",
            "fruit" => "Az ágakon látható piros termések aránya.",
            "spike" => "A hengeres buga fejlettsége. Nullánál a fűcsomó leveles, egynél a buga érett, szalmaszínű.",
            "patchDensity" or "density" => "Az alkalmas csempék ekkora hányadán jelenhet meg növényfolt.",
            "growth" => "A kifejlett növény méretének aránya. A nulla föld feletti nyugalmat jelent.",
            "bloom" when hook.Id == "shrub.hawthorn.bloom" => "A fehér virágok mérete az ágakon. Nullánál a virágok zárva maradnak.",
            "bloom" => "Nullánál csak a zöld hajtás látszik, egynél teljesen kinyílik a virág.",
            "petals" => "A szirmok vagy nyelves virágok száma virágfejenként, egészre kerekítve.",
            _ => throw new ArgumentOutOfRangeException(nameof(hook))
        };
        return new(hook.Name, "A réti növényfoltok, cserjék és árnyékuk.", hook.Min, meaning, Array.Empty<string>());
    }

    public static Appearance Sample(GameplayProgram rules, MeadowFlower flower, int month)
    {
        var keys = species[flower];
        return new((float)rules.Evaluate(keys.Growth, month), (float)rules.Evaluate(keys.Bloom, month),
            (int)Math.Round(rules.Evaluate(keys.Petals, month), MidpointRounding.AwayFromZero));
    }
}
