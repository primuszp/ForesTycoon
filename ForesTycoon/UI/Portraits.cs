using System;
using System.Collections.Generic;
using System.IO;
using ForesTycoon.Rules;
using ImGuiNET;
using V2 = System.Numerics.Vector2;

namespace ForesTycoon;

/// <summary>Pictures of machines and buildings, in the order of the sheet.</summary>
internal enum Portrait
{
    Skidder, Processor, Forwarder, OldTruck, CraneRear, CraneTruck, Semi, RailEngine, Depot, Loader, FireTruck, ForestryLodge, HighSeat,
    WaterSawmill, Sawmill, TimberYard, PowerStation, CoalMine, PaperFactory, KaolinQuarry, ChemicalWorks, PrintWorks
}

/// <summary>The portrait sheet: cells of equal size, each object cut out and standing on the cell's lower edge.</summary>
internal static class Portraits
{
    internal const int Columns = 5, CellWidth = 320, CellHeight = 190, SheetWidth = 1600, SheetHeight = 950;
    private static readonly Dictionary<IntPtr, IntPtr> textures = new();

    internal static readonly UiImageSheet Sheet = new(Load, (context, texture) => textures[context] = texture, context => textures.Remove(context));

    private static PngImage Load()
    {
        using var stream = typeof(Portraits).Assembly.GetManifestResourceStream("ForesTycoon.Portraits.png") ?? throw new InvalidOperationException("Missing portrait artwork.");
        using var data = new MemoryStream();
        stream.CopyTo(data);
        var image = PngImage.Decode(data.ToArray());
        if (image.Width != SheetWidth || image.Height != SheetHeight) throw new InvalidOperationException("The portrait sheet does not match its cells.");
        return image;
    }

    internal static (V2 Min, V2 Max) Region(Portrait portrait)
    {
        int i = (int)portrait;
        var size = new V2(SheetWidth, SheetHeight);
        var min = new V2(i % Columns * CellWidth, i / Columns * CellHeight);
        return (min / size, (min + new V2(CellWidth, CellHeight)) / size);
    }

    /// <summary>Fits the picture into the box, standing at its foot. Without a picture the icon stands in the middle.</summary>
    internal static void Draw(ImDrawListPtr draw, (Portrait? Picture, GameIcon Icon) what, V2 min, V2 box, float alpha = 1)
    {
        uint ink = ImGui.ColorConvertFloat4ToU32(new(1, 1, 1, alpha));
        if (what.Picture is { } portrait && textures.TryGetValue(ImGui.GetCurrentContext(), out var texture)) {
            float k = Math.Min(box.X / CellWidth, box.Y / CellHeight);
            var size = new V2(CellWidth, CellHeight) * k;
            var at = min + new V2((box.X - size.X) / 2, box.Y - size.Y);
            var (uv0, uv1) = Region(portrait);
            draw.AddImage(texture, at, at + size, uv0, uv1, ink);
            return;
        }
        float side = Math.Min(box.X, box.Y) * .8f;
        GameIcons.Draw(draw, what.Icon, min + (box - new V2(side)) / 2, side, ink);
    }

    internal static (Portrait?, GameIcon) Of(FleetVehicleType type) => type switch {
        FleetVehicleType.Skidder => (Portrait.Skidder, GameIcon.Harvest), FleetVehicleType.Processor => (Portrait.Processor, GameIcon.Harvest),
        FleetVehicleType.Forwarder => (Portrait.Forwarder, GameIcon.Forwarder), FleetVehicleType.OldTruck => (Portrait.OldTruck, GameIcon.Truck),
        FleetVehicleType.CraneRear => (Portrait.CraneRear, GameIcon.Truck), FleetVehicleType.Truck => (Portrait.CraneTruck, GameIcon.Truck),
        FleetVehicleType.Semi => (Portrait.Semi, GameIcon.Truck), FleetVehicleType.FireTruck => (Portrait.FireTruck, GameIcon.Vehicles),
        _ => (Portrait.RailEngine, GameIcon.Vehicles) };

    internal static (Portrait?, GameIcon) Of(ForestIndustry kind) => (kind switch {
        ForestIndustry.Sawmill => Portrait.Sawmill, ForestIndustry.TimberMerchant => Portrait.TimberYard, ForestIndustry.PowerPlant => Portrait.PowerStation,
        ForestIndustry.CoalMine => Portrait.CoalMine, ForestIndustry.PaperMill => Portrait.PaperFactory, ForestIndustry.KaolinPit => Portrait.KaolinQuarry,
        ForestIndustry.ChemicalWorks => Portrait.ChemicalWorks, ForestIndustry.PrintWorks => Portrait.PrintWorks, _ => Portrait.WaterSawmill }, GameIcon.Sawmill);

    internal static (Portrait?, GameIcon) Of(DevelopmentNode node) => node.Id switch {
        DevelopmentTree.Skidder => Of(FleetVehicleType.Skidder), DevelopmentTree.Processor => Of(FleetVehicleType.Processor), DevelopmentTree.Forwarder => Of(FleetVehicleType.Forwarder),
        DevelopmentTree.OldTruck => Of(FleetVehicleType.OldTruck), DevelopmentTree.CraneRear => Of(FleetVehicleType.CraneRear), DevelopmentTree.CraneTruck => Of(FleetVehicleType.Truck),
        DevelopmentTree.Semi => Of(FleetVehicleType.Semi), DevelopmentTree.Railway => Of(FleetVehicleType.Train), DevelopmentTree.Depot => (Portrait.Depot, GameIcon.Depot),
        DevelopmentTree.Yard => (null, GameIcon.Macadam), DevelopmentTree.Asphalt => (null, GameIcon.Road), DevelopmentTree.SecondDepot => Of(FleetVehicleType.FireTruck),
        DevelopmentTree.Planting => (null, GameIcon.Plant), DevelopmentTree.Lodge => (Portrait.ForestryLodge, GameIcon.Office), DevelopmentTree.Game => (Portrait.HighSeat, GameIcon.Deer),
        DevelopmentTree.Market => Of(ForestIndustry.EstateSawmill), DevelopmentTree.Sawmill => Of(ForestIndustry.Sawmill), DevelopmentTree.TimberYard => Of(ForestIndustry.TimberMerchant),
        DevelopmentTree.Power => Of(ForestIndustry.PowerPlant), DevelopmentTree.Paper => Of(ForestIndustry.PaperMill), DevelopmentTree.PaperChain => Of(ForestIndustry.PrintWorks),
        _ => throw new ArgumentOutOfRangeException(nameof(node)) };
}
