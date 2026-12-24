using System;

namespace ForesTycoon;

// A train from a depot brings a plant what it runs short of and takes its product back to be sold.
internal sealed partial class ForestryLogistics
{
    private static readonly IndustrySupply[] railSupplies =
        [IndustrySupply.Labour, IndustrySupply.Kaolin, IndustrySupply.Chemicals, IndustrySupply.Coal];

    /// <summary>Whether an automatic purchase stays within the credit; the world owning the balance sets it.</summary>
    internal Func<double, bool> CanAfford = _ => true;

    internal Depot DepotAt(int tile) => Depots.Find(d => Array.IndexOf(d.Footprint, tile) >= 0);

    /// <summary>Whether a train from this station has anything to carry to the plant: timber from a landing, supplies from a depot.</summary>
    private bool Serves(int origin, Sawmill mill) =>
        DepotAt(origin) != null ? mill.Kind != ForestIndustry.EstateSawmill : mill.TakesWood;

    private int SupplyRoom(Sawmill mill, IndustrySupply cargo) => !mill.Accepts(cargo) ? 0 :
        cargo == IndustrySupply.ConstructionMaterials ? mill.Works.MaterialNeeded :
        Math.Max(0, (int)Gameplay.Evaluate("industry.storageLimit") - mill.SupplyLevel(cargo));

    private int UnsoldProduct(Sawmill mill) => !mill.Accepts(IndustrySupply.Export) ? 0 :
        (int)Math.Floor(mill.Output - mill.Shipped - InTransit(mill.TileId, IndustrySupply.Export));

    /// <summary>Buys the supply the plant has least of, on the way included. Loads nothing when it all fits no more or there are no funds.</summary>
    private void LoadSupply(RailLine line, Sawmill mill)
    {
        var cargo = IndustrySupply.ConstructionMaterials;
        if (!mill.Accepts(cargo)) {
            int lowest = int.MaxValue;
            foreach (var kind in railSupplies) {
                if (!mill.Accepts(kind)) continue;
                int level = mill.SupplyLevel(kind) + InTransit(mill.TileId, kind);
                if (level < lowest) (cargo, lowest) = (kind, level);
            }
            if (lowest == int.MaxValue) return;
        }
        int units = Math.Min((int)RailLine.SupplyCapacity, SupplyRoom(mill, cargo) - InTransit(mill.TileId, cargo));
        if (units < 1) return;
        double cost = Gameplay.Evaluate("industry.purchaseCost", units, (int)cargo);
        if (!CanAfford(cost)) return;
        RunningCosts += cost;
        mill.Accounts = mill.Accounts with { Purchases = mill.Accounts.Purchases + cost };
        (line.Supply, line.Cargo) = (cargo, units);
    }

    /// <summary>At the plant: unloads what fits, and loads the product once the wagon is empty.</summary>
    private void ExchangeAtPlant(RailLine line, Sawmill mill)
    {
        if (line.Supply is { } cargo) {
            int units = Math.Min((int)line.Cargo, SupplyRoom(mill, cargo));
            mill.Restock(cargo, units);
            line.Cargo -= units;
            if (line.Cargo > 0) return;
            line.Supply = null;
        }
        int product = Math.Min((int)RailLine.SupplyCapacity, UnsoldProduct(mill));
        if (product < 1) return;
        (line.Supply, line.Cargo, line.Value) = (IndustrySupply.Export, product, Payout(mill, product));
    }

    /// <summary>Back at the depot: sells the product. Supplies the plant had no room for are lost.</summary>
    private void SellAtDepot(RailLine line, Sawmill mill)
    {
        if (line.Supply == IndustrySupply.Export) {
            mill.Shipped += (int)line.Cargo;
            Income += line.Value;
            mill.Accounts = mill.Accounts with { Sales = mill.Accounts.Sales + line.Value };
        }
        (line.Supply, line.Cargo, line.Value) = (null, 0, 0);
    }
}
