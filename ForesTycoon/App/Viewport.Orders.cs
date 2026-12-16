using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using OpenTK.Mathematics;
using ImGuiNET;
using NVec2 = System.Numerics.Vector2;
using NVec4 = System.Numerics.Vector4;

namespace ForesTycoon
{
    /// <summary>
    /// Giving orders on the map, Transport Tycoon style: the vehicle's "Utasítás" button turns the cursor into a target
    /// picker. Valid targets glow on the ground; the tile under the cursor is green or red with the reason beside the
    /// cursor; a route preview runs from the vehicle (or the picked source) to the cursor. Vehicles at work show their
    /// routes while the vehicles window is open, the one under the mouse in the window strongly. Every stack carries a
    /// label with its number and volume.
    /// </summary>
    sealed partial class Viewport
    {
        private static readonly Color ProcessorColour = Color.FromArgb(240, 176, 48);
        private static readonly Color ForwarderColour = Color.FromArgb(120, 200, 96);
        private static readonly Color TruckColour = Color.FromArgb(110, 176, 236);
        // The vehicle row under the mouse in the vehicles window ("m12" / "t3"), to draw its route strongly.
        private string hoveredFleetRow;
        // Route previews are searched when their ends change, not every frame.
        private readonly record struct OrderPreviewKey(int Kind, int From, int To, bool Truck, int Actor, int MachineKind);
        private readonly SlicedPreviewCache<OrderPreviewKey, object> orderPreviews = new();
        private const string CheckingRoute = "Útvonal ellenőrzése…";
        private (int Tile, OrderTargetState State, string Reason) hoverCheck = (-1, OrderTargetState.Pending, null);

        private int[] CachedRoute(int from, int to, bool truck, ForestMachine machine = null, FleetTruck unit = null)
        {
            var logistics = world.Logistics;
            machine ??= SendMachine; unit ??= SendTruckUnit;
            var key = new OrderPreviewKey(0, from, to, truck, truck ? unit?.Id ?? -1 : machine?.Id ?? -1, (int?)machine?.Kind ?? -1);
            return orderPreviews.Request(key, result => BoxPreview<int[]>(r => truck
                ? logistics.PreviewTruckRouteWork(from, to, unit, r) : logistics.PreviewMachinePathWork(from, to, machine, r), result),
                out var value) ? (int[])value : null;
        }

        private static IEnumerable<int> BoxPreview<T>(Func<WorkResult<T>, IEnumerable<int>> query, WorkResult<object> output)
        {
            var result = new WorkResult<T>();
            foreach (int unit in query(result)) yield return unit;
            output.Value = result.Value;
        }

        private ForestMachine SendMachine => sendTruck ? null : world.Logistics?.Machines.Find(m => m.Id == sendVehicleId);
        private FleetTruck SendTruckUnit => sendTruck ? world.Logistics?.Trucks.Find(t => t.Id == sendVehicleId) : null;

        private int SendVehicleTile()
        {
            if (SendMachine is { } m) return m.Tile;
            if (SendTruckUnit is { } t)
            {
                if (t.Vehicle != null) { t.Vehicle.GetSegment(t.Vehicle.RoutePosition, out int from, out _, out _); return from; }
                var docks = world.Logistics.Depots.Count > 0 ? t.Home.TileId : -1;
                return docks;
            }
            return -1;
        }

        private OrderTargetState CheckPick(int tile, out string reason)
        {
            int source = sendSource, vehicleTile = SendVehicleTile(); bool needsDestination = sendNeedsDestination, truck = sendTruck;
            var machine = SendMachine; var unit = SendTruckUnit;
            var key = new OrderPreviewKey(needsDestination ? source < 0 ? 2 : 3 : 1, source < 0 ? vehicleTile : source, tile,
                truck, sendVehicleId, (int?)machine?.Kind ?? -1);
            bool ready = orderPreviews.Request(key, result => BoxPreview<string>(r =>
                CheckPickWork(tile, source, needsDestination, truck, vehicleTile, machine, unit, r), result), out var value);
            reason = (string)value;
            if (!ready) return OrderTargetState.Pending;
            return reason == null ? OrderTargetState.Valid : OrderTargetState.Invalid;
        }

        private IEnumerable<int> CheckPickWork(int tile, int source, bool needsDestination, bool truck, int vehicleTile,
            ForestMachine machine, FleetTruck unit, WorkResult<string> result)
        {
            var logistics = world.Logistics;
            if (tile < 0 || !needsDestination && machine == null) { result.Value = ""; yield break; }
            var work = !needsDestination ? logistics.CheckProcessorStackWork(machine, tile, result)
                : source < 0 ? logistics.CheckSourceWork(tile, truck, vehicleTile, machine, result)
                : logistics.CheckDestinationWork(source, tile, truck, machine, unit, result);
            foreach (int step in work) yield return step;
        }

        /// <summary>Rebuilds what the ground shows for orders; called once per frame before the world is drawn.</summary>
        private void UpdateOrderOverlay()
        {
            orderPreviews.BeginFrame((world.Map, world.Map.NavigationVersion, world.Logistics.OrderSiteVersion, world.Tuning));
            world.Orders.Clear();
            hoverCheck = (-1, OrderTargetState.Pending, null);
            // A fast-forward host may finish a tick and start another in the same frame. Read-only previews
            // must keep progressing between simulation slices; edits and world replacement remain barriers.
            if (world.CommandPending || world.GenerationPending || world.IsFaulted) return;
            if (interaction.ActiveTool is TerrainEditTool.RailTrack or TerrainEditTool.RailStation) { DrawRailOverlay(); return; }
            if (interaction.ActiveTool == TerrainEditTool.Road && accessSite >= 0) {
                world.Orders.Candidates.AddRange(RoadNetworkPlan.AccessTiles(world, accessSite, extraBay));
                if (accessOffer is {} offer && offer.Map == world.Map)
                    world.Orders.Routes.Add((world.Map.BuildRoadPlan(world.Map.Tiles[offer.From], world.Map.Tiles[offer.To])
                        .Select(step => step.TileId).ToArray(), SelectionStyle.Sand, true));
                return;
            }
            if (interaction.ActiveTool == TerrainEditTool.TimberHaul) { BuildTimberHaulOverlay(); return; }
            try { BuildOrderOverlay(); }
            finally { orderPreviews.Advance(64); }
        }

        private void BuildOrderOverlay()
        {
            var o = world.Orders;
            o.Clear();
            var logistics = world.Logistics;
            if (logistics == null) return;
            if (interaction.ActiveTool == TerrainEditTool.SendVehicle && sendVehicleId >= 0)
            {
                // Valid kinds of target glow: stacks always; mills and other stacks as destinations.
                foreach (var stack in logistics.Stacks) if (stack.Tile != sendSource) o.Candidates.Add(stack.Tile);
                if (sendNeedsDestination && sendSource >= 0) foreach (var mill in logistics.Mills) o.Candidates.AddRange(mill.Footprint);
                int hover = world.HoveredTileId;
                o.Hover = hover;
                o.HoverState = CheckPick(hover, out var reason);
                hoverCheck = (hover, o.HoverState, reason);
                Color colour = sendTruck ? TruckColour : SendMachine?.Kind == ForestMachineKind.Harvester ? ProcessorColour : ForwarderColour;
                if (sendSource >= 0)
                {
                    int[] toSource = CachedRoute(SendVehicleTile(), sendSource, sendTruck && SendTruckUnit?.Vehicle == null ? false : sendTruck);
                    if (toSource != null) o.Routes.Add((toSource, Color.FromArgb(150, 150, 150), false));
                }
                if (hover >= 0)
                {
                    int from = sendSource >= 0 ? sendSource : SendVehicleTile();
                    int[] preview = from >= 0 ? CachedRoute(from, hover, sendTruck && sendSource >= 0) : null;
                    if (preview != null && o.HoverState != OrderTargetState.Pending)
                        o.Routes.Add((preview, o.HoverState == OrderTargetState.Valid ? colour : SelectionStyle.Clay, true));
                }
                return;
            }
            if (!showVehicles) return;
            // Orders at work: processors to their stack, forwarders and trucks from source to destination.
            foreach (var m in logistics.Machines)
            {
                if (!m.Working) continue;
                bool strong = hoveredFleetRow == "m" + m.Id;
                if (m.Kind == ForestMachineKind.Harvester && m.Target != null)
                {
                    if (m.Path != null && m.Path.Length > 1) o.Routes.Add((m.Path, ProcessorColour, strong));
                    if (strong) o.Candidates.Add(m.Target.Tile);
                }
                else if (m.Source != null)
                {
                    var route = CachedRoute(m.Source.Tile, m.Destination, false, machine: m);
                    if (route != null) o.Routes.Add((route, ForwarderColour, strong));
                }
            }
            foreach (var t in logistics.Trucks)
            {
                if (t.Source == null) continue;
                var route = CachedRoute(t.Source.Tile, t.Destination, true, unit: t);
                if (route != null) o.Routes.Add((route, TruckColour, hoveredFleetRow == "t" + t.Id));
            }
        }

        /// <summary>Beside the cursor while picking: the step, what is under it, and why a red tile cannot be chosen.</summary>
        private void DrawOrderTooltip()
        {
            if (interaction.ActiveTool != TerrainEditTool.SendVehicle || sendVehicleId < 0 || imgui.WantCaptureMouse) return;
            var logistics = world.Logistics;
            int hover = world.HoveredTileId;
            ImGui.BeginTooltip();
            string who = sendTruck ? $"Rönkszállító #{sendVehicleId}" : SendMachine?.Kind == ForestMachineKind.Harvester ? $"Processzor #{sendVehicleId}" : $"Forwarder #{sendVehicleId}";
            string step = !sendNeedsDestination ? "Fogadó sarang" : sendSource < 0 ? "1/2 · Forrás sarang" : "2/2 · Cél: sarang vagy fűrészmalom";
            ImGui.TextColored(HudTheme.AmberAccent, $"{who} — {step}");
            if (hover >= 0)
            {
                var stack = logistics.StackAt(hover);
                if (stack != null) ImGui.Text($"Sarang #{stack.Id}: {HudTheme.Timber(stack.Volume)}, {stack.Value:N0} eFt");
                else if (logistics.MillAt(hover) != null) ImGui.Text("Fűrészmalom: itt eladja a fát.");
                if (hoverCheck.Tile != hover || hoverCheck.State == OrderTargetState.Pending) ImGui.TextColored(HudTheme.Muted, CheckingRoute);
                else if (hoverCheck.State == OrderTargetState.Invalid) ImGui.TextColored(HudTheme.Bad, string.IsNullOrEmpty(hoverCheck.Reason) ? "Ide nem küldhető." : hoverCheck.Reason);
                else ImGui.TextColored(HudTheme.Good, sendNeedsDestination && sendSource >= 0 && stack == null && logistics.MillAt(hover) == null
                    ? "Kattints: itt új sarang kezdődik." : "Kattints a kiválasztáshoz.");
            }
            ImGui.TextDisabled("Esc · mégse");
            ImGui.EndTooltip();
        }

        /// <summary>Screen position of a world point, or false when it is behind the camera.</summary>
        private bool WorldToScreen(Vector3 point, out NVec2 screen)
        {
            Vector4 clip = new Vector4(point, 1) * (modelView * projection);
            screen = default;
            if (clip.W <= 1e-5f) return false;
            float x = clip.X / clip.W, y = clip.Y / clip.W;
            if (x < -1.2f || x > 1.2f || y < -1.2f || y > 1.2f) return false;
            screen = new NVec2((x * 0.5f + 0.5f) * Width, (0.5f - y * 0.5f) * Height);
            return true;
        }

        /// <summary>A small label over every stack: its number and volume (and value when hovered).</summary>
        private void DrawStackLabels()
        {
            if (interaction.ActiveTool == TerrainEditTool.TimberHaul) { DrawHaulLabels(); return; }
            var logistics = world.Logistics;
            if (logistics == null) return;
            DrawStatusPlates();
            foreach (var stack in logistics.Stacks) {
                if (interaction.ActiveTool == TerrainEditTool.Inspect && world.HoveredTileId != stack.Tile &&
                    logistics.Railways.Exists(r => r.From == stack.Tile)) continue;
                PlaceWorldLabel(stack.Tile, stack.Volume > 0.05f ? $"#{stack.Id} · {stack.Volume:F0} m³" : $"#{stack.Id} · üres", SelectionStyle.Sand, out _);
            }
        }

        /// <summary>A plate over every truck or forest machine that has stood still for a while, with the reason it waits.</summary>
        private void DrawStatusPlates()
        {
            if (world.Environment == null) return;
            double time = world.Environment.Time;
            bool Shown(int key) => stalledSince.TryGetValue(key, out double since) && time - since >= StatusPlateSeconds;
            foreach (var truck in world.Logistics.Trucks)
            {
                var vehicle = truck.Vehicle;
                if (vehicle?.Route == null || vehicle.Route.Length == 0 || !Shown(truck.Id)) continue;
                vehicle.GetSegment(vehicle.RoutePosition, out int tile, out _, out _);
                var (reason, _) = VehicleStatus(vehicle);
                PlaceWorldLabel(tile, $"Rönkszállító #{truck.Id} · {reason}", vehicle.RouteBlocked ? ProblemColour : ProcessorColour, out _);
            }
            foreach (var machine in world.Logistics.Machines)
            {
                if (!Shown(-machine.Id - 1) || MachineWaitReason(machine) is not {} reason) continue;
                string name = machine.Kind == ForestMachineKind.Harvester ? "Processzor" : "Forwarder";
                PlaceWorldLabel(machine.Tile, $"{name} #{machine.Id} · {reason}", machine.PathBlocked ? ProblemColour : ProcessorColour, out _);
            }
        }

        // Seconds of game time a vehicle stands still before its plate appears: short stops at a stack stay unlabelled.
        private const double StatusPlateSeconds = 10;
        private static readonly Color ProblemColour = Color.FromArgb(226, 131, 107);
    }
}
