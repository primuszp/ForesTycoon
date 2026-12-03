using ImGuiNET;

namespace ForesTycoon;

internal static class DepotPanel
{
    internal static void Draw(SimulationWorld world, bool editOrders = false)
    {
        var disasters = world.Disasters;
        if (disasters.Fires.Count > 0)
            ImGui.TextColored(new System.Numerics.Vector4(1f, .55f, .2f, 1f), $"Erdőtűz · {disasters.Fires.Count} csempe ég, {disasters.BurnedTiles} leégett");
        foreach (var depot in world.Logistics.Depots) {
            if (!ImGui.TreeNode($"Gépbeszerzés és szerviz · telephely #{depot.TileId}")) continue;
            foreach (var (type, name) in new[] { (FleetVehicleType.Processor, "Processzor"), (FleetVehicleType.Forwarder, "Kihordó"), (FleetVehicleType.Truck, "Rönkszállító"), (FleetVehicleType.FireTruck, "Tűzoltóautó") })
                if (ImGui.SmallButton($"{name} vásárlása · {world.Logistics.PurchasePrice(type):N0} eFt"))
                    world.QueuePurchase(depot.TileId, type);
            foreach (var m in world.Logistics.Machines)
                if (m.Home == depot) {
                    Service(m.Id, false, m.Kind == ForestMachineKind.Harvester ? "Processzor" : "Kihordó", m.Upkeep);
                    if (m.LastLoadedRoute is { } route && ImGui.TreeNode($"Legutóbbi rakott út · #{m.Id}")) {
                        ImGui.TextWrapped($"Indulás #{route.From}, érkezés #{route.To} · {route.Cargo:F1} m³");
                        ImGui.TextWrapped($"Választott ág · köztes csempe #{route.Via} · {Estimate(route.Selected)}");
                        if (m.LastHaulActual is { } actual) {
                            string phase = actual.Arrived ? "Megérkezett" :
                                m.State == ForestMachineState.Driving && m.Goal == ForestMachineState.Unloading ? "Úton" : "Megszakítva";
                            ImGui.TextWrapped($"{phase} · tényleges menetidő {actual.Seconds:F2} s · fogyasztás {actual.Litres:F2} l");
                        } else ImGui.TextDisabled("Ehhez a fuvarhoz nincs mért adat.");
                        if (route.Shorter is { } shorter) {
                            ImGui.TextWrapped($"Rövidebb ág · {Estimate(shorter)}");
                            ImGui.TextWrapped("A gép a kisebb összesített útválasztási költségű ágat követi.");
                        }
                        ImGui.TreePop();
                    }
                    if (editOrders) Order(m.Id, false, m.Kind == ForestMachineKind.Harvester, m.Working);
                }
            foreach (var t in world.Logistics.Trucks)
                if (t.Home == depot) {
                    Service(t.Id, true, "Rönkszállító", t.Upkeep);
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
                        FireTruckPhase.Returning => "visszatér", _ => "a telephelyen" };
                    ImGui.TextUnformatted($"Tűzoltóautó #{fire.Id} · {phase} · víz {fire.Water:F1} m³");
                    if (fire.Phase == FireTruckPhase.Parked && disasters.Fires.Count > 0) {
                        ImGui.SameLine();
                        if (ImGui.SmallButton($"Kiküldés a legközelebbi tűzhöz##fire{fire.Id}")) world.QueueDispatchFireTruck(fire.Id);
                    }
                }
            ImGui.TextWrapped(world.Logistics.Status);
            ImGui.TreePop();
        }

        if (world.Logistics.Stacks.Count > 0 && ImGui.TreeNode("Rakodók befogadóképessége")) {
            foreach (var stack in world.Logistics.Stacks) {
                int capacity = stack.Capacity;
                ImGui.TextUnformatted($"#{stack.Tile} · {stack.Volume:F1} m³ készlet");
                if (stack.Grades.Total.Volume > 0)
                    ImGui.TextUnformatted($"Fűrészrönk {stack.Grades.Sawlog.Volume:F2} · papírfa {stack.Grades.Pulp.Volume:F2} · energetikai fa {stack.Grades.Fuel.Volume:F2} m³");
                if (ImGui.InputInt($"Üzemi keret (m³, 0 = korlátlan)##{stack.Id}", ref capacity, 1, 10, ImGuiInputTextFlags.EnterReturnsTrue))
                    world.QueueLandingCapacity(stack.Tile, capacity);
            }
            ImGui.TreePop();
        }

        void Order(int id, bool truck, bool processor, bool working)
        {
            ImGui.PushID($"{truck}/{id}");
            if (working) {
                if (ImGui.SmallButton("Vissza a telephelyre")) world.QueueSendHome(id, truck);
            } else if (ImGui.TreeNode("Munkára küldés")) {
                foreach (var source in world.Logistics.Stacks) {
                    if (processor) {
                        if (ImGui.SmallButton($"Kitermelés a #{source.Tile} saranghoz"))
                            world.QueueSendVehicle(id, source.Tile, -1, false);
                    } else if (ImGui.TreeNode($"Berakás · #{source.Tile} ({source.Volume:F1} m³)")) {
                        foreach (var target in world.Logistics.Stacks)
                            if (target != source && ImGui.SmallButton($"Lerakás · #{target.Tile}"))
                                world.QueueSendVehicle(id, source.Tile, target.Tile, truck);
                        foreach (var mill in world.Logistics.Mills)
                            if (mill.AcceptsWood && ImGui.SmallButton($"{mill.Kind.Label()} · #{mill.TileId}"))
                                world.QueueSendVehicle(id, source.Tile, mill.TileId, truck);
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
