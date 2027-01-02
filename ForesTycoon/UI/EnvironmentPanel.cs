using ForesTycoon.Ecology;
using ImGuiNET;
using System;
using System.Linq;

namespace ForesTycoon;

/// <summary>What the living world is doing (season, water, drought, fire danger, forest, losses) and the events that test it.
/// The game's test window and the editor's live diorama show the same panel; every event is a journalled command.</summary>
internal sealed class EnvironmentPanel
{
    internal readonly record struct Census(int Living, int Young, int Dead, double MeanAge, double Volume, double Supply, double Drought);
    private Census census;
    private double nextCensus;
    private string status = "";

    internal static Census Count(SimulationWorld world)
    {
        double year = world.Forest.ForestYear, age = 0, volume = 0, supply = 0, drought = 0;
        int living = 0, young = 0, dead = 0;
        foreach (var (_, patch) in world.Forest.IndividualTrees.Patches) {
            dead += patch.DeadTrees?.Count ?? 0;
            for (int i = 0; i < patch.Count; i++) {
                var tree = patch.Trees[i];
                float years = tree.Age(year);
                living++; age += years; volume += ForestTree.Volume(tree.At(year));
                if (years < 5) young++;
            }
        }
        int cells = Math.Max(1, world.Environment.CellCount);
        for (int id = 0; id < world.Environment.CellCount; id++) { supply += world.Environment.PeriodSupply(id); drought += world.Environment.Cell(id).Drought; }
        return new(living, young, dead, living == 0 ? 0 : age / living, volume, supply / cells, drought / cells);
    }

    internal static string FireDanger(double dryness) => dryness < .25 ? "alacsony" : dryness < .5 ? "közepes" : dryness < .65 ? "magas" : "nagyon magas";

    internal void Draw(GameWorld world)
    {
        // The census walks every tree: twice a second is enough for a reading.
        if (ImGui.GetTime() >= nextCensus) { census = Count(world); nextCensus = ImGui.GetTime() + .5; }
        var env = world.Environment; var disasters = world.Disasters;
        var date = new ForestWorkCalendar(world.Forest.ForestYear);
        string rain = env.RainRate > .05 ? $" · {env.RainRate:F0} mm/óra" : "";
        HudTheme.KeyValue("Dátum", $"{date.YearNumber}. év {WorkSeasons.MonthNames[date.Month - 1]} {date.DayOfMonth}.");
        HudTheme.KeyValue("Időjárás", $"{Viewport.WeatherName(env.Preset)} · {env.Temperature:F0} °C{rain}");
        HudTheme.KeyValue("Talaj vízellátása", $"{census.Supply:P0}");
        HudTheme.KeyValue("Aszálystressz", $"{census.Drought:P0}");
        double dryness = disasters.Dryness(-1);
        HudTheme.KeyValue("Tűzveszély", $"{FireDanger(dryness)} · {dryness:P0}");
        ImGui.Separator();
        HudTheme.KeyValue("Élő fák", $"{census.Living:N0} · átlagkor {census.MeanAge:F0} év");
        HudTheme.KeyValue("Csemete (5 év alatt)", $"{census.Young:N0}");
        HudTheme.KeyValue("Élőfakészlet", $"{census.Volume:N0} m³");
        HudTheme.KeyValue("Holtfa", $"{census.Dead:N0} törzs");
        ImGui.Separator();
        HudTheme.KeyValue("Erdőtűz", $"{disasters.Fires.Count} csempe ég, {disasters.BurnedTiles} leégett");
        HudTheme.KeyValue("Égett fakészlet", $"{disasters.BurnedVolume:N0} m³ · {disasters.BurnedValue:N0} eFt veszteség");
        ImGui.Separator();

        var g = world.Graphics;
        void Weather(WeatherPreset preset, int peak, int duration, string text) {
            if (preset == WeatherPreset.Snow) g.ExperimentalSnow = true;
            world.QueueWeather(preset, peak, duration); g.AutomaticWeather = true; status = text;
        }
        if (ImGui.Button("Aszály")) Weather(WeatherPreset.Drought, 0, -1, "Aszály: a talaj kiszárad, a csemeték pusztulnak, nő a tűzveszély.");
        ImGui.SameLine();
        if (ImGui.Button("Eső")) Weather(WeatherPreset.Rain, 25, 60, "Eső: a talaj telik, a tüzek kialszanak.");
        ImGui.SameLine();
        if (ImGui.Button("Vihar")) Weather(WeatherPreset.Storm, 60, 120, "Vihar: a fák hajlanak, a karcsúak kidőlnek.");
        ImGui.SameLine();
        if (ImGui.Button("Hóvihar")) Weather(WeatherPreset.Snow, 60, 120, "Hóvihar.");
        ImGui.SameLine();
        if (ImGui.Button("Hótörés")) {
            Weather(WeatherPreset.Snow, 60, 120, "Nehéz hó a koronákon: a karcsú fenyők törnek.");
            world.QueueDisturbance(DisturbanceTrigger.SnowLoad, -1);
        }
        if (ImGui.Button("Tűz")) {
            int tile = world.VisibleForestTileNearestCentre();
            if (tile >= 0) world.QueueDisturbance(DisturbanceTrigger.Fire, tile);
            status = tile >= 0 ? "Tűz a nézet közepén." : "Nincs erdő a nézetben.";
        }
        ImGui.SameLine();
        FireEngine(world);
        ImGui.SameLine();
        if (ImGui.Button("Törlés")) {
            world.QueueDisturbance(DisturbanceTrigger.ClearEffects, -1); Weather(WeatherPreset.Sunny, 0, 20, "Tüzek eloltva, derült idő.");
        }
        if (status.Length > 0) PlainText.Disabled(status);
    }

    private void FireEngine(GameWorld world)
    {
        var trucks = world.Disasters.Trucks;
        var halls = world.Logistics.OwnDepots.Where(d => d.Hall == null).ToArray();
        var depot = halls.FirstOrDefault(d => world.Logistics.FreePlaces(d) > 0);
        if (trucks.Count == 0) {
            ImGui.BeginDisabled(depot == null);
            if (ImGui.Button("Tűzoltóautó vásárlása")) { world.QueuePurchase(depot.TileId, FleetVehicleType.FireTruck); status = "Tűzoltóautó a gépudvaron."; }
            ImGui.EndDisabled();
            if (depot == null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PlainText.Tooltip(halls.Length == 0 ? "Előbb gépudvar kell, úttal az erdőig." : world.Logistics.FullSite(halls[0]));
            return;
        }
        var parked = trucks.FirstOrDefault(t => t.Phase == FireTruckPhase.Parked);
        ImGui.BeginDisabled(parked == null || world.Disasters.Fires.Count == 0);
        if (ImGui.Button("Tűzoltó riasztása")) { world.QueueDispatchFireTruck(parked.Id); status = "Tűzoltó riasztva a legközelebbi elérhető tűzhöz."; }
        ImGui.EndDisabled();
    }
}
