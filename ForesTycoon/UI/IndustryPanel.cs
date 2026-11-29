using System;
using ImGuiNET;

namespace ForesTycoon;

internal static class IndustryPanel
{
    internal static void Draw(SimulationWorld world, Sawmill mill)
    {
        var inventory = world.Logistics.Inventory;
        if (!inventory.Mills.TryGetValue(mill.TileId, out var stock)) return;
        int paperOnTrucks = 0;
        foreach (var load in inventory.Trucks.Values)
            if (load.Freight is { Cargo: IndustrySupply.Export } export && export.Mill == mill.TileId) paperOnTrucks += (int)load.Amount;
        ImGui.PushID(mill.TileId);
        HudTheme.IconText(GameIcon.Sawmill, $"{mill.Kind.Label()} #{mill.TileId}");
        if (mill.AcceptsWood) ImGui.TextUnformatted($"Átvett rönk {HudTheme.Timber(stock.Received)} · készleten {HudTheme.Timber(stock.Stock)} · feldolgozva {HudTheme.Timber(stock.Processed)}");
        string product = mill.Kind switch { ForestIndustry.PaperMill => "Papír", ForestIndustry.PowerPlant => "Erőművi teljesítés", _ => "Fűrészáru" };
        ImGui.TextUnformatted($"{product} · {stock.Output:F1} egység");
        foreach (var cargo in Enum.GetValues<IndustrySupply>()) {
            if (!mill.Accepts(cargo)) continue;
            if (cargo == IndustrySupply.Export) {
                if (ImGui.SmallButton($"Eladás · {world.Logistics.ContractSize} egység (szabad {stock.Output - stock.Shipped - paperOnTrucks:F0})")) world.QueueIndustrySupply(mill.TileId, cargo);
                continue;
            }
            string label = cargo switch { IndustrySupply.Labour => "Munkaerő", IndustrySupply.Kaolin => "Kaolin", IndustrySupply.Chemicals => "Vegyszer", _ => "Szén" };
            if (ImGui.SmallButton($"{label} +{world.Logistics.ContractSize} ({stock.SupplyLevel(cargo)})")) world.QueueIndustrySupply(mill.TileId, cargo);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Szerződéses közúti ellátás a telephelyről. A beszerzési árat és a fuvardíjat a szabályprojekt számolja.");
        }
        if (mill.Kind == ForestIndustry.PaperMill) {
            ImGui.TextUnformatted($"Átadott papír {stock.Shipped} · egyenleg {world.Balance:F1} eFt");
            ImGui.TextWrapped($"Beszerzés {stock.Accounts.Purchases:F1} · kifizetett fuvardíj {stock.Accounts.Freight:F1} · papíreladás {stock.Accounts.Sales:F1} eFt");
            foreach (var (id, load) in inventory.Trucks) {
                if (load.Freight is not { } order || order.Mill != mill.TileId) continue;
                string name = order.Cargo switch { IndustrySupply.Export => "Papír", IndustrySupply.Labour => "Munkaerő", IndustrySupply.Kaolin => "Kaolin", IndustrySupply.Chemicals => "Vegyszer", _ => "Szén" };
                ImGui.TextWrapped($"#{id} · {name} {load.Amount:F0} · {(load.Blocked ? "útra vár" : "úton")} · fuvardíj {order.Fee:F1} eFt" +
                    (order.Cargo == IndustrySupply.Export ? $" · átvételkor {order.Sale:F1} eFt" : ""));
            }
        }
        ImGui.PopID();
    }
}
