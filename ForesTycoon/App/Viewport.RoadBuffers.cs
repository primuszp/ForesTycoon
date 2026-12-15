using ImGuiNET;

namespace ForesTycoon;

sealed partial class Viewport
{
    private readonly SlicedPreviewCache<int, RoadTimberSurvey> roadSurveys = new(1, 300);
    private RoadTimberSurvey roadSurvey;
    private bool showRoadBuffers;

    private RoadNetworkPlan networkPlan;
    private string networkMessage;
    private object strokeKey;
    private RoadNetworkPlan.Estimate strokeEstimate;

    private void DrawRoadEstimate(int from, int to)
    {
        var key = (world.Map, from, to, interaction.RoadSurface, world.Map.NavigationVersion, world.Forest.EditRevision,
            world.Logistics.OrderSiteVersion, world.Tuning);
        if (!key.Equals(strokeKey)) {
            strokeEstimate = RoadNetworkPlan.Inspect(world, from, to, interaction.RoadSurface);
            strokeKey = key;
        }
        var e = strokeEstimate;
        HudTheme.IconText(GameIcon.Road, $"{world.RoadPreviewCount} csempe · ~{e.Cost:N0} eFt · {e.Timber:0.#} m³ fa");
        if (e.InvalidTile >= 0) ImGui.TextWrapped($"Akadály a(z) #{e.InvalidTile} csempén. Módosítsd a nyomvonalat.");
        else if (!e.HasLanding) ImGui.TextWrapped("Nincs szabad saranghely a kitermelt fához.");
        else ImGui.TextDisabled(e.Connected ? "Csatlakozik az úthálózathoz" : "Különálló útszakasz");
    }

    private void DrawNetworkPlanner()
    {
        if (networkPlan != null && (!networkPlan.IsCurrent(world) || networkPlan.Paving != interaction.RoadSurface)) {
            networkPlan = null;
            networkMessage = "A pálya vagy a burkolat megváltozott. Kérj új tervet.";
        }
        if (networkPlan == null) {
            if (ImGui.Button("Hálózatterv")) {
                networkPlan = RoadNetworkPlan.Create(world, interaction.RoadSurface);
                networkMessage = networkPlan == null ? "Nincs hely két járható kereszteződésnek." : null;
            }
            if (networkMessage != null) ImGui.TextWrapped(networkMessage);
            return;
        }

        ImGui.TextUnformatted($"{networkPlan.TileCount} csempe · {networkPlan.Junctions} csomópont · ~{networkPlan.Cost:N0} eFt");
        ImGui.TextWrapped("Az építés kivágja az útba eső fákat. Ha elfogy a pénz, a kész szakaszok megmaradnak.");
        if (ImGui.Button("Hálózat építése")) {
            networkMessage = networkPlan.TryQueue(world)
                ? "Építés kiadva. A kitermelt fa sarangra kerül."
                : "A nyomvonal vagy az ár megváltozott. Kérj új tervet.";
            networkPlan = null;
        }
        ImGui.SameLine();
        if (ImGui.Button("Mégse")) networkPlan = null;
    }

    private void UpdateRoadSurvey()
    {
        roadSurveys.BeginFrame((world.Map, world.Map.NavigationVersion, world.Forest.EditRevision, world.Tuning));
        if (!showRoadBuffers && !showForestry && !world.Map.IsNetworkTile(world.HoveredTileId)) return;
        if (roadSurveys.Request(0, world.RoadTimberSurveyWork, out var ready)) roadSurvey = ready;
        else roadSurvey = null;
        roadSurveys.Advance(1024);
    }

    private void DrawRoadBufferInfo(int tile)
    {
        HudTheme.KeyValue("Elérési puffer", $"{world.RoadBufferMetres(tile):0.#} m");
        HudTheme.KeyValue("Elérhető élő faanyag", roadSurvey != null && roadSurvey.TimberByRoad.TryGetValue(tile, out double volume)
            ? $"{volume:F1} m³" : "Számítás…");
    }
}
