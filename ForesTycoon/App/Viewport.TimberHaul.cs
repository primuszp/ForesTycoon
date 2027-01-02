using System;
using System.Collections.Generic;
using System.Drawing;
using ImGuiNET;
using Vec2 = System.Numerics.Vector2;

namespace ForesTycoon;

sealed partial class Viewport
{
    private readonly TimberHaulDraft haulDraft = new();
    private readonly CompartmentSelection haulBoundary = new() { Spotlight = false };
    private readonly SlicedPreviewCache<TimberHaulOrder,TimberHaulPreview> haulPreviews = new(capacity:12, refreshFrames:180);
    private ForestryLogistics haulOwner;
    private TimberHaulPreview haulView;
    private TimberHaulOrder viewedHaul;
    private string haulFeedback;
    private bool haulQueued, haulIssued;
    private int haulWorkTile = -1;
    private readonly List<RectangleF> haulLabelObstacles = new();
    private readonly List<(RectangleF Bounds, int Tile, HaulStop Step)> haulLabelTargets = new();
    private readonly Dictionary<int,int> haulSources = new();
    private int hoveredHaulLabel = -1;

    private void BeginTimberHaul(RailLine line = null, bool direct = false, bool resumeTraffic = false)
    {
        SelectTool(TerrainEditTool.TimberHaul);
        showVehicles = showManagement = showRailway = false;
        if (!resumeTraffic) world.Logistics.Traffic.Visible = false;
        ResetTimberHaul(line, direct);
    }

    // A new world (load, new map) replaces the logistics the draft was planned against.
    private void EnsureHaulOwner() { if (haulOwner != world.Logistics) ResetTimberHaul(); }
    private void ForgetHaulCheck() { haulFeedback = null; haulView = null; }

    private void ResetTimberHaul(RailLine line = null, bool direct = false)
    {
        haulOwner = world.Logistics;
        if (direct) haulDraft.BeginDirect(haulOwner);
        else haulDraft.Begin(haulOwner, line);
        haulPreviews.Clear();
        haulLabelTargets.Clear(); hoveredHaulLabel = -1;
        haulView = null; viewedHaul = null; haulWorkTile = -1;
        haulQueued = haulIssued = false; haulFeedback = null;
    }

    private CompartmentSelection HaulBoundary()
    {
        EnsureHaulOwner();
        int number = haulDraft.Order.Compartment;
        int tile = haulDraft.Order.Direct ? -1 : number > 0 && number <= haulOwner.Compartments.Count ? haulOwner.Compartments[number-1].Corners[0]
            : HaulHoverTile();
        haulBoundary.Select(world,tile);
        return haulBoundary;
    }

    private void PickHaulStop(int tile)
    {
        EnsureHaulOwner();
        if (haulOwner.Traffic.Visible) { SelectTrafficTile(tile); return; }
        if (haulQueued || haulIssued || haulDraft.Next == HaulStop.Review) return;
        tile = hoveredHaulLabel >= 0 ? hoveredHaulLabel : tile;
        if (tile < 0) return;
        haulFeedback = haulDraft.Pick(haulOwner,tile);
        hoveredHaulLabel = -1;
        haulView = null;
    }

    private int HaulHoverTile() => UiCapturesPointer ? -1 : hoveredHaulLabel >= 0 ? hoveredHaulLabel : world.HoveredTileId;

    private void UpdateHaulLabelHover(int x, int y)
    {
        hoveredHaulLabel = -1;
        if (haulDraft.Order == null) return;
        foreach (var target in haulLabelTargets)
            if (target.Step == haulDraft.Next && target.Bounds.Contains(x,y)) { hoveredHaulLabel = target.Tile; break; }
    }

    private static string HaulCarrierName(FleetVehicleType kind) => kind switch {
        FleetVehicleType.Truck => "Rönkszállító", FleetVehicleType.Train => "Kisvasút", _ => "Forwarder"
    };

    private void OpenTransportOverview()
    {
        showVehicles = showManagement = showRailway = false;
        world.Logistics.Traffic.Visible = false;
        SelectTool(TerrainEditTool.Inspect);
    }

    private void DrawTransportOverview()
    {
        var logistics = world.Logistics;
        ImGui.Separator();
        if (logistics.OwnDepots.Count == 0) {
            ImGui.TextWrapped("A telephelyről indulnak a gépek és a rönkszállítók.");
            if (ImGui.Button("Telephely elhelyezése")) SelectTool(TerrainEditTool.PlaceDepot);
        } else if (logistics.OwnStacks.Count == 0) {
            ImGui.TextWrapped("A járat indulásához jelölj ki sarangot egy út vagy közelítő nyom mellett.");
            if (ImGui.Button("Sarang kijelölése")) SelectTool(TerrainEditTool.PlaceStack);
        } else {
            PlainText.Wrapped($"{logistics.OwnStacks.Count} sarang  ·  {logistics.OwnTrucks.Count} rönkszállító  ·  {logistics.OpenMills.Count} üzem");
            PlainText.Wrapped(logistics.Status);
        }
        if (!showVehicles) {
            DrawActiveHauls();
            DepotPanel.DrawHauls(world, FocusTraffic, ShowTraffic);
        }
    }

    private void DrawTimberHaulTools()
    {
        EnsureHaulOwner();
        if (haulOwner.Traffic.Visible) {
            if (!DrawTrafficPanel()) OpenTransportOverview();
            return;
        }
        var order = haulDraft.Order;
        if (haulQueued && !world.HasQueuedOrRunningCommands) {
            var receipt = haulOwner.LastTimberHaul;
            haulQueued = false;
            haulIssued = receipt.Order == order && receipt.Accepted;
            haulFeedback = receipt.Order == order ? receipt.Message : haulOwner.Status;
        }
        ImGui.Separator();
        string source = order.Compartment > 0 ? $"#{order.Compartment} részlet" : "Részlet";
        string landing = order.StackId > 0 ? $"#{order.StackId} sarang" : "Sarang";
        string mill = haulOwner.MillAt(order.MillTile) is {} target ? $"{target.Kind.Label()} #{target.TileId}" : "Üzem";
        if (order.Direct && haulOwner.StackAt(order.MillTile) is {} b) mill = $"#{b.Id} sarang";
        var (step, total) = haulDraft.Step;
        string phase = haulIssued ? "Fuvar kiadva" : haulQueued ? "Ellenőrzés" : $"{step}. lépés / {total}";
        PlainText.Colored(HudTheme.AmberAccent, phase);
        ImGui.SameLine(0, 20);
        PlainText.Wrapped(order.Direct ? $"A · {landing} → B · {(order.MillTile < 0 ? "Cél" : mill)}" : $"{source} → {landing} → {mill}");
        string hint = haulDraft.Next switch {
            HaulStop.Compartment when haulOwner.Compartments.Count == 0 => "Előbb jelölj ki egy erdőrészletet a Gondoz menüben.",
            HaulStop.Compartment when haulSources.Count == 0 => "A részlet kezelési tervében adj ki gyérítést vagy kitermelést.",
            HaulStop.Compartment => "Kattints a kitermelésre kijelölt erdőrészletre.",
            HaulStop.Stack when haulOwner.Stacks.Count == 0 => "A Termel menüben jelöld ki a fogadó sarang helyét.",
            HaulStop.Stack when order.Direct => "Válaszd ki az induló sarangot a térképen vagy a listából.",
            HaulStop.Mill when order.Direct => "Válassz fogadóüzemet vagy másik sarangot.",
            HaulStop.Stack => "Kattints a sarangra, ahová a processzor hordja a fát.",
            HaulStop.Mill when !haulOwner.Mills.Exists(m => m.AcceptsWood) => "A fuvarhoz működő, faanyagot fogadó üzem szükséges.",
            HaulStop.Mill => "Kattints arra az üzemre, amely átveszi a sarang faanyagát.",
            _ => null
        };
        if (hint != null) PlainText.Wrapped(hint);

        if (!haulQueued && !haulIssued && !haulDraft.FromRailway && haulDraft.Next == HaulStop.Compartment && haulSources.Count > 0 &&
            ImGui.BeginCombo("##haul-parcel", "Erdőrészlet kiválasztása")) {
            foreach (var (number, tile) in haulSources)
                if (ImGui.Selectable($"Részlet #{number}")) { hoveredHaulLabel = -1; PickHaulStop(tile); }
            ImGui.EndCombo();
        }
        if (haulDraft.Next == HaulStop.Compartment && haulDraft.FromRailway) {
            if (ImGui.SmallButton("Másik útvonal")) ResetTimberHaul();
        }
        if (haulDraft.Next is HaulStop.Stack or HaulStop.Mill &&
            ImGui.BeginCombo("##haul-stop", haulDraft.Next == HaulStop.Stack ? "Sarang kiválasztása" : "Cél kiválasztása")) {
            int selected = -1;
            if (haulDraft.Next == HaulStop.Stack || order.Direct)
                foreach (var stack in haulOwner.Stacks)
                    if (stack.Id != order.StackId && ImGui.Selectable($"Sarang #{stack.Id} · {stack.Volume:0.##} m³")) selected = stack.Tile;
            if (haulDraft.Next == HaulStop.Mill)
                foreach (var site in haulOwner.Mills)
                    if (site.AcceptsWood && ImGui.Selectable($"{site.Kind.Label()} #{site.TileId}")) selected = site.TileId;
            ImGui.EndCombo();
            if (selected >= 0) { hoveredHaulLabel = -1; PickHaulStop(selected); return; }
        }
        if (!haulQueued && !haulIssued && haulDraft.Next != HaulStop.Compartment) {
            if (ImGui.Button(haulDraft.FromRailway ? "Másik részlet" : "Vissza egy ponttal")) {
                if (order.Direct && haulDraft.Next == HaulStop.Stack) { OpenTransportOverview(); return; }
                else haulDraft.Back();
                ForgetHaulCheck(); return;
            }
            ImGui.SameLine();
            if (ImGui.Button("Gépek kiválasztása")) ImGui.OpenPopup("##haul-crew");
            if (ImGui.BeginPopup("##haul-crew")) { DrawHaulCrew(); ImGui.EndPopup(); }
            if (haulDraft.Next == HaulStop.Review) {
                // Beside the other buttons: under the crew lines it fell below the edge of the strip at 720p.
                var crew = haulDraft.Order;
                bool ready = viewedHaul == crew && haulView?.Ready == true;
                ImGui.SameLine();
                ImGui.BeginDisabled(!ready || world.HasQueuedOrRunningCommands);
                if (HudTheme.PrimaryButton("Fuvar indítása")) {
                    world.QueueTimberHaul(crew); haulQueued = true; haulFeedback = null;
                }
                ImGui.EndDisabled();
            }
        }
        if (haulDraft.Next == HaulStop.Review) {
            var crew = haulDraft.Order;
            string processor = crew.ProcessorId < 0 ? "Nincs processzor" : $"Processzor #{crew.ProcessorId}";
            string carrier = crew.CarrierId < 0 ? "Nincs szállítójármű" : $"{HaulCarrierName(crew.Carrier)} #{crew.CarrierId}";
            ImGui.AlignTextToFramePadding();
            if (!crew.Direct) { PlainText.Colored(HaulInk(ProcessorColour),processor); ImGui.SameLine(); }
            PlainText.Colored(HaulInk(crew.Carrier == FleetVehicleType.Truck ? TruckColour : ForwarderColour),carrier);
            if (crew.Carrier == FleetVehicleType.Truck && !haulIssued && !haulQueued) {
                bool repeat = crew.Repeat ?? haulOwner.Trucks.Find(t => t.Id == crew.CarrierId)?.RepeatHaul == true;
                ImGui.SameLine(0, 20);
                if (ImGui.Checkbox("Állandó járat", ref repeat)) { haulDraft.SetRepeat(repeat); return; }
                if (crew.AdditionalTrucks != null) PlainText.Wrapped("További járművek · #" + string.Join(", #", crew.AdditionalTrucks));
                if (haulView is { PlannedLoad: > 0 } leg) {
                    PlainText.Wrapped(leg.Available > 0
                        ? $"#{crew.CarrierId} · {leg.PlannedLoad:0.##} m³/fuvar · kb. {Math.Ceiling(leg.Available / leg.PlannedLoad)} forduló egy autóval"
                        : "A rakodó utánpótlásra vár.");
                    if (leg.LimitTile >= 0) PlainText.Wrapped($"Korlátozó útszakasz · #{leg.LimitTile}");
                }
            }
            if (haulIssued) {
                if (haulOwner.TruckForHaul(order) is {} truck) {
                    if (HudTheme.PrimaryButton("Járat követése")) { ShowTraffic(truck); return; }
                    ImGui.SameLine();
                }
                if (ImGui.Button("Új fuvar")) ResetTimberHaul(direct: order.Direct);
            }
        }
        string message = haulQueued ? "A fuvar ellenőrzése…" : haulFeedback ?? haulView?.Problem;
        if (haulIssued && !haulOwner.HaulInService(order)) message = "A szállítójármű ezen a fuvaron már nem dolgozik.";
        else if (haulIssued && haulView is { Delivery:null, Problem: {} problem }) message = problem;
        if (message == null && viewedHaul != null && haulView == null) message = CheckingRoute;
        if (!string.IsNullOrEmpty(message)) {
            if (haulIssued && haulDraft.Next == HaulStop.Review && ImGui.CalcTextSize(message).X < ImGui.GetWindowWidth() - 320) {
                ImGui.SameLine(0, 18);
                ImGui.AlignTextToFramePadding();
            }
            PlainText.Wrapped(message);
            if (message == ForestryLogistics.NeedsLoader) foreach (int tile in new[] { haulOwner.Stacks.Find(s => s.Id == order.StackId)?.Tile ?? -1, order.MillTile })
                if (haulOwner.StackAt(tile) is { Loader: false } bare && ImGui.Button($"Rakodógép építése · #{bare.Id} rakodó · {haulOwner.LoaderPrice:N0} eFt")) world.QueueLandingLoader(tile);
        }
    }

    private void DrawHaulCrew()
    {
        var order = haulDraft.Order;
        if (!order.Direct) {
            ImGui.SeparatorText("Részlettől a sarangig");
            if (!haulOwner.Machines.Exists(m => m.Kind == ForestMachineKind.Harvester)) ImGui.TextDisabled("A telephelyen vásárolhatsz processzort.");
            foreach (var m in haulOwner.Machines) {
                if (m.Kind != ForestMachineKind.Harvester) continue;
                string task = m.Target != null ? $"jelenleg → #{m.Target.Id} sarang" : m.Working ? "jelenleg → üzem" : "szabad";
                if (ImGui.Selectable($"Processzor #{m.Id} · {task}",order.ProcessorId == m.Id)) {
                    haulDraft.SelectProcessor(m.Id); ForgetHaulCheck();
                }
            }
        }
        ImGui.SeparatorText("Első szállítójármű");
        foreach (var line in haulOwner.Railways)
            if (!order.Direct && haulOwner.StackAt(line.From) is { } stop && (order.StackId <= 0 || order.StackId == stop.Id) &&
                (order.MillTile < 0 || order.MillTile == line.To))
                Carrier(FleetVehicleType.Train, stop.Id, $"→ #{line.To} · {haulOwner.TrainCapacity(line):0} m³");
        if (haulOwner.Trucks.Count == 0 && haulOwner.Railways.Count == 0 && !haulOwner.Machines.Exists(m => m is { Kind: ForestMachineKind.Forwarder, Skidder: false }))
            ImGui.TextDisabled("A telephelyen vásárolhatsz szállítójárművet.");
        foreach (var t in haulOwner.Trucks)
            Carrier(FleetVehicleType.Truck,t.Id,t.Phase == TruckPhase.Parked ? "szabad" : "fuvarban",t.Name);
        foreach (var m in haulOwner.Machines)
            if (!order.Direct && m is { Kind: ForestMachineKind.Forwarder, Skidder: false }) Carrier(FleetVehicleType.Forwarder,m.Id,m.Working ? "fuvarban" : "szabad");
        if (order.Carrier == FleetVehicleType.Truck && haulOwner.Trucks.Count > 1) {
            ImGui.SeparatorText("További rönkszállítók");
            foreach (var t in haulOwner.Trucks) {
                if (t.Id == order.CarrierId) continue;
                bool selected = Array.IndexOf(order.AdditionalTrucks ?? [], t.Id) >= 0;
                ImGui.BeginDisabled(!selected && (t.Phase != TruckPhase.Parked || t.Upkeep.ServiceBooked));
                if (ImGui.Checkbox($"{t.Name} #{t.Id}", ref selected)) haulDraft.ToggleExtra(t.Id);
                ImGui.EndDisabled();
            }
        }
        void Carrier(FleetVehicleType kind, int id, string state, string name = null) {
            if (ImGui.Selectable($"{name ?? HaulCarrierName(kind)} #{id} · {state}",order.Carrier == kind && order.CarrierId == id)) {
                haulDraft.SelectCarrier(kind,id); ForgetHaulCheck();
            }
        }
    }

    private void DrawActiveHauls()
    {
        var logistics = world.Logistics;
        if (!logistics.OwnMachines.Exists(m => logistics.HaulInService(m.Haul)) ||
            !ImGui.BeginCombo("##active-haul","Futó fuvar megtekintése")) return;
        foreach (var p in logistics.OwnMachines) {
            var order = p.Haul;
            if (!logistics.HaulInService(order) || logistics.MillAt(order.MillTile) is not {} mill) continue;
            if (ImGui.Selectable($"#{order.Compartment} részlet → #{order.StackId} sarang → {mill.Kind.Label()} #{mill.TileId}##p{p.Id}")) {
                BeginTimberHaul();
                haulDraft.Open(order);
                haulIssued = true; haulFeedback = "Futó fuvar"; haulView = null;
            }
        }
        ImGui.EndCombo();
    }

    private void BuildTimberHaulOverlay()
    {
        EnsureHaulOwner();
        var order = haulDraft.Order;
        var overlay = world.Orders;
        if (haulOwner.Traffic.Visible) { BuildTrafficOverlay(overlay); return; }
        var next = haulDraft.Next;
        int hover = HaulHoverTile();
        var hoveredStack = haulOwner.StackAt(hover);
        // The cursor still rests on the stack just picked as the source: that is no choice of a destination yet.
        if (next == HaulStop.Mill && hoveredStack?.Id == order.StackId) hoveredStack = null;
        var hoveredMill = haulOwner.MillAt(hover);
        haulSources.Clear();
        if (next == HaulStop.Compartment)
            foreach (var site in haulOwner.Sites)
                foreach (int tile in site.Tiles)
                    if (haulOwner.CompartmentAt(tile) is {} source) {
                        haulSources.TryAdd(source.Number,tile);
                        overlay.Candidates.Add(tile);
                    }
        if (next == HaulStop.Stack || order.Direct && next == HaulStop.Mill)
            foreach (var stack in haulOwner.Stacks) if (stack.Id != order.StackId) overlay.Candidates.Add(stack.Tile);
        if (next == HaulStop.Mill)
            foreach (var mill in haulOwner.Mills) if (mill.AcceptsWood) overlay.Candidates.AddRange(mill.Footprint);
        if (next != HaulStop.Review) {
            overlay.Hover = hover;
            bool valid = next switch {
                HaulStop.Compartment => haulOwner.CompartmentAt(hover) is {} parcel && haulSources.ContainsKey(parcel.Number),
                HaulStop.Stack => hoveredStack != null,
                _ => hoveredMill?.AcceptsWood == true || order.Direct && hoveredStack != null && hoveredStack.Id != order.StackId
            };
            overlay.HoverState = valid ? OrderTargetState.Valid : OrderTargetState.Invalid;
        }
        var previewOrder = next == HaulStop.Stack && hoveredStack != null ? order with { StackId = hoveredStack.Id }
            : next == HaulStop.Mill && hoveredMill != null ? haulDraft.ToMill(haulOwner,hoveredMill)
            : next == HaulStop.Mill && order.Direct && hoveredStack != null ? order with { MillTile = hoveredStack.Tile } : order;
        haulView = null; viewedHaul = null; haulWorkTile = -1;
        haulPreviews.BeginFrame((world.Map,world.Map.NavigationVersion,haulOwner.OrderSiteVersion,world.Tuning,haulOwner.Behaviors));
        if (haulDraft.FromRailway && next == HaulStop.Compartment) {
            var line = haulOwner.Railways.Find(r => r.To == order.MillTile && haulOwner.StackAt(r.From)?.Id == order.StackId);
            if (line != null) overlay.Routes.Add((line.Tiles, ForwarderColour, true));
        } else if (previewOrder.StackId > 0) {
            viewedHaul = previewOrder;
            // The first leg does not depend on the mill or the transport vehicle.
            var sourceKey = previewOrder with { MillTile = -1, CarrierId = -1, Carrier = previewOrder.Direct ? FleetVehicleType.Truck : default, AdditionalTrucks = null, Repeat = null };
            bool sourceReady = haulPreviews.Request(sourceKey,r => haulOwner.PreviewExtractionWork(sourceKey,r),out var source);
            TimberHaulPreview destination = null;
            bool deliveryReady = previewOrder.MillTile < 0 || haulPreviews.Request(previewOrder,
                r => haulOwner.PreviewDeliveryWork(previewOrder,r),out destination);
            if (sourceReady && deliveryReady) haulView = new TimberHaulPreview {
                Extraction = source.Extraction, Delivery = destination?.Delivery, Problem = source.Problem ?? destination?.Problem,
                PlannedLoad = destination?.PlannedLoad ?? 0, Available = destination?.Available ?? 0, LimitTile = destination?.LimitTile ?? -1
            };
            int[] forestPath = sourceReady ? source.Extraction : null, delivery = deliveryReady ? destination?.Delivery : null;
            if (haulIssued) {
                var p = haulOwner.Machines.Find(m => m.Id == order.ProcessorId);
                if (p?.SourceCompartment == order.Compartment && p.Target?.Id == order.StackId &&
                    p.State == ForestMachineState.Driving && p.Goal == ForestMachineState.Unloading) forestPath = p.Path;
                if (p?.SourceCompartment != order.Compartment || p.Target?.Id != order.StackId) forestPath = null;
                if (order.Carrier == FleetVehicleType.Truck) {
                    var t = haulOwner.Trucks.Find(t => haulOwner.TruckOnHaul(t, order.StackId, order.MillTile));
                    if (t?.Source?.Id == order.StackId && t.Destination == order.MillTile && t.Phase == TruckPhase.Working &&
                        t.Vehicle is { RouteBlocked:false } vehicle) delivery = vehicle.Route;
                } else if (order.Carrier == FleetVehicleType.Forwarder) {
                    var m = haulOwner.Machines.Find(m => m.Id == order.CarrierId);
                    if (m?.Source?.Id == order.StackId && m.Destination == order.MillTile &&
                        delivery != null && m.State == ForestMachineState.Driving && m.Goal == ForestMachineState.Unloading) delivery = m.Path;
                }
                if (!haulOwner.HaulInService(order)) delivery = null;
            }
            if (forestPath is { Length: > 0 }) {
                overlay.Routes.Add((forestPath,ProcessorColour,true));
                if (haulOwner.CompartmentAt(forestPath[0])?.Number == order.Compartment) haulWorkTile = forestPath[0];
            }
            if (!haulIssued && deliveryReady && destination?.TruckApproach is { Length: > 1 } approach)
                overlay.Routes.Add((approach, SelectionStyle.Sand, true));
            if (delivery != null) overlay.Routes.Add((delivery,
                previewOrder.Carrier == FleetVehicleType.Truck ? TruckColour : ForwarderColour, true));
            if (next != HaulStop.Review && hover >= 0 && (hoveredStack != null || hoveredMill != null))
                overlay.HoverState = haulView == null ? OrderTargetState.Pending : haulView.Problem == null ? OrderTargetState.Valid : OrderTargetState.Invalid;
        }
        haulPreviews.Advance(256);
    }

    private static System.Numerics.Vector4 HaulInk(Color colour) => new(colour.R/255f,colour.G/255f,colour.B/255f,1);

    private void DrawHaulLabels()
    {
        haulLabelTargets.Clear();
        if (haulOwner != world.Logistics || haulDraft.Order == null) return;
        var order = haulDraft.Order;
        if (haulOwner.Traffic.Visible) { DrawTrafficLabels(); return; }
        var parcel = haulBoundary.Parcel;
        if (haulDraft.Next == HaulStop.Compartment) {
            foreach (var (number,tile) in haulSources) Label(tile,$"Részlet #{number}",ProcessorColour,HaulStop.Compartment);
        } else if (parcel != null) Label(haulWorkTile >= 0 ? haulWorkTile : parcel.Corners[0], $"Részlet #{parcel.Number}",ProcessorColour,HaulStop.Compartment);
        foreach (var stack in haulOwner.Stacks)
            if (stack.Id == order.StackId || haulDraft.Next == HaulStop.Stack || order.Direct && (haulDraft.Next == HaulStop.Mill || stack.Tile == order.MillTile))
                Label(stack.Tile,$"Sarang #{stack.Id} · {HudTheme.Timber(stack.Volume)}",SelectionStyle.Sand,
                    order.Direct && stack.Id != order.StackId && haulDraft.Next == HaulStop.Mill ? HaulStop.Mill : HaulStop.Stack);
        foreach (var mill in haulOwner.Mills) {
            if (order.MillTile != mill.TileId && (haulDraft.Next != HaulStop.Mill || !mill.AcceptsWood)) continue;
            var carrier = haulDraft.Next == HaulStop.Mill ? haulDraft.ToMill(haulOwner,mill).Carrier : order.Carrier;
            Label(mill.TileId,$"{mill.Kind.Label()} #{mill.TileId}",carrier == FleetVehicleType.Truck ? TruckColour : ForwarderColour,HaulStop.Mill);
        }

        void Label(int tile, string text, Color colour, HaulStop step) {
            if (PlaceWorldLabel(tile, text, colour, out var bounds) && step == haulDraft.Next) haulLabelTargets.Add((bounds,tile,step));
        }
    }

    /// <summary>A label tied to a tile by a leader line, kept clear of the HUD panels and of other labels.</summary>
    private bool PlaceWorldLabel(int tile, string text, Color colour, out RectangleF bounds) {
        bounds = default;
        var point = world.SelectionPoint(tile,.5f,.5f);
        // Do not cover the route tip with a second line and a dot.
        bool atTip = world.Orders.VehicleSelected && world.Orders.Routes.Exists(r => r.Tiles is { Length: > 1 } && r.Tiles[^1] == tile);
        return WorldToScreen(point,out var at) && PlaceScreenLabel(at, text, colour, out bounds, leader: !atTip);
    }

    /// <summary>The one terrain label style: dark plate, coloured ink, a leader line to the anchor, kept clear of the HUD.</summary>
    private bool PlaceScreenLabel(Vec2 at, string text, Color colour, out RectangleF bounds, bool leader = true) {
        uint ink = ImGui.GetColorU32(HaulInk(colour));
        if (!PlaceScreenBox(at, ImGui.CalcTextSize(text) + new Vec2(12,6), ink, out bounds, leader)) return false;
        var dl = ImGui.GetBackgroundDrawList();
        var pos = new Vec2(bounds.X, bounds.Y);
        dl.AddRectFilled(pos,pos+new Vec2(bounds.Width,bounds.Height),0xea202820,4);
        dl.AddText(pos+new Vec2(6,3),ink,text);
        return true;
    }

    /// <summary>Finds room for a box above an anchor, clear of the HUD and other labels, and draws its leader line.</summary>
    private bool PlaceScreenBox(Vec2 at, Vec2 size, uint ink, out RectangleF bounds, bool leader = true) {
        bounds = default;
        if (at.X < 0 || at.Y < 0 || at.X > Width || at.Y > Height) return false;
        var dl = ImGui.GetBackgroundDrawList();
        var wanted = at - new Vec2(size.X*.5f,size.Y+12);
        if (size.X > Width-4 || size.Y > Height-4) return false;
        wanted.X = Math.Clamp(wanted.X, 2, Width-size.X-2);
        var rect = new RectangleF(wanted.X,wanted.Y,size.X,size.Y);
        Vec2 pos = default;
        float best = float.PositiveInfinity;
        TryPosition(wanted);
        TryPosition(new(wanted.X,at.Y+12));
        if (size.Y > 60) {
            float middle = Math.Clamp(at.Y-size.Y*.5f, 2, Height-size.Y-2);
            TryPosition(new(at.X-size.X-18, middle));
            TryPosition(new(at.X+18, middle));
        }
        foreach (var obstacle in haulLabelObstacles) {
            // Prefer a short leader below the stack to crossing a selected route above it.
            if (world.Orders.VehicleSelected && float.IsFinite(best)) break;
            if (!obstacle.IntersectsWith(rect)) continue;
            TryPosition(new(wanted.X,obstacle.Top-size.Y-2)); TryPosition(new(wanted.X,obstacle.Bottom+2));
            TryPosition(new(obstacle.Left-size.X-2,wanted.Y)); TryPosition(new(obstacle.Right+2,wanted.Y));
        }
        if (!float.IsFinite(best)) return false;
        bounds = new RectangleF(pos.X,pos.Y,size.X,size.Y);
        if (leader) {
            var attach = Vec2.Clamp(at,pos,pos+size);
            dl.AddLine(at,attach,ink,1.5f);
            dl.AddCircleFilled(at,2.5f,ink);
        }
        haulLabelObstacles.Add(RectangleF.Inflate(bounds,3,3));
        return true;

        void TryPosition(Vec2 candidate) {
            var box = new RectangleF(candidate.X,candidate.Y,size.X,size.Y);
            if (RectangleF.Inflate(box, 10, 10).Contains(at.X, at.Y)) return;
            float distance = Vec2.DistanceSquared(candidate,wanted);
            if (distance >= best || box.Left < 2 || box.Top < 2 || box.Right > Width-2 || box.Bottom > Height-2) return;
            foreach (var occupied in haulLabelObstacles) if (occupied.IntersectsWith(box)) return;
            best = distance; pos = candidate;
        }
    }
}
