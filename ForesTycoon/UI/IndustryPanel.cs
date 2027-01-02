using System;
using ImGuiNET;

namespace ForesTycoon;

internal static class IndustryPanel
{
    internal static string CargoName(IndustrySupply cargo) => cargo switch { IndustrySupply.ConstructionMaterials => "Építőanyag", IndustrySupply.Labour => "Munkaerő",
        IndustrySupply.Kaolin => "Kaolin", IndustrySupply.Chemicals => "Vegyszer", _ => "Szén" };
    internal static string ProductName(ForestIndustry kind) => kind switch { ForestIndustry.PaperMill => "Papír", ForestIndustry.PowerPlant => "Erőművi teljesítés",
        ForestIndustry.KaolinPit => "Kaolin", ForestIndustry.ChemicalWorks => "Vegyszer", ForestIndustry.CoalMine => "Szén", ForestIndustry.PrintWorks => "Papír", _ => "Fűrészáru" };

    internal static void Draw(SimulationWorld world, Sawmill mill)
    {
        var inventory = world.Logistics.Inventory;
        if (!inventory.Mills.TryGetValue(mill.TileId, out var stock)) return;
        ImGui.PushID(mill.TileId);
        HudTheme.IconText(GameIcon.Sawmill, $"{mill.Kind.Label()} #{mill.TileId}");
        if (mill.Works is { } works) {
            ImGui.TextUnformatted(works.MaterialNeeded > 0 ? $"Építés · hiányzó anyag {works.MaterialNeeded}, úton {world.Logistics.InTransit(mill.TileId, IndustrySupply.ConstructionMaterials)}" :
                works.Operational ? $"Üzemi állapot {works.Condition:P0}" : $"Kivitelezés · a jelenlegi időjárással még {works.WorkRemaining * world.Logistics.OutdoorWorkTimeFactor(mill.TileId):F1} s");
            if (works.Operational && works.Condition < 1 && ImGui.SmallButton($"Felújítás · {(1 - works.Condition) * world.Logistics.Gameplay.Evaluate("industry.renovationCost"):N1} eFt"))
                world.QueuePlantRenovation(mill.TileId);
        }
        if (mill.Works != null && mill.AcceptsWood)
            ImGui.TextUnformatted(mill.Kind switch { ForestIndustry.Sawmill => "Átvett választék · fűrészrönk", ForestIndustry.PaperMill => "Átvett választék · papírfa", _ => "Átvett választék · energetikai fa" });
        if (mill.AcceptsWood) ImGui.TextUnformatted($"Átvett rönk {HudTheme.Timber(stock.Received)} · készleten {HudTheme.Timber(stock.Stock)} · feldolgozva {HudTheme.Timber(stock.Processed)}");
        if (world.Logistics.YearlyDemand(mill) is double demand and > 0) {
            ImGui.TextUnformatted($"Idén átvett {HudTheme.Timber(stock.YearReceived)} · teljes áron évente {HudTheme.Timber(demand)}");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Az éves kereslet fölötti fát az üzem olcsóbban veszi át. A keret március 1-jén újraindul.");
        }
        string product = ProductName(mill.Kind);
        int storage = (int)world.Logistics.Gameplay.Evaluate("industry.storageLimit");
        if (mill.Product != null) {
            int held = (int)Math.Floor(stock.Output - stock.Shipped);
            ImGui.TextUnformatted($"{product} · készlet {held} / {storage} egység{(held >= storage ? " · megtelt, a termelés áll" : "")}");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("A készletet bérfuvar vagy innen induló kisvasút viszi az árut használó üzembe. Beszerzési ára nincs, csak a fuvar kerül pénzbe.");
        }
        else if (mill.Buys != null) {
            int open = (int)Math.Floor(stock.Output - stock.Shipped);
            ImGui.TextUnformatted($"{product} · még {open} / {storage} egységet vesz át{(open == 0 ? " · most nem vásárol" : "")}");
            if (ImGui.IsItemHovered()) PlainText.Tooltip($"Az eladási bérfuvar és az üzemtől ide vezetett kisvasút hozza a terméket, amíg van rá kereslet. A kisvasútnál előbb a vevő állomását jelöld ki, utána az üzemét. A vevő {ForestryLogistics.BuyerPremium - 1:P0} felárat fizet a telephelyi árhoz képest.");
        }
        else ImGui.TextUnformatted($"{product} · {stock.Output:F1} egység");
        foreach (var cargo in Enum.GetValues<IndustrySupply>()) {
            if (!mill.Accepts(cargo)) continue;
            if (cargo == IndustrySupply.Export) {
                if (ImGui.SmallButton($"Eladás · {world.Logistics.ContractSize} egység (szabad {stock.Output - stock.Shipped - world.Logistics.InTransit(mill.TileId, IndustrySupply.Export):F0})")) world.QueueIndustrySupply(mill.TileId, cargo);
                if (ImGui.IsItemHovered()) PlainText.Tooltip(world.Logistics.OpenMills.Exists(m => m.Buys == mill.Kind && m.SourceStock >= world.Logistics.ContractSize)
                    ? "A térképi vevőhöz megy felárral, ha út vezet oda." : "A telephelyen kel el, alapáron.");
                continue;
            }
            if (ImGui.SmallButton($"{CargoName(cargo)} +{world.Logistics.ContractSize} ({(cargo == IndustrySupply.ConstructionMaterials ? mill.Works.MaterialNeeded : stock.SupplyLevel(cargo))})")) world.QueueIndustrySupply(mill.TileId, cargo);
            if (ImGui.IsItemHovered()) PlainText.Tooltip(world.Logistics.OpenMills.Exists(m => m.Product == cargo && m.SourceStock >= world.Logistics.ContractSize)
                ? "A térképi forrásüzemből jön, ha út vezet onnan: beszerzési ára nincs, csak a fuvardíj."
                : "Szerződéses közúti ellátás a telephelyről. A beszerzési árat és a fuvardíjat a szabályprojekt számolja.");
        }
        if (mill.Kind != ForestIndustry.EstateSawmill && !mill.Trades) {
            ImGui.TextUnformatted($"Átadott késztermék {stock.Shipped} · egyenleg {world.Balance:F1} eFt");
            PlainText.Wrapped($"Beszerzés {stock.Accounts.Purchases:F1} · kifizetett fuvardíj {stock.Accounts.Freight:F1} · értékesítés {stock.Accounts.Sales:F1} eFt");
            foreach (var (id, load) in inventory.Trucks) {
                if (load.Freight is not { Leg: not FreightLeg.Leave } order || order.Mill != mill.TileId) continue;
                string name = order.Cargo == IndustrySupply.Export ? product : CargoName(order.Cargo);
                PlainText.Wrapped($"#{id} · {name} {(order.Units > 0 ? order.Units : load.Amount):F0} · {(load.Blocked ? "útra vár" : order.Leg == FreightLeg.Collect ? "érte megy" : load.State switch { VehicleTransportState.Loading => "rakodik", VehicleTransportState.Unloading => "lerakodik", _ => "úton" })} · fuvardíj {order.Fee:F1} eFt" +
                    (order.Cargo == IndustrySupply.Export ? $" · átvételkor {order.Sale:F1} eFt" : ""));
            }
        }
        ImGui.PopID();
    }
}
