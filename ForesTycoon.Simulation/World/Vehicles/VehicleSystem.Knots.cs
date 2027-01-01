namespace ForesTycoon;

// Each rule of the road holds one truck for another. Together they can close a ring that none of them foresaw.
internal sealed partial class VehicleSystem
{
    private const double KnotLook = 120;   // working seconds, half a minute of play
    private const string GateWait = "A telephely kijáratára vár", ExitWait = "A kijárat foglalt", RoomWait = "Nincs hely a kereszteződés után";

    /// <summary>Standing in line behind another: going on would mean driving through it, and would not open the ring.</summary>
    internal static bool InLine(string reason) => reason is FollowingReason or GateWait or ExitWait or RoomWait;

    /// <summary>
    /// Trucks that wait for each other in a ring: the first by number goes, and when that does not help, the next one too.
    /// shortcut: they may overlap for a few metres; replace it when drivers can back out of a knot.
    /// </summary>
    private void UntieKnots()
    {
        foreach (var v in vehicles) {
            if (!Squeezes(v.RoutePosition, v.SqueezeUntil)) v.SqueezePast.Clear();
            // A ring that closes through a machine or a full bay has no name here: in the end a truck moves up as far as the road is clear.
            if (v.TrafficWait > KnotSeconds && IsCourtesy(v.HeldFor)) {
                v.SqueezeUntil = v.RoutePosition + KnotTiles;
                v.SqueezePast.Add(Everyone);
            }
            if (v.TrafficWait < KnotLook || v.WaitsInLine) continue;
            int before = 0, steps = 0;
            var at = v;
            do {
                at = Find(at.WaitsFor);
                if (at != null && !at.WaitsInLine && at.Id < v.Id) before++;
            } while (at != null && at != v && at.TrafficWait >= KnotLook && ++steps < vehicles.Count);
            if (at != v || v.TrafficWait < KnotLook * (1 + before)) continue;
            v.SqueezeUntil = v.RoutePosition + KnotTiles;
            do v.SqueezePast.Add((at = Find(at.WaitsFor)).Id); while (at != v);
        }
    }

    private const int Everyone = -1;
    /// <summary>A hold that keeps junctions free, as opposed to one before something that stands in the way.</summary>
    private static bool IsCourtesy(string reason) => reason is ExitWait or RoomWait or FreeWay or "Elsőbbséget ad" or "Kitér a kanyarban";

    private static bool SqueezesPast(Vehicle v, Vehicle other) => other != null && v.SqueezePast.Contains(other.Id) && Squeezes(v.RoutePosition, v.SqueezeUntil);
}
