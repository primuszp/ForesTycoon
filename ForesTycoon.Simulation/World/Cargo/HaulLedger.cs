using System.Linq;

namespace ForesTycoon;

/// <summary>
/// The yearly account of one truck or rail line, thousand forints and cubic metres: what its deliveries to a plant earned
/// (the sale, or the wood's book value where the estate's own plant takes it), what running it cost, and how much it moved.
/// </summary>
internal record struct HaulLedger(double Earned, double Cost, double Moved, double LastEarned, double LastCost, double LastMoved)
{
    public readonly double Profit => Earned - Cost;
    public readonly double LastProfit => LastEarned - LastCost;
    internal readonly HaulLedger Closed() => new(0, 0, 0, Earned, Cost, Moved);
    internal readonly bool Valid => double.IsFinite(Earned + Cost + Moved + LastEarned + LastCost + LastMoved) &&
        Earned >= 0 && Cost >= 0 && Moved >= 0 && LastEarned >= 0 && LastCost >= 0 && LastMoved >= 0;
}

internal sealed partial class ForestryLogistics
{
    /// <summary>The forest year turned: this year's accounts become last year's.</summary>
    internal void CloseHaulYear()
    {
        foreach (var truck in Trucks) truck.Ledger = truck.Ledger.Closed();
        foreach (var line in Railways) line.Ledger = line.Ledger.Closed();
    }

    /// <summary>What the trucks and trains made between them in the year that closed.</summary>
    internal double LastHaulProfit => Trucks.Sum(t => t.Ledger.LastProfit) + Railways.Sum(r => r.Ledger.LastProfit);

    /// <summary>Roads and skid trails per hectare of land (fm/ha), the forester's measure of how well an estate is opened up.</summary>
    internal double OpeningDensity()
    {
        var tile = ((Ecology.IForestHabitat)terrain).GetForestTileGeometry(0);
        int network = 0, land = 0;
        for (int id = 0; id < terrain.Tiles.Count; id++) {
            if (terrain.IsNetworkTile(id)) network++;
            if (!terrain.IsWaterTile(id)) land++;
        }
        return land == 0 ? 0 : network * (double)tile.Width / (land * (double)tile.Width * tile.Height / 10000);
    }
}
