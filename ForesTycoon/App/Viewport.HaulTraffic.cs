using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using ImGuiNET;

namespace ForesTycoon;

sealed partial class Viewport
{
    private static readonly Color Flow = Color.FromArgb(69, 230, 193);
    private static readonly Color QueueInk = Color.FromArgb(255, 184, 91);
    private int trafficTile = -1;
    private bool estateOnly;
    private bool TrafficOpen => interaction.ActiveTool == TerrainEditTool.TimberHaul && world.Logistics.Traffic.Visible;

    private void ShowTraffic(FleetTruck truck)
    {
        BeginTimberHaul();
        var view = world.Logistics.Traffic;
        view.Select(world.Logistics, truck);
        view.Visible = true;
        view.Network = estateOnly = false;
        trafficTile = -1;
        if (world.TryGetTileCenter(truck.Source.Tile, out var a) && world.TryGetTileCenter(view.Target, out var b)) {
            var gap = WorldToView(a, rotx, roty) - WorldToView(b, rotx, roty);
            float fit = Math.Min((Width - 465) / (Math.Abs(gap.X) + 2 * world.TileWidth),
                (Height - 295) / (Math.Abs(gap.Y) + 2 * world.TileHeight));
            FocusOn((a + b) * .5f, Math.Clamp(fit, 2, 33));
            screenX += 155 / zoom;
            screenY -= 28 / zoom;
        }
    }

    private void FocusTraffic(int tile)
    {
        if (world.TryGetTileCenter(tile, out var centre)) FocusOn(centre, Math.Max(zoom, 30));
    }

    private void SelectTrafficTile(int tile)
    {
        if (!estateOnly && world.Map.IsNetworkTile(tile)) trafficTile = tile;
    }

    private bool DrawTrafficPanel()
    {
        var l = world.Logistics;
        var view = l.Traffic;
        if (view.Source == null || !l.OwnTrucks.Exists(view.Includes)) { view.Visible = false; return false; }
        if (ImGui.SmallButton("Járatok")) { view.Visible = false; return false; }
        ImGui.SameLine();
        if (ImGui.SmallButton(estateOnly ? "Forgalom" : "Birtok")) estateOnly = !estateOnly;
        if (!estateOnly) {
            if (ImGui.RadioButton("Kijelölt járat", !view.Network)) { view.Network = false; trafficTile = -1; }
            ImGui.SameLine();
            if (ImGui.RadioButton("Teljes úthálózat", view.Network)) view.Network = true;
            PlainText.Colored(HaulInk(Flow), "→ Szabad út");
            ImGui.SameLine();
            PlainText.Colored(HaulInk(QueueInk), "/// Sor    O Rakodó");
        }
        var trucks = l.OwnTrucks.Where(view.Includes).ToArray();
        var target = l.MillAt(view.Target);
        string name = target == null ? $"Sarang #{l.StackAt(view.Target)?.Id}" : target.Kind.Label();
        ImGui.SeparatorText($"Sarang #{view.Source.Id} → {name}");
        PlainText.Wrapped($"{trucks.Length} kamion · {trucks.Sum(t => t.Vehicle?.CargoAmount ?? 0):0.#} m³ úton");
        int waiting = trucks.Count(t => HaulTraffic.Queued(t.Vehicle));
        if (ImGui.Button($"Sor · {waiting} kamion") && trucks.FirstOrDefault(t => HaulTraffic.Queued(t.Vehicle)) is {} first)
            FocusTraffic(first.Vehicle.Traffic.Tile);
        foreach (var group in trucks.Where(t => HaulTraffic.Queued(t.Vehicle)).GroupBy(t => t.Vehicle.Traffic.Reason))
            PlainText.Colored(HaulInk(QueueInk), $"{group.Count()} × {group.Key}");
        if (view.Source.Volume <= 0) ImGui.TextWrapped("Üres a sarang. Utánpótlásra vár.");
        else if (l.StackAt(view.Target)?.FreeSpace <= 0) ImGui.TextWrapped("A cél megtelt. Szállíts el fát a fogadó sarangról.");
        else if (trucks.Any(t => t.Vehicle?.RouteBlocked == true)) ImGui.TextWrapped("Nincs járható út. Ellenőrizd a burkolatot és a terhelést.");
        if (view.Samples == 0) PlainText.Wrapped($"A járaton átadva · {trucks.Sum(t => t.DeliveredOnOrder):0.#} m³");
        else if (view.Before is {} before && view.After is {} after) {
            PlainText.Wrapped($"Átvétel · {before.Volume:0.#} → {after.Volume:0.#} m³");
            PlainText.Wrapped($"Átlagos sor · {before.MeanQueue:0.0} → {after.MeanQueue:0.0} kamion");
        } else {
            PlainText.Wrapped($"Átvétel · {view.Volume:0.#} m³ / {view.Samples} lépés");
            if (view.Samples < HaulTraffic.Window) ImGui.ProgressBar((float)view.Samples / HaulTraffic.Window, new(-1, ImGui.GetFrameHeight()),
                view.Before.HasValue ? "Mérés építés után" : "Mérés folyamatban");
        }
        End("A", view.Source.Tile);
        End("B", view.Target);
        if (!estateOnly && trafficTile >= 0) {
            ImGui.SeparatorText($"Érintett járatok · #{trafficTile}");
            foreach (var group in l.Hauls)
                if (group.Any(t => Array.IndexOf(t.Vehicle.Route, trafficTile) >= 0) &&
                    ImGui.SmallButton($"#{group.Key.Source} → #{group.Key.Target}")) ShowTraffic(group.First());
        }
        return true;

        void End(string letter, int site)
        {
            var docks = l.DestinationDocks(site);
            int busy = 0, other = 0;
            foreach (int dock in docks) {
                var owner = l.Vehicles.Vehicles.FirstOrDefault(v => !v.Transit && !v.Traffic.DockQueued &&
                    (v.TransportState == VehicleTransportState.Loading && v.Route[0] == dock ||
                     v.TransportState == VehicleTransportState.Unloading && v.Route[^1] == dock));
                if (owner == null && !l.ForwarderAt(dock)) continue;
                busy++;
                if (!view.Includes(owner?.FleetOwner)) other++;
            }
            ImGui.PushID(letter);
            ImGui.Separator();
            if (ImGui.SmallButton($"{letter} · {busy}/{docks.Count} foglalt")) FocusTraffic(site);
            if (other > 0) { ImGui.SameLine(); PlainText.Disabled($"Másik fuvar · {other}"); }
            if (ImGui.SmallButton("Második bekötés")) BeginAccess(site, false);
            ImGui.SameLine();
            if (ImGui.SmallButton("Külön rakodóhely")) BeginAccess(site, true);
            ImGui.PopID();
        }
    }

    private void BuildTrafficOverlay(OrderOverlay o)
    {
        var l = haulOwner;
        var view = l.Traffic;
        if (view.Source == null || estateOnly) return;
        o.Network = view.Network;
        o.Bays.UnionWith(l.DestinationDocks(view.Source.Tile));
        o.Bays.UnionWith(l.DestinationDocks(view.Target));
        foreach (var v in l.Vehicles.Vehicles) {
            bool selected = view.Includes(v.FleetOwner);
            if (!selected && !view.Network) continue;
            bool reverse = !v.Transit && v.TransportState == VehicleTransportState.Returning;
            if (v.RouteBlocked || v.Broken) {
                v.GetSegment(v.RoutePosition, out int a, out int b, out float fraction);
                o.Blocked.Add(fraction < .5f ? a : b);
            }
            if (HaulTraffic.Queued(v) && v.Traffic.Tile is >= 0 and var held)
                o.Queue[held] = o.Queue.GetValueOrDefault(held) + 1;
            if (view.Network && v.LocalCargo && !v.Transit) {
                o.Bays.Add(v.Route[0]);
                o.Bays.Add(v.Route[^1]);
            }
            for (int i = 1; i < v.Route.Length; i++) {
                int from = v.Route[i-1], to = v.Route[i];
                var edge = reverse ? (to, from) : (from, to);
                if (selected || !o.Flow.ContainsKey(edge)) o.Flow[edge] = selected;
            }
        }
    }

    private void DrawTrafficLabels()
    {
        var view = haulOwner.Traffic;
        if (estateOnly || view.Source == null) return;
        var o = world.Orders;
        PlaceWorldLabel(view.Source.Tile, $"A · Sarang #{view.Source.Id}", SelectionStyle.Sand, out _);
        PlaceWorldLabel(view.Target, $"B · {haulOwner.MillAt(view.Target)?.Kind.Label() ?? "Sarang"}", Flow, out _);
        foreach (int tile in o.Blocked) PlaceWorldLabel(tile, "! Akadály", SelectionStyle.Clay, out _);
        foreach (var (tile, count) in o.Queue.OrderByDescending(pair => pair.Value).Take(zoom < 20 ? 4 : 12))
            PlaceWorldLabel(tile, $"{count} kamion vár", QueueInk, out _);
    }
}
