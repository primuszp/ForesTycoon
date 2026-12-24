using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ForesTycoon.Rules;

/// <summary>The model a building or vehicle of the estate is drawn with. The game fits it to the role's place.</summary>
public sealed record SceneModelBinding
{
    public string File { get; init; } = "";
    /// <summary>Degrees about the vertical, anticlockwise from above.</summary>
    public double Turn { get; init; }
    /// <summary>Multiplies the size the game fitted.</summary>
    public double Scale { get; init; } = 1;
}

public static class SceneModels
{
    public const string Sawmill = "sawmill", PaperMill = "paper-mill", PowerPlant = "power-plant", KaolinPit = "kaolin-pit", ChemicalWorks = "chemical-works", CoalMine = "coal-mine", TimberMerchant = "timber-merchant", PrintWorks = "print-works", Office = "office", Depot = "depot",
        ForesterCar = "forester-car", RailEngine = "rail-engine", RailWagon = "rail-wagon";
    public const double SmallestScale = .25, LargestScale = 4;

    /// <summary>A role without a binding keeps the game's own drawing.</summary>
    public static IReadOnlyList<(string Key, string Name)> Roles { get; } = new[] {
        (Sawmill, "Fűrésztelep"), (PaperMill, "Papírgyár"), (PowerPlant, "Erőmű"), (KaolinPit, "Kaolinbánya"), (ChemicalWorks, "Vegyiüzem"), (CoalMine, "Szénbánya"), (TimberMerchant, "Fatelep"), (PrintWorks, "Nyomda"), (Office, "Erdészet"), (Depot, "Telephely"),
        (ForesterCar, "Erdész autója"), (RailEngine, "Mozdony"), (RailWagon, "Vasúti kocsi") };

    /// <summary>Railway vehicles always face along the rails.</summary>
    public static bool Turns(string role) => role is not (RailEngine or RailWagon);

    internal static void Validate(Dictionary<string, SceneModelBinding> models)
    {
        if (models == null) throw new InvalidDataException("Hiányzó épületmodell-kötések.");
        foreach (var (role, model) in models) {
            if (model == null || !Roles.Any(r => r.Key == role)) throw new InvalidDataException("Hibás épületmodell-kötés: " + role);
            PresentationBindings.ValidateAssetPath(model.File, ".glb");
            if (!(Math.Abs(model.Turn) <= 360) || !(model.Scale >= SmallestScale && model.Scale <= LargestScale))
                throw new InvalidDataException("Hibás modellméret vagy elfordítás: " + role);
        }
    }
}
