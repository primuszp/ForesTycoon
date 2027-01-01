using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

internal enum IndustrySupply { Labour, Kaolin, Chemicals, Coal, Export, Food, ConstructionMaterials }

internal sealed record IndustryAccounts(double Purchases = 0, double Freight = 0, double Sales = 0);

internal sealed record IndustrialWorks
{
    public int MaterialNeeded { get; set; }
    public double WorkRemaining { get; set; }
    public double Condition { get; set; } = 1;
    internal bool Operational => MaterialNeeded == 0 && WorkRemaining <= 0;
}

internal sealed partial class Sawmill
{
    internal ForestIndustry Kind;
    internal IndustrialWorks Works;
    internal int Labour, Kaolin, Chemicals, Coal;
    internal double Progress, Output;
    internal long Shipped;
    internal IndustryAccounts Accounts = new();
    internal IndustryRecipe Recipe;
    /// <summary>What a source plant gives; null for a plant that works wood up.</summary>
    internal IndustrySupply? Product => Kind switch { ForestIndustry.KaolinPit => IndustrySupply.Kaolin,
        ForestIndustry.ChemicalWorks => IndustrySupply.Chemicals, ForestIndustry.CoalMine => IndustrySupply.Coal, _ => null };
    /// <summary>The plant whose product a buyer takes; null for every other plant.</summary>
    internal ForestIndustry? Buys => Kind switch { ForestIndustry.TimberMerchant => ForestIndustry.Sawmill, ForestIndustry.PrintWorks => ForestIndustry.PaperMill, _ => null };
    internal bool Trades => Product != null || Buys != null;
    /// <summary>Whole units a source has to give, or a buyer still takes. Nothing while it is being built.</summary>
    internal int SourceStock => !Trades || Works is { Operational: false } ? 0 : (int)Math.Floor(Output - Shipped);
    internal bool TakesWood => Kind == ForestIndustry.EstateSawmill || Recipe.Wood > 0 || Works != null && Kind == ForestIndustry.PowerPlant && Recipe.Coal > 0;
    internal bool AcceptsWood => (Works?.Operational ?? true) && TakesWood;
    /// <summary>An own plant worth bringing more wood to: people for more than lies in its yard, and for paper the additives without which the wood sells better.</summary>
    internal bool WantsWood => Works is { Operational: true } && (Recipe.Labour == 0 || Labour / Recipe.Labour * Recipe.Wood > Stock) && (!Uses(IndustrySupply.Kaolin) || Kaolin + Chemicals > 0);
    internal bool Accepts(IndustrySupply cargo) => Works is { Operational: false } ? cargo == IndustrySupply.ConstructionMaterials && Works.MaterialNeeded > 0 : Kind != ForestIndustry.EstateSawmill && cargo switch {
        IndustrySupply.Labour => Recipe.Labour > 0,
        IndustrySupply.Kaolin => Recipe.Kaolin > 0,
        IndustrySupply.Chemicals => Recipe.Chemicals > 0,
        IndustrySupply.Coal => Recipe.Coal > 0,
        IndustrySupply.Export => Recipe.Exportable,
        _ => false
    };

    /// <summary>Whether the recipe takes this supply, built and running or not.</summary>
    internal bool Uses(IndustrySupply cargo) => cargo switch { IndustrySupply.Kaolin => Recipe.Kaolin > 0,
        IndustrySupply.Chemicals => Recipe.Chemicals > 0, IndustrySupply.Coal => Recipe.Coal > 0, _ => false };

    internal int SupplyLevel(IndustrySupply cargo) => cargo switch {
        IndustrySupply.Labour => Labour, IndustrySupply.Kaolin => Kaolin,
        IndustrySupply.Chemicals => Chemicals, IndustrySupply.Coal => Coal, IndustrySupply.ConstructionMaterials => 0,
        _ => throw new ArgumentOutOfRangeException(nameof(cargo))
    };

    internal void Restock(IndustrySupply cargo, int units)
    {
        switch (cargo) {
            case IndustrySupply.ConstructionMaterials: Works.MaterialNeeded = Math.Max(0, Works.MaterialNeeded - units); break;
            case IndustrySupply.Labour: Labour += units; break;
            case IndustrySupply.Kaolin: Kaolin += units; break;
            case IndustrySupply.Chemicals: Chemicals += units; break;
            case IndustrySupply.Coal: Coal += units; break;
        }
    }

    /// <summary>Whether the plant is at work: built, and with everything its next batch needs. A source or a buyer always is.</summary>
    internal bool Running => (Works?.Operational ?? true) && (Trades || (Kind == ForestIndustry.EstateSawmill ? Stock > 0 : Recipe.Wood + Recipe.Coal > 0 && Batches(out _) >= 1));

    private double Batches(out int fuelwood)
    {
        double available = Recipe.Wood > 0 ? Math.Floor(Stock / Recipe.Wood) : double.PositiveInfinity;
        fuelwood = Works != null && Kind == ForestIndustry.PowerPlant && Recipe.Wood == 0 ? (int)Math.Floor(Stock) : 0;
        if (Recipe.Coal > 0) available = Math.Min(available, (Coal + fuelwood) / Recipe.Coal);
        return Recipe.Labour > 0 ? Math.Min(available, Labour / Recipe.Labour) : available;
    }

    // The editable mill throughput is measured in input units per step. Reserve no
    // machine time while an input is missing. Recipes consume complete batches.
    internal void Process(double capacity)
    {
        if (Kind == ForestIndustry.EstateSawmill) {
            double cut = Math.Min(Stock, capacity);
            Stock -= cut;
            Processed += cut;
            Output += cut;
            return;
        }
        var recipe = Recipe;
        int input = recipe.Wood + recipe.Coal;
        if (input == 0 || capacity <= 0) return;
        double available = Batches(out int fuelwood);
        if (available < 1) return;
        // Store a fraction of a batch so a live recipe edit also preserves in-flight work.
        double work = Math.Min(available, Progress + capacity / input);
        int batches = (int)Math.Floor(work);
        Progress = work - batches;
        int burnt = Math.Min(batches * recipe.Coal, fuelwood);
        int wood = batches * recipe.Wood + burnt;
        Stock -= wood;
        Processed += wood;
        Coal -= batches * recipe.Coal - burnt;
        Labour -= batches * recipe.Labour;
        int withKaolin = recipe.Kaolin > 0 ? Math.Min(batches, Kaolin / recipe.Kaolin) : 0;
        int withChemicals = recipe.Chemicals > 0 ? Math.Min(batches, Chemicals / recipe.Chemicals) : 0;
        Kaolin -= withKaolin * recipe.Kaolin;
        Chemicals -= withChemicals * recipe.Chemicals;
        int both = Math.Min(withKaolin, withChemicals);
        Output += both * recipe.Both + (withKaolin - both) * recipe.WithKaolin + (withChemicals - both) * recipe.WithChemicals
            + (batches - Math.Max(withKaolin, withChemicals)) * recipe.Basic;
    }
}

// Only measured plant type and additive availability enter these graphs. Compile the four yields once per project.
internal readonly record struct IndustryRecipe(int Wood, int Coal, int Labour, int Kaolin, int Chemicals, bool Exportable,
    double Basic, double WithKaolin, double WithChemicals, double Both)
{
    internal static IndustryRecipe Read(GameplayProgram rules, ForestIndustry kind)
    {
        // A source or a buyer works nothing up.
        if (kind >= ForestIndustry.KaolinPit) return default;
        int paper = kind == ForestIndustry.PaperMill ? 1 : 0, power = kind == ForestIndustry.PowerPlant ? 1 : 0;
        double Yield(int kaolin, int chemicals) => rules.Evaluate("industry.yield", paper, power, kaolin, chemicals);
        return new((int)rules.Evaluate("industry.batchInput", paper, power), (int)rules.Evaluate("industry.coalInput", power), (int)rules.Evaluate("industry.labour", paper, power),
            (int)rules.Evaluate("industry.kaolin", paper), (int)rules.Evaluate("industry.chemicals", paper), rules.Evaluate("industry.exportable", power) >= .5,
            Yield(0, 0), Yield(1, 0), Yield(0, 1), Yield(1, 1));
    }
}

internal sealed partial class ForestryLogistics
{
    private readonly IndustryRecipe[] recipes = new IndustryRecipe[Enum.GetValues<ForestIndustry>().Length];
    private GameplayProgram gameplay;
    internal GameplayProgram Gameplay {
        get => gameplay;
        set {
            gameplay = value;
            uphillDelay = value.Evaluate("field.uphillDelay");
            surfaceDelay = value.Evaluate("field.surfaceDelay");
            loadedRutDelay = value.Evaluate("field.loadedRutDelay");
            rainDelay = value.Evaluate("field.rainDelay");
            snowGripLoss = value.Evaluate("field.snowGripLoss");
            foreach (var kind in Enum.GetValues<ForestIndustry>()) recipes[(int)kind] = IndustryRecipe.Read(value, kind);
            foreach (var plant in Mills) plant.Recipe = recipes[(int)plant.Kind];
        }
    }
    /// <summary>What founding a plant costs: the rule's base price, which is a sawmill's, times the size of the works.</summary>
    internal double PlantPrice(ForestIndustry kind) => Gameplay.Evaluate("industry.buildPrice") * kind switch {
        ForestIndustry.PaperMill => 3, ForestIndustry.PowerPlant => 1.75, ForestIndustry.PrintWorks => 1.25,
        ForestIndustry.KaolinPit or ForestIndustry.ChemicalWorks or ForestIndustry.CoalMine => .75, ForestIndustry.TimberMerchant => .4, _ => 1 };

    // shortcut: fixed outputs, make them a tuning value when sources need balancing.
    // Coal is half: every unit turns straight into money at the power plant, with no forest work behind it.
    internal static double SourceOutput(ForestIndustry kind) => kind == ForestIndustry.CoalMine ? .025 : .05;
    // shortcut: one fixed premium at every buyer, make it a rule when prices need balancing.
    internal const double BuyerPremium = 1.25;
    internal Sawmill SourceAt(int tile) => MillAt(tile) is { Product: not null } source ? source : null;
    private Sawmill LoadedAt(List<Sawmill> sources, int dock) => sources.Find(s => terrain.FindNetworkDocks(s.Footprint).Contains(dock));
    internal int ContractSize => (int)Gameplay.Evaluate("industry.loadSize");
    private double Payout(Sawmill plant, double amount) => Gameplay.Evaluate("industry.payout", amount,
        plant.Kind == ForestIndustry.PaperMill ? 1 : 0, plant.Kind == ForestIndustry.PowerPlant ? 1 : 0);

    internal const string WoodRejected = "Az üzem aktuális receptje nem fogad rönköt.";
    internal IEnumerable<int> SupplyIndustryWork(int tile, IndustrySupply cargo, WorkResult<double> expense)
    {
        var camp = cargo == IndustrySupply.Food ? SiteAt(tile) : null;
        var plant = MillAt(tile);
        if (camp == null && (plant == null || !plant.Accepts(cargo))) { Status = "Az üzem nem fogadja ezt a szállítmányt."; yield break; }
        int units = ContractSize;
        if (units == 0) { Status = "A projektben nincs szerződéses szállítmány."; yield break; }
        bool export = cargo == IndustrySupply.Export;
        int travelling = plant == null ? 0 : InTransit(plant.TileId, cargo);
        if (cargo == IndustrySupply.ConstructionMaterials) {
            units = Math.Min(units, plant.Works.MaterialNeeded - travelling);
            if (units <= 0) { Status = "A szükséges építőanyag már úton van."; yield break; }
        }
        if (export && plant.Output - plant.Shipped - travelling < units) { Status = $"Még nincs {units} egység feladható késztermék."; yield break; }
        if (!export && cargo != IndustrySupply.ConstructionMaterials && (camp?.Food ?? plant.SupplyLevel(cargo)) + travelling > (int)Gameplay.Evaluate("industry.storageLimit") - units) { Status = "A fogadókészlet megtelt."; yield break; }
        bool roads = Gameplay.Evaluate("industry.contractSurface", 1, camp == null ? 0 : 1) >= .5;
        bool trails = Gameplay.Evaluate("industry.contractSurface", 0, camp == null ? 0 : 1) >= .5;
        bool Allowed(int id) => terrain.IsRoadTile(id) ? roads : trails;
        // A plant is served at its goods stand, a camp from any tile beside it.
        var docks = new HashSet<int>();
        if (plant != null) foreach (int dock in terrain.FindNetworkDocks(plant.Footprint)) if (Allowed(dock)) docks.Add(dock);
        int[] neighbours = new int[4];
        foreach (int tileId in camp?.Tiles ?? []) {
            if (terrain.IsNetworkTile(tileId) && Allowed(tileId)) docks.Add(tileId);
            int count = terrain.GetTileNeighbours(tileId, neighbours);
            for (int i = 0; i < count; i++)
                if (terrain.IsNetworkTile(neighbours[i]) && Allowed(neighbours[i])) docks.Add(neighbours[i]);
            yield return 1;
        }
        var starts = new HashSet<int>();
        foreach (var depot in Depots.Where(d => Mine(d.Estate))) {
            foreach (int start in terrain.FindRoadDocks(depot.Footprint))
                if (Allowed(start)) starts.Add(start);
            yield return 1;
        }
        // A source on the map that holds the load and has a way to the plant gives it: nothing is bought, only carried.
        // A buyer with that much demand and a way from the plant takes the product, for more than the depot pays.
        List<Sawmill> sources = null;
        var route = new WorkResult<(int[] Path, float Cost)>();
        float Cost(int a, int b, float cost) => Allowed(b) ? RouteCost("truck", -1, units, units, a, b, cost) : float.PositiveInfinity;
        if (plant != null) {
            var stocked = Mills.FindAll(m => Mine(m.Estate) && (export ? m.Buys == plant.Kind : m.Product == cargo) && m.SourceStock >= units);
            var loading = new HashSet<int>();
            foreach (var source in stocked) {
                foreach (int dock in terrain.FindNetworkDocks(source.Footprint)) if (Allowed(dock)) loading.Add(dock);
                yield return 1;
            }
            if (loading.Count > 0) foreach (int unit in terrain.FindNetworkPathWork(export ? docks : loading, export ? loading : docks, route, Cost)) yield return unit;
            if (route.Value.Path is { Length: > 0 }) (starts, sources) = (loading, stocked);
        }
        if (plant != null) {
            foreach (int unit in DispatchIndustrialFreightWork(plant, cargo, units, export ? docks : starts, export ? starts : docks, Allowed, expense, sources)) yield return unit;
            yield break;
        }
        // shortcut: only the food of a camp still arrives without a lorry, give it one when a small van is drawn for it.
        foreach (int unit in terrain.FindNetworkPathWork(starts, docks, route, Cost)) yield return unit;
        float best = route.Value.Cost;
        if (!float.IsFinite(best)) { Status = "A telephelytől a célhoz nincs a projekt szabályai szerint járható útvonal."; yield break; }
        double fee = Gameplay.Evaluate("industry.freightCost", best);
        double purchase = Gameplay.Evaluate("industry.purchaseCost", units, (int)cargo);
        if (!CanAfford(fee + purchase)) { Status = Economy.NoFunds; yield break; }
        expense.Value = fee + purchase;
        camp.Food += units;
        Status = $"Szerződéses ellátás teljesítve · {expense.Value:F1} eFt.";
    }
}
