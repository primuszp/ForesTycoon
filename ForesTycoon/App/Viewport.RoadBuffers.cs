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

    private int accessSite = -1;
    private bool extraBay;
    private RoadNetworkPlan.AccessOffer accessOffer;
    private string accessMessage;

    private void BeginAccess(int site, bool extra)
    {
        SelectTool(TerrainEditTool.Road);
        accessSite = site;
        extraBay = extra;
        interaction.PreviewAccess = (a, b) => {
            accessOffer = RoadNetworkPlan.AccessOffer.Create(world, site, extra, a, b, interaction.RoadSurface);
            accessMessage = accessOffer == null ? "Húzz új, járható utat a jelölt hely és a hálózat között." : null;
        };
        if (world.TryGetTileCenter(site, out var centre)) FocusOn(centre, System.Math.Max(zoom, 30));
    }

    private void DrawAccess()
    {
        ImGui.TextWrapped(extraBay ? "Külön rakodóhely · Kösd a jelölt helyet az úthálózatba." :
            "Második bekötés · Vezess új ágat a meglévő rakodóhoz.");
        if (world.Orders.Candidates.Count == 0) ImGui.TextWrapped("Nincs alkalmas hely ezen a végponton.");
        if (accessOffer is {} offer) {
            ImGui.TextWrapped($"#{offer.From} → #{offer.To} · {offer.Quote.Cost:N0} eFt · {offer.Quote.Timber:0.#} m³ fa");
            ImGui.TextWrapped(offer.Shared ? "Közös bejárat vagy szűkület marad." : "Új állóhely. A kihajtást a forgalom szabályozza.");
            if (HudTheme.PrimaryButton("Építés jóváhagyása")) {
                if (offer.Surface == interaction.RoadSurface && offer.TryQueue(world)) {
                    BeginTimberHaul(resumeTraffic: true);
                    return;
                }
                accessOffer = null;
                accessMessage = "A terv megváltozott. Jelöld ki újra a bekötést.";
            }
        }
        if (accessMessage != null) ImGui.TextWrapped(accessMessage);
        if (ImGui.Button("Mégse · vissza a járathoz")) BeginTimberHaul(resumeTraffic: true);
    }

    private RoadNetworkPlan.Estimate RoadEstimate(int from, int to)
    {
        var key = (world.Map, from, to, interaction.RoadSurface, interaction.Bend, world.Map.NavigationVersion, world.Forest.EditRevision,
            world.Logistics.OrderSiteVersion, world.Tuning);
        if (!key.Equals(strokeKey)) {
            strokeEstimate = RoadNetworkPlan.Inspect(world, from, to, interaction.RoadSurface, interaction.Bend);
            strokeKey = key;
        }
        return strokeEstimate;
    }

    private void DrawRoadEstimate(int from, int to)
    {
        var e = RoadEstimate(from, to);
        bool afford = world.CanAfford(e.Cost);
        HudTheme.IconText(GameIcon.Road, $"{SurfaceName(interaction.RoadSurface)} · {StrokeLength(world.RoadPreviewCount)} · ~{e.Cost:N0} eFt · {HudTheme.Timber(e.Timber)} fa",
            afford ? null : HudTheme.Bad);
        if (e.Opens.Tiles > 0) HudTheme.IconText(GameIcon.Forestry, OpeningText(e.Opens));
        if (e.InvalidTile >= 0 && world.Map.IsRail(e.InvalidTile) && world.Logistics.NearStation(e.InvalidTile)) ImGui.TextWrapped(ForestryLogistics.CrossingNearStation);
        else if (e.InvalidTile >= 0) ImGui.TextWrapped($"Akadály a(z) #{e.InvalidTile} csempén. Fordítsd meg a kanyart (Tab), vagy módosítsd a nyomvonalat.");
        else if (!e.HasLanding) ImGui.TextWrapped("Nincs szabad saranghely a kitermelt fához.");
        else if (!afford) ImGui.TextWrapped("Nincs rá fedezet, a hitelkeret sem elég.");
        else ImGui.TextDisabled(e.Connected ? "Csatlakozik az úthálózathoz" : "Különálló útszakasz");
    }

    /// <summary>What the stroke opens up: new ground in a buffer zone, its standing timber and compartments it gives an entrance.</summary>
    private string OpeningText(ForestryLogistics.Opening o) =>
        $"Feltár: +{o.Tiles * world.TileArea / 10000:0.#} ha · {HudTheme.Timber(o.Timber)} élőfa" + (o.Compartments > 0 ? $" · +{o.Compartments} részlet" : "");

    private static string SurfaceName(RoadPaving surface) => surface switch {
        RoadPaving.Asphalt => "Aszfaltút", RoadPaving.Dirt => "Földút", _ => "Makadámút"
    };

    /// <summary>Tiles as the player thinks of them: metres along the stroke.</summary>
    private string StrokeLength(int tiles) => $"{tiles * System.Math.Sqrt(world.TileArea):N0} m";

    /// <summary>What the mouse and keys do with an open road or rail stroke, in one quiet line.</summary>
    private void DrawStrokeHints(bool chains)
    {
        string bend = world.Map.StrokeBends(interaction.StrokeAnchor, world.HoveredTileId) ? "Tab: kanyar fordítása" : "Tab: kanyar (sarkos nyomvonalnál)";
        ImGui.TextDisabled(chains ? $"{bend}  ·  Esc vagy jobb klikk: lánc vége" : bend);
    }

    private void DrawNetworkPlanner()
    {
        if (networkPlan != null && (!networkPlan.IsCurrent(world) || networkPlan.Paving != interaction.RoadSurface)) {
            networkPlan = null;
            networkMessage = "A pálya vagy a burkolat megváltozott. Kérj új tervet.";
        }
        if (networkPlan == null) {
            if (HudTheme.PrimaryButton("Hálózatterv")) PreviewNetwork();
            if (networkMessage != null) ImGui.TextWrapped(networkMessage);
            return;
        }

        ImGui.BeginGroup();
        ImGui.TextColored(HudTheme.AmberAccent, $"Hálózatterv  ·  ~{networkPlan.Cost:N0} eFt");
        ImGui.TextUnformatted($"{networkPlan.TileCount} csempe  ·  {networkPlan.Junctions} csomópont");
        ImGui.EndGroup();
        if (ImGui.GetContentRegionAvail().X > 820) ImGui.SameLine(0, 28);
        ImGui.BeginGroup();
        ImGui.TextUnformatted("Az útba eső fákat kivágjuk.");
        ImGui.TextWrapped("Ha elfogy a pénz, a kész szakaszok megmaradnak.");
        ImGui.EndGroup();
        if (ImGui.GetContentRegionAvail().X > 820) ImGui.SameLine(ImGui.GetWindowWidth() - 260);
        if (ImGui.Button("Mégse")) { networkPlan = null; return; }
        ImGui.SameLine();
        if (HudTheme.PrimaryButton("Hálózat építése")) {
            networkMessage = networkPlan.TryQueue(world)
                ? "Építés kiadva. A kitermelt fa sarangra kerül."
                : "A nyomvonal vagy az ár megváltozott. Kérj új tervet.";
            networkPlan = null;
        }
    }

    private void PreviewNetwork()
    {
        networkPlan = RoadNetworkPlan.Create(world, interaction.RoadSurface);
        networkMessage = networkPlan == null ? "Nincs hely két járható kereszteződésnek." : null;
        if (networkPlan == null) return;
        var (min, max) = networkPlan.Bounds;
        var area = RuntimeHud.PlanArea(Width, Height, toolbarBottom);
        FocusBounds(min, max, area.Width, area.Height);
        screenX += (Width - area.Left - area.Right) * .5 / zoom;
        screenY += (area.Top + area.Bottom - Height) * .5 / zoom;
    }

    private void UpdateRoadSurvey()
    {
        roadSurveys.BeginFrame((world.Map, world.Map.NavigationVersion, world.Forest.EditRevision, world.Tuning));
        if (!showRoadBuffers && !showForestry && !world.Map.IsNetworkTile(pinnedTile >= 0 ? pinnedTile : world.HoveredTileId)) return;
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
