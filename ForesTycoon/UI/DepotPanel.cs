using ImGuiNET;
using System;
using System.Linq;

namespace ForesTycoon;

internal static class DepotPanel
{
    internal static void DrawHauls(SimulationWorld world, Action<int> focus = null, Action<FleetTruck> select = null)
    {
        var l = world.Logistics;
        foreach (var group in l.Hauls) {
            var (source, target) = group.Key;
            string name = l.MillAt(target) is {} mill ? $"{mill.Kind.Label()} #{target}" : $"Sarang #{l.StackAt(target)?.Id}";
            ImGui.PushID($"haul-{source}-{target}");
            if (ImGui.TreeNode($"Sarang #{source} → {name} · {group.Count()} autó###line")) {
                PlainText.Wrapped($"Úton {group.Sum(t => t.Vehicle?.CargoAmount ?? 0):0.##} m³ · aktív autók átadása {group.Sum(t => t.DeliveredOnOrder):0.##} m³");
                if (select != null && ImGui.Button("Forgalom és fejlesztés")) select(group.First());
                if (ImGui.SmallButton("Mind haza"))
                    foreach (var t in group.Where(t => !t.HomeRequested)) world.QueueSendHome(t.Id, true);
                foreach (var t in group) {
                    if (t.Vehicle is not {} v) continue;
                    string state = t.HomeRequested ? "Hazahívva" : v.Broken ? "Javításra vár" :
                        v.RouteBlocked ? "Nincs járható út" : l.TruckHeld(t) ? "Vezérlő tartja" : l.AwaitsLoader(t) ? "A rakodógépre vár" :
                        RuntimeHud.TrafficStatus(v) is { } traffic ? (v.Traffic.Wait > 0 ? $"{traffic} · {v.Traffic.Wait:0} s" : traffic) :
                        t.YieldingBay ? "Helyet ad az utánpótlásnak" : t.Phase == TruckPhase.ToWork ? "A rakodóhoz tart" : v.TransportState switch {
                            VehicleTransportState.Returning => "Visszaút", VehicleTransportState.Unloading => "Lerakodik",
                            VehicleTransportState.Hauling => "Szállít", VehicleTransportState.Loading => "Rakodik",
                            _ => l.AvailableFor(t) > 0 ? "Indulásra vár" : "Utánpótlásra vár"
                        };
                    ImGui.PushID(t.Id);
                    PlainText.Wrapped($"#{t.Id} · {state} · {v.CargoAmount:0.##} m³");
                    if (v.RouteChanges > 0) PlainText.Disabled($"Útvonalváltások · {v.RouteChanges}");
                    if (v.Traffic.RoadDelay)
                        PlainText.Wrapped($"Fennakadás a(z) #{v.Traffic.Tile} csempén. Ellenőrizd a kerülőutat vagy a burkolatot.");
                    if (focus != null && ImGui.SmallButton("Térképen")) {
                        v.GetSegment(v.RoutePosition, out int from, out int to, out float fraction);
                        focus(v.Traffic.Wait > 0 && v.Traffic.Tile >= 0 ? v.Traffic.Tile : fraction < .5f ? from : to);
                    }
                    if (!t.HomeRequested) {
                        if (focus != null) ImGui.SameLine();
                        if (ImGui.SmallButton("Hazahívás")) world.QueueSendHome(t.Id, true);
                    }
                    ImGui.PopID();
                }
                ImGui.TreePop();
            }
            ImGui.PopID();
        }
    }

    internal static void DrawLandings(SimulationWorld world)
    {
        var fleet = world.Logistics;
        foreach (var stack in fleet.OwnStacks) {
            int capacity = stack.Capacity;
            ImGui.PushID(stack.Id);
            ImGui.SeparatorText($"{fleet.StackName(stack)} · {stack.Volume:0.#} m³ készlet");
            if (stack.Grades.Total.Volume > 0)
                ImGui.TextUnformatted($"Fűrészrönk {stack.Grades.Sawlog.Volume:0.#} · papírfa {stack.Grades.Pulp.Volume:0.#} · energetikai fa {stack.Grades.Fuel.Volume:0.#} m³ · értéke {stack.Value:N0} eFt");
            if (stack.Loader) ImGui.TextUnformatted("Rakodógép dolgozik itt: daru nélküli kocsi is rakodhat.");
            else if (fleet.IsRoadLanding(stack.Tile)) {
                ImGui.BeginDisabled(!world.CanAfford(fleet.LoaderPrice));
                if (ImGui.Button($"Rakodógép vásárlása · {fleet.LoaderPrice:N0} eFt")) world.QueueLandingLoader(stack.Tile);
                ImGui.EndDisabled();
                ImGui.SameLine();
            }
            if (stack.Siding != null) ImGui.TextUnformatted("Kitérős rakodó: a kocsik nem a közúton rakodnak.");
            else if (world.SidingPrice(stack.Tile) is { } price) {
                string closed = world.Locked(DevelopmentTree.Yard);
                ImGui.BeginDisabled(closed != null || !world.CanAfford(price));
                if (ImGui.Button($"Kitérő építése · {price:N0} eFt")) world.QueueLandingSiding(stack.Tile);
                ImGui.EndDisabled();
                if (closed != null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PlainText.Tooltip(closed);
            } else ImGui.NewLine();
            ImGui.SetNextItemWidth(130);
            ImGui.InputInt("Üzemi keret (m³, 0 = korlátlan)", ref capacity, 1, 10);
            if (ImGui.IsItemDeactivatedAfterEdit())
                world.QueueLandingCapacity(stack.Tile, capacity);
            ImGui.PopID();
        }
    }

    internal static void Draw(SimulationWorld world, bool editOrders = false, Action<FleetTruck> select = null)
    {
        var disasters = world.Disasters;
        DrawHauls(world, select: select);
        var fleet = world.Logistics;
        if (fleet.OwnTrucks.Count + fleet.Railways.Count + fleet.OwnMachines.Count > 0 && ImGui.TreeNode("Járatok eredménye")) {
            // Supply trains are left out: their product is the plant's sale, not the haul's.
            var rows = fleet.OwnTrucks.Select(t => (Name: $"{t.Name} #{t.Id}", Account: t.Ledger))
                .Concat(fleet.TimberLines.Select(r => (Name: $"Kisvasút · sarang #{fleet.StackAt(r.From).Id}", Account: r.Ledger)));
            foreach (var (name, a) in rows.OrderByDescending(r => r.Account.Profit)) {
                bool feeder = a.Earned == 0 && a.Moved > 0;
                PlainText.Colored(feeder ? HudTheme.Muted : a.Profit < 0 ? HudTheme.Bad : HudTheme.Parchment, feeder
                    ? $"{name} · gyűjtőjárat · {a.Moved:0.#} m³ · költség {a.Cost:N0} eFt"
                    : $"{name} · idén {a.Profit:N0} eFt · {a.Moved:0.#} m³ · tavaly {a.LastProfit:N0} eFt");
            }
            // Forest machines sell nothing: their row is what the extraction cost and how far it carried.
            foreach (var m in fleet.OwnMachines) {
                var a = m.Ledger;
                string name = $"{m.Name} #{m.Id} · közelítés";
                PlainText.Colored(HudTheme.Muted, a.Moved > 0
                    ? $"{name} · {a.Moved:0.#} m³ · átlag {a.MeanCarry * fleet.TileMetres:0} m · {a.Cost / a.Moved:0.#} eFt/m³"
                    : $"{name} · idén még nem hordott · költség {a.Cost:N0} eFt");
            }
            ImGui.TreePop();
        }
        if (disasters.Fires.Count > 0)
            PlainText.Colored(new System.Numerics.Vector4(1f, .55f, .2f, 1f), $"Erdőtűz · {disasters.Fires.Count} csempe ég, {disasters.BurnedTiles} leégett");
        if (world.Logistics.Offices.Count > 0 && ImGui.TreeNode("Erdészetek és erdészek")) {
            ForestryOfficePanel.Draw(world);
            ImGui.TreePop();
        }
        foreach (var depot in world.Logistics.OwnDepots) {
            if (depot.Hall != null) continue;
            int used = fleet.Occupied(depot), places = fleet.Places(depot);
            if (!ImGui.TreeNode($"{(editOrders ? "Gépbeszerzés és szerviz" : "Szerviz")} · telephely #{depot.TileId} · {used} / {places} hely###depot{depot.TileId}")) continue;
            ImGui.TextWrapped("Minden jármű egy férőhelyet foglal, munka közben is. A tűzoltóautó a csarnokban áll.");
            bool full = fleet.FreeYard(depot) == null;
            if (full && editOrders) PlainText.Wrapped(fleet.FullSite(depot));
            ImGui.BeginDisabled(full);
            if (editOrders) foreach (var (type, name) in new[] { (FleetVehicleType.Processor, "Processzor"), (FleetVehicleType.Forwarder, "Forwarder"), (FleetVehicleType.Skidder, "Vonszoló (Timberjack)"), (FleetVehicleType.Truck, "Darus rönkszállító"), (FleetVehicleType.Semi, "Nyerges szerelvény (daru nélkül)"), (FleetVehicleType.CraneRear, "Hátsódarus kocsi"), (FleetVehicleType.OldTruck, "Régi teherautó"), (FleetVehicleType.FireTruck, "Tűzoltóautó") })
                if (ImGui.SmallButton($"{name} vásárlása · {world.Logistics.PurchasePrice(type):N0} eFt"))
                    world.QueuePurchase(depot.TileId, type);
            ImGui.EndDisabled();
            foreach (var m in world.Logistics.OwnMachines)
                if (m.Home?.Site == depot) {
                    Service(m.Id, false, m.Kind == ForestMachineKind.Harvester ? "Processzor" : m.Skidder ? "Vonszoló" : "Forwarder", m.Upkeep);
                    if (m.LastLoadedRoute is { } route && ImGui.TreeNode($"Legutóbbi rakott út · #{m.Id}")) {
                        PlainText.Wrapped($"Indulás #{route.From}, érkezés #{route.To} · {route.Cargo:F1} m³");
                        PlainText.Wrapped($"Választott ág · köztes csempe #{route.Via} · {Estimate(route.Selected)}");
                        if (m.LastHaulActual is { } actual) {
                            string phase = actual.Arrived ? "Megérkezett" :
                                m.State == ForestMachineState.Driving && m.Goal == ForestMachineState.Unloading ? "Úton" : "Megszakítva";
                            PlainText.Wrapped($"{phase} · tényleges menetidő {actual.Seconds:F2} s · fogyasztás {actual.Litres:F2} l");
                        } else ImGui.TextDisabled("Ehhez a fuvarhoz nincs mért adat.");
                        if (route.Shorter is { } shorter) {
                            PlainText.Wrapped($"Rövidebb ág · {Estimate(shorter)}");
                            ImGui.TextWrapped("A gép a kisebb összesített útválasztási költségű ágat követi.");
                        }
                        ImGui.TreePop();
                    }
                    if (editOrders) Order(m.Id, false, m.Kind == ForestMachineKind.Harvester, m.Working);
                }
            foreach (var t in world.Logistics.OwnTrucks)
                if (t.Home?.Site == depot) {
                    Service(t.Id, true, t.Name, t.Upkeep);
                    if (editOrders) Order(t.Id, true, false, t.Phase != TruckPhase.Parked);
                    if (t.Source != null) {
                        bool repeat = t.RepeatHaul;
                        if (ImGui.Checkbox($"Állandó járat #{t.Id} · várakozás a következő tételre", ref repeat))
                            world.QueueRepeatHaul(t.Id, repeat);
                    }
                }
            foreach (var fire in disasters.Trucks)
                if (fire.Home == depot.TileId) {
                    string phase = fire.Phase switch {
                        FireTruckPhase.Driving => "úton a tűzhöz", FireTruckPhase.Fighting => "olt",
                        FireTruckPhase.Returning => "visszatér", _ => "a gépszínben" };
                    ImGui.TextUnformatted($"Tűzoltóautó #{fire.Id} · {phase} · víz {fire.Water:F1} m³");
                    if (fire.Phase == FireTruckPhase.Parked && disasters.Fires.Count > 0) {
                        ImGui.SameLine();
                        if (ImGui.SmallButton($"Kiküldés a legközelebbi tűzhöz##fire{fire.Id}")) world.QueueDispatchFireTruck(fire.Id);
                    }
                }
            PlainText.Wrapped(world.Logistics.Status);
            ImGui.TreePop();
        }

        if (editOrders && world.Logistics.OwnStacks.Count > 0 && ImGui.TreeNode("Rakodók · befogadóképesség és rakodógép")) {
            DrawLandings(world);
            ImGui.TreePop();
        }

        void Order(int id, bool truck, bool processor, bool working)
        {
            ImGui.PushID($"{truck}/{id}");
            if (working) {
                if (ImGui.SmallButton("Vissza a telephelyre")) world.QueueSendHome(id, truck);
            } else if (ImGui.TreeNode("Munkára küldés")) {
                var sources = processor ? world.Logistics.OwnSites.Select(s => s.Tiles.FirstOrDefault(t => world.Logistics.DesignatedTimber(t) > 0, -1)).Where(t => t >= 0)
                    : world.Logistics.OwnStacks.Select(s => s.Tile);
                foreach (int tile in sources) {
                    if (ImGui.TreeNode(processor ? $"Vágásterület · #{tile}" : $"Berakás · #{tile} ({world.Logistics.StackAt(tile).Volume:F1} m³)")) {
                        foreach (var target in world.Logistics.OwnStacks)
                            if (target.Tile != tile && ImGui.SmallButton($"Lerakás · #{target.Tile}" + (world.Logistics.Railways.Exists(r => r.From == target.Tile) ? " · kisvasút → üzem" : "")))
                                world.QueueSendVehicle(id, tile, target.Tile, truck);
                        foreach (var mill in world.Logistics.OpenMills)
                            if (mill.AcceptsWood && ImGui.SmallButton($"{mill.Kind.Label()} · #{mill.TileId}"))
                                world.QueueSendVehicle(id, tile, mill.TileId, truck);
                        ImGui.TreePop();
                    }
                }
                ImGui.TreePop();
            }
            ImGui.PopID();
        }

        static string Estimate(HaulRouteEstimate route)
        {
            string time = route.Seconds is double seconds ? $" · becsült menetidő {seconds:F2} s" : "";
            return $"{route.Segments} szakasz{time} · útválasztási költség {route.Score:F2} pont";
        }

        void Service(int id, bool truck, string name, VehicleUpkeep upkeep)
        {
            ImGui.TextUnformatted($"{name} #{id} · kopás {upkeep.Wear:P1}");
            ImGui.SameLine();
            if (upkeep.ServiceBooked) ImGui.TextUnformatted("Szerviz előjegyezve");
            else if (ImGui.SmallButton($"Szerviz##{name}{id}")) world.QueueFleetService(id, truck);
        }
    }
}
