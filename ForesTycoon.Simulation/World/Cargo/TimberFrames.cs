using System;
using OpenTK.Mathematics;

namespace ForesTycoon;

// The same placement is used for collision shapes and published grapple targets.
internal readonly record struct TimberFrames(Matrix4 Front, Matrix4 Trailer, Matrix4 Pile)
{
    internal static Matrix4 Surface(TerrainMap map, Vector2 p, Vector2 heading, float span)
    {
        map.TryGetDrivingSurfaceZ(p.X, p.Y, out var z);
        Vector3 Along(Vector2 d, float half)
        {
            float slope = map.TryGetDrivingSurfaceZ(p.X + d.X * half, p.Y + d.Y * half, out float hi) &&
                map.TryGetDrivingSurfaceZ(p.X - d.X * half, p.Y - d.Y * half, out float lo) ? (hi - lo) / (2 * half) : 0;
            return new Vector3(d.X, d.Y, slope).Normalized();
        }
        var x = Along(heading, span);
        var up = Vector3.Cross(x, Along(new(-heading.Y, heading.X), 1)).Normalized();
        return new(new Vector4(x, 0), new Vector4(Vector3.Cross(up, x), 0), new Vector4(up, 0), new Vector4(p.X, p.Y, z + .02f, 1));
    }

    internal static Matrix4 Stack(TerrainMap map, int tile)
    {
        StackPlace(map, tile, out var at, out var heading);
        return Surface(map, at, heading, .8f);
    }

    /// <summary>A plant's or office's own frame: its middle, with -Y towards its road.</summary>
    internal static Matrix4 Site(TerrainMap map, Vector3 position) =>
        Matrix4.CreateRotationZ(map.PlotAt(position.X, position.Y).Facing) * Matrix4.CreateTranslation(position);

    internal static Matrix4 Yard(TerrainMap map, Vector3 position) =>
        Matrix4.CreateTranslation(0, (.22f - .5f * map.PlotAt(position.X, position.Y).Side) * map.TileHeight, .03f) * Site(map, position);

    internal static int StandTile(TerrainMap map, Sawmill plant, bool goods = false) =>
        plant.Lane[map.LaneStart(plant.Footprint, plant.Lane, plant.Front - 1) + plant.Kind.Stands()[goods ? ^1 : 0].Tile];

    /// <summary>The timber or goods stand of a receiving lane, metres to the world: the middle of a standing lorry's bed, X the way it drives and the plant at -Y.</summary>
    internal static Matrix4 Stand(TerrainMap map, Sawmill plant, bool goods = false)
    {
        int tile = StandTile(map, plant, goods);
        var ahead = map.LaneHeading(tile);
        map.TryGetTileCenter(tile, out var at);
        var p = at.Xy + map.LaneShift(tile) - ahead * (3.8f * WorldScale.MetresToWorld);
        return Matrix4.CreateScale(WorldScale.MetresToWorld) * Surface(map, p, ahead, 1);
    }

    /// <summary>Where the fixed unloading crane of a paper mill or power station stands, world units; the other plants have a machine that drives.</summary>
    internal static Vector2? Pedestal(TerrainMap map, Sawmill plant) => plant.Lane != null && plant.TakesWood && plant.Kind is ForestIndustry.PaperMill or ForestIndustry.PowerPlant
        ? Vector3.TransformPosition(new(1.5f, -6.6f, 0), Stand(map, plant)).Xy : null;

    internal static TimberFrames For(TerrainMap map, ForestMachine m, WorkAnimationSample work)
    {
        const float k = TimberHandlingPose.Scale;
        var pile = work.CycleDuration <= 0 ? Matrix4.Identity :
            work.MillPosition is { } yard ? Yard(map, yard) : Stack(map, work.StackTile);
        map.TryGetTileCenter(m.Tile, out var centre);
        var at = centre.Xy;
        Vector2 direction = Vector2.UnitX, rear = direction;
        bool processor = m.Kind == ForestMachineKind.Harvester;
        var rig = m.Kinematics;
        if (rig != null) {
            var axle = rig.Units[0];
            at = new Vector2((float)axle.Axle.X, (float)axle.Axle.Y) * WorldScale.MetresToWorld;
            direction = new((float)Math.Cos(axle.Yaw), (float)Math.Sin(axle.Yaw));
            if (rig.Profile.Steering == SteeringGeometry.Axle) at += direction * ((float)rig.Profile.FrontLength * .5f * k);
            var last = rig.Units[^1];
            rear = new((float)Math.Cos(last.Yaw), (float)Math.Sin(last.Yaw));
        } else if (!processor && work.CycleDuration > 0) {
            direction = pile.Row0.Xy.Normalized();
            if (work.MillPosition != null) {
                var across = pile.Row3.Xy - at;
                if (across.LengthSquared > .01f) across.Normalize();
                at += direction * ((2.86f + ForwarderLoading.Slot(TimberHandlingPose.StackIndex(work), false, true).X) * k) + across * .35f;
            } else (at, direction) = Dock(map, work.StackTile, TimberHandlingPose.StackIndex(work), direction, m.Skidder);
            rear = direction;
        }
        Matrix4 front = Surface(map, at, direction, processor ? 1.4f : 2.2f);
        if (processor) {
            if (rig != null) front = rig.SprungBody().Apply(front, front, Vector3.Zero, k).Front;
            return new(front, front, pile);
        }
        float joint = (float)(rig?.Profile.FrontLength ?? 2.2) * k;
        var hitch = at - direction * joint;
        var trailer = Surface(map, hitch + rear * joint, rear, 2.2f);
        if (rig != null) (front, trailer) = rig.SprungBody().Apply(front, trailer, new(-joint, 0, 0), k);
        if (m.Skidder) trailer = Dragged(map, front, Math.Atan2(rear.Y, rear.X), joint / k, work.DragLift);
        return new(front, trailer, pile);
    }

    // One rigid bundle, attached at the raised end. Its trailing end rides on the
    // terrain beneath it, independently of tractor pitch and suspension travel.
    internal static Matrix4 Dragged(TerrainMap map, Matrix4 front, double yaw, float joint, float lift = 1)
    {
        const float k = TimberHandlingPose.Scale;
        var slot = ForwarderLoading.Slot(2, true);
        float tail = slot.X - CutLog.Metres * .5f;
        float reach = (-tail - joint) * k;
        var hitch = Vector3.TransformPosition(new(-joint * k, 0, 1.15f * k), front);
        var along = new Vector2((float)Math.Cos(yaw), (float)Math.Sin(yaw));
        var end = hitch.Xy - along * reach;
        var ground = Surface(map, end, along, .5f);
        map.TryGetDrivingSurfaceZ(hitch.X, hitch.Y, out var surface);
        hitch.Z = MathHelper.Lerp(surface + .02f, hitch.Z, lift);
        float pitch = MathF.Asin(Math.Clamp((hitch.Z - ground.Row3.Z + .02f) / Math.Max(.01f, reach), -.85f, .85f));
        var axis = RigUnitPose.Support(yaw, MathF.Tan(pitch), ground.Row1.Z, hitch);
        return Matrix4.CreateTranslation(joint * k, 0, -(slot.Z - .2f) * k) * axis;
    }

    internal static Vector2 NetworkHeading(TerrainMap map, int tile, Vector2 preferred)
    {
        // Use tile-centre differences: tile corner names are not the U/V travel axes.
        map.TryGetTileCenter(0, out Vector3 origin);
        map.TryGetTileCenter(map.TilesPerSide, out Vector3 u);
        map.TryGetTileCenter(1, out Vector3 v);
        Vector2 alongU = (u - origin).Xy.Normalized(), alongV = (v - origin).Xy.Normalized();
        RoadEdge edges = map.GetNetworkEdges(tile);
        int uArms = ((edges & RoadEdge.SE) != 0 ? 1 : 0) + ((edges & RoadEdge.NW) != 0 ? 1 : 0);
        int vArms = ((edges & RoadEdge.WS) != 0 ? 1 : 0) + ((edges & RoadEdge.EN) != 0 ? 1 : 0);
        if (uArms != vArms) return uArms > vArms ? alongU : alongV;
        return Math.Abs(Vector2.Dot(preferred, alongU)) >= Math.Abs(Vector2.Dot(preferred, alongV)) ? alongU : alongV;
    }

    /// <summary>Where a forwarder's front axle stands to work a stack: on the landing, between the road and the pile, with the
    /// crane beside the bay in hand. The lifted log stays over the landing.</summary>
    internal static (Vector2 At, Vector2 Heading) Dock(TerrainMap map, int tile, int index, Vector2 travel, bool skidder = false)
    {
        StackPlace(map, tile, out var at, out var heading);
        var away = new Vector2(-heading.Y, heading.X);
        // Always in front of the first row: the rows behind it are within reach of the boom, and moving in would mean standing in the wood.
        var slot = ForwarderLoading.Slot(index, false);
        float offset = skidder ? 2.85f : 3.57f;
        at += (heading * slot.X - away * offset) * TimberHandlingPose.Scale;
        if (Vector2.Dot(travel, heading) < 0) heading = -heading;
        return (at + heading * ((skidder ? 4.65f : 2.86f) * TimberHandlingPose.Scale), heading);
    }

    /// <summary>The middle of the first bay and the direction of its logs; the left of the heading points away from the road.</summary>
    internal static void StackPlace(TerrainMap map, int tile, out Vector2 at, out Vector2 heading)
    {
        map.TryGetTileCenter(tile, out Vector3 centre);
        if (map.IsNetworkTile(tile))
        {
            heading = NetworkHeading(map, tile, Vector2.UnitX);
            at = centre.Xy + new Vector2(-heading.Y, heading.X) * (.3f * map.TileWidth);
            return;
        }
        Span<int> next = stackalloc int[4];
        int count = map.GetTileNeighbours(tile, next);
        // The pile of a landing with a siding lies along that, whatever trail comes in from behind.
        for (int i = 1; i < count; i++) if (map.IsLaneTile(next[i])) (next[0], next[i]) = (next[i], next[0]);
        for (int i = 0; i < count; i++)
            if (map.IsNetworkTile(next[i]) && map.TryGetTileCenter(next[i], out Vector3 other))
            {
                Vector2 across = (other.Xy - centre.Xy).Normalized();
                heading = NetworkHeading(map, next[i], new Vector2(-across.Y, across.X));
                if (Vector2.Dot(new(-heading.Y, heading.X), across) > 0) heading = -heading;
                // The whole pile lies on the landing, with room for a forwarder between it and the road's edge.
                at = centre.Xy + across * (.075f * map.TileWidth) - heading * (2.7f * TimberHandlingPose.Scale);
                return;
            }
        // Unconnected sites have no road axis yet; keep a deterministic orientation.
        Tile t = map.Tiles[tile];
        heading = new Vector2(t.S.xPos - t.W.xPos, t.S.yPos - t.W.yPos).Normalized();
        at = centre.Xy;
    }
}
