using System;

namespace ForesTycoon.Map;

partial class TerrainMap
{
    // The map knows footprints; the simulation supplies its resource and actor reservations.
    internal Func<int, bool> GroundReserved { get; set; }
    /// <summary>Whether a road may not cross the track on a tile, although the two would fit.</summary>
    internal Func<int, bool> CrossingRefused { get; set; }
    internal Func<int, bool> VegetationOccupied { get; set; }
    internal Func<int, bool> MobileOccupied { get; set; }
    internal bool HasGroundReservation(int id) => IsRail(id) || GroundReserved?.Invoke(id) == true;
    internal bool HasMobileObject(int id) => MobileOccupied?.Invoke(id) == true;
    internal bool IsTerrainEditBlocked(int id, bool allowVegetation = false) => IsRoadTile(id) || IsBuildingTile(id) || IsSkidTrail(id)
        || HasGroundReservation(id) || HasMobileObject(id) || !allowVegetation && VegetationOccupied?.Invoke(id) == true;

    internal bool CanEditNode(int nodeId)
    {
        if ((uint)nodeId >= (uint)data.Nodes.Length) return false;
        foreach (var tile in data.GetTilesByNode(data.Nodes[nodeId]))
            if (IsTerrainEditBlocked(tile.Id)) return false;
        return true;
    }
}
