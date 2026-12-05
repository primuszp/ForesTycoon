namespace ForesTycoon.Rules;

/// <summary>Forest fire decisions. The host walks the burning tiles, rolls the dice and keeps the fire state.</summary>
public static class FireRules
{
    private static BehaviorHook H(string id, string name, string unit, double min, double max, params string[] inputs) =>
        new(id, name, "gameplay", unit, min, max, "", "", "Tűz szimulációs lépésekor, a mért bemenetekből", false, inputs);

    public static readonly BehaviorHook[] Hooks = {
        H("fire.fuelMoisture", "Holt avar nedvessége", "arány", 0, 2, "air.humidity", "soil.supply", "weather.rain"),
        H("fire.dryness", "Éghetőség (szárazság)", "0–1", 0, 1, "fuel.moisture", "tune.extinctionMoisture"),
        H("fire.ignition", "Gyulladások gyakorisága", "db/év", 0, 1000, "forest.dryness", "tune.ignitionPerYear"),
        H("fire.intensityChange", "A tűz intenzitásának változása", "1/óra", -1e6, 1e6,
            "fire.intensity", "fuel.dryness", "weather.rain", "truck.suppression", "tune.growthPerHour", "tune.rainQuench"),
        H("fire.burnRate", "Fűtőanyag elégése", "1/óra", 0, 1e6, "fire.intensity", "tune.burnHours"),
        H("fire.extinguish", "Kialvás: 0 ég, 1 kialszik, 2 leég", "állapot", 0, 2, "fire.intensity", "fire.burned"),
        H("fire.spreadRate", "Átterjedés a szomszéd csempére", "1/óra", 0, 1e6,
            "fire.intensity", "neighbour.dryness", "wind.speed", "wind.alignment", "slope.tan", "distance.metres",
            "tune.spreadMetresPerMinute", "tune.windCoefficient", "tune.slopeCoefficient"),
        H("fire.mortality", "Leégett csempén a fa pusztulásának esélye", "0–1", 0, 1, "tree.species", "tree.diameter", "tune.mortality"),
    };
}
