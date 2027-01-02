using System;
using System.Collections.Generic;
using System.Linq;
using OpenTK.Mathematics;

namespace ForesTycoon;

// The cable skidder with its ropes and load, and what its people have in hand.
partial class ForestMachineRenderer
{
    private readonly List<WinchLoad.Piece> winched = new();

    // The simulation says which stems are hooked and how far they have come in; ropes, weight and friction bring them there.
    private void DrawOwnSkidder(ForestMachine machine, double position, Matrix4 placement, float articulation, GraphicsSettings settings,
        Terrain terrain, ForestryLogistics logistics, WorkAnimationSample work, RigVisualPose rig, float alpha, double seconds, bool parked, Vector3? hand)
    {
        // The kinematic tractor is rigid; the bend towards its load is shared between the joint and the bundle.
        float fold = Math.Clamp(articulation * .6f, -.7f, .7f);
        (float, float) rolled = rig == null ? ((float)(position / MetreScale), (float)(position / MetreScale))
            : ((float)(rig.Wheels[2].Roll * rig.Profile.Axles[1].Radius), (float)(rig.Wheels[0].Roll * rig.Profile.Axles[0].Radius));
        var (fairlead, plate, ahead) = ownSkidder.Pose(Matrix4.CreateScale(MetreScale) * placement, fold, rolled);
        if (parked) { ownSkidder.Draw(null, settings); return; }

        winched.Clear();
        if (!machine.Crew.Presentation.Published) machine.Crew.Presentation.Publish(logistics.CaptureCrew(machine));
        var (before, view, amount) = machine.Crew.Presentation.At(alpha);
        var pieces = machine.WorkPresentation.Current.HasValue ? machine.WorkPresentation.Pieces : machine.Pieces;
        Vector3 On(PlanPoint p, float radius) {
            float x = (float)p.X * MetreScale, y = (float)p.Y * MetreScale;
            return new((float)p.X, (float)p.Y, (terrain.TryGetVisualDrivingSurface(x, y, out float z) ? z / MetreScale : plate.Z) + radius);
        }
        // Hooked stems lie where they fell until the drum turns; then all come in together.
        foreach (var stem in view.OnRopes)
            winched.Add(new(stem.Id, 0, stem.Diameter, On(stem.Butt, stem.Diameter / 2), On(stem.Tip, stem.Diameter / 2 * StemTaper), WinchLoad.Carry, 0) { Taper = StemTaper });
        float reel = view.Phase == SkidderPhase.Winch ? (float)(before.Phase == SkidderPhase.Winch ? before.Winched + (view.Winched - before.Winched) * amount : view.Winched) : 1;
        float down = 0;
        if (view.Phase == SkidderPhase.Unhook) {
            unhooking.TryAdd(machine.Id, seconds);
            down = TimberHandlingPose.Ease((float)((seconds - unhooking[machine.Id]) * machine.Tuning[Tune.VehicleTimeScale] / 4.5));
        } else unhooking.Remove(machine.Id);
        int index = 0;
        foreach (var stem in ForestryLogistics.Stems(pieces)) {
            float length = 0, thick = StemDiameter(stem);
            foreach (var part in stem) length += part.Length;
            Vector3 butt, tip;
            if (Array.Find(view.Roped, r => r.Id == stem[0].TreeId) is { Id: > 0 } from && reel < 1) (butt, tip) = (On(from.Butt, thick / 2), On(from.Tip, thick / 2 * StemTaper));
            else {
                // Out of sight until now: it hangs behind the machine.
                bool turned = Array.Find(view.Roped, r => r.Id == stem[0].TreeId).TipFirst;
                var side = new Vector3(-ahead.Y, ahead.X, 0) * ((index % 2 == 0 ? 1 : -1) * (index + 1) / 2 * .45f);
                var near = plate - ahead * .4f + side; var far = near - ahead * length;
                (butt, tip) = turned ? (On(new(far.X, far.Y), thick / 2), near) : (near, On(new(far.X, far.Y), thick / 2 * StemTaper));
            }
            var piece = new WinchLoad.Piece(stem[0].TreeId, 0, thick, butt, tip, MathHelper.Lerp(WinchLoad.Carry, WinchLoad.Slack, down), reel) { Taper = StemTaper };
            if (down > 0 && index < view.Laying.Length) {
                var rest = view.Laying[index];
                winched.Add(piece with { Butt = On(rest.Butt, thick / 2), Tail = On(rest.Tip, thick / 2 * StemTaper), Settled = down });
            } else winched.Add(piece);
            index++;
        }
        float loose = CutLog.Legacy(work.Cargo, pieces);
        for (int i = 0; i < ForwarderLoading.Count(loose); i++) {
            var at = plate - ahead * .4f + new Vector3(-ahead.Y, ahead.X, 0) * ((i - 2) * .42f);
            float part = CutLog.Metres * ForwarderLoading.LogFraction(loose, i);
            winched.Add(new(0, i, .4f, at, at - ahead * part, WinchLoad.Carry));
        }
        // The free end is in the choker's hand, or hangs from the arch.
        float free = hand is { } held ? (held - fairlead).Length * 1.04f + .15f : winched.Count == 0 ? .75f : 0;
        trunks.Clear();
        if (winched.Count > 0 && view.Phase is SkidderPhase.Winch or SkidderPhase.ToLanding) NearTrunks(terrain.Map, logistics.Forest, machine, fairlead.Xy);
        var ropes = ownSkidder.Load(machine.Id);
        ropes.Advance(seconds * machine.Tuning[Tune.VehicleTimeScale], fairlead, plate, ahead, winched, hand, free, (x, y) =>
            terrain.TryGetVisualDrivingSurface(x * MetreScale, y * MetreScale, out float z) ? z / MetreScale : plate.Z, null, Matrix4.Identity, trunks.Count > 0 ? trunks : null);
        DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
            foreach (var stem in ropes.Stems) {
                bool butt = stem.Radius >= stem.RadiusB;
                var (a, b, thick) = butt ? (stem.A, stem.B, stem.Radius) : (stem.B, stem.A, stem.RadiusB);
                RoundLog(Matrix4.Identity, a * MetreScale, b * MetreScale, thick * MetreScale, StemSeed(stem.Tree), Math.Min(stem.Radius, stem.RadiusB) / thick);
            }
        });
        ownSkidder.Draw(ropes, settings);
    }

    /// <summary>A whole stem at its thin end, as a part of its butt.</summary>
    private const float StemTaper = .4f;
    private readonly List<(Vector2 At, float Radius)> trunks = new();
    private readonly Dictionary<int, double> unhooking = new();
    private readonly CrewRenderer people = new();
    /// <summary>Stems the skidders' ropes hold: they are drawn with the machine, not with the ground.</summary>
    private readonly HashSet<ulong> onRopes = new();
    /// <summary>Trees a faller has in hand: how far they have come down and how many metres are clear of limbs.</summary>
    private readonly Dictionary<ulong, (float Fall, PlanPoint Man, float Last)> byHand = new();
    /// <summary>Logs on their way from the cut to the pile.</summary>
    private readonly List<(ulong Tree, float Start, Vector3 Centre, Vector3 Axis, double Since)> rolling = new();
    private readonly Dictionary<int, LandedStem> sawn = new();

    private static int StemSeed(ulong tree) => unchecked((int)(tree * 2654435761u >> 8) & 0xffff);

    // A crosscut knows the volume it holds; the whole stem is as thick as the tree was measured.
    private static float StemDiameter(ArraySegment<CutLog> stem) => (float)Math.Clamp(stem[0].Grades.Total.Girth / Math.Max(1e-6, stem[0].Grades.Total.Volume), .05, 1.5);

    // The standing trees nearest to the ropes, a dozen at most.
    private void NearTrunks(TerrainMap map, ForestSystem forest, ForestMachine machine, Vector2 from)
    {
        int n = map.TilesPerSide, reach = 3, row = machine.Tile / n, column = machine.Tile % n;
        for (int u = Math.Max(0, row - reach); u <= Math.Min(row + reach, n - 1); u++)
            for (int v = Math.Max(0, column - reach); v <= Math.Min(column + reach, n - 1); v++) {
                if (!forest.TryGetPresentedPatch(u * n + v, out var patch)) continue;
                for (int i = 0; i < patch.Count; i++) {
                    TerrainMap.SurfacePoint(map.Tiles[u * n + v], patch.Trees[i].U, patch.Trees[i].V, out float x, out float y, out _);
                    var at = new Vector2(x, y) / MetreScale;
                    float radius = patch.Trees[i].At(forest.ForestYear).Diameter * .5f, room = radius + 1.5f;
                    foreach (var piece in winched)
                        if (OffLine(at, from, piece.Butt.Xy) < room || OffLine(at, piece.Butt.Xy, piece.Tail.Xy) < room) { trunks.Add((at, radius)); break; }
                }
            }
        trunks.Sort((a, b) => (a.At - from).LengthSquared.CompareTo((b.At - from).LengthSquared));
        if (trunks.Count > 12) trunks.RemoveRange(12, trunks.Count - 12);

        static float OffLine(Vector2 p, Vector2 a, Vector2 b)
        {
            var line = b - a; float length = line.LengthSquared;
            return (p - (a + line * (length < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(p - a, line) / length, 0, 1)))).Length;
        }
    }

    // Before the ground is drawn: whose stems lie where now.
    private void ReadCrews(Terrain terrain, ForestryLogistics logistics, float alpha, double seconds)
    {
        onRopes.Clear(); byHand.Clear();
        foreach (var m in logistics.Machines) {
            if (m.Crew?.Presentation.Published != true) continue;
            var (before, now, amount) = m.Crew.Presentation.At(alpha);
            if (ownSkidder != null) foreach (var stem in now.OnRopes) onRopes.Add(stem.Id);
            var man = now.People[(int)CrewRole.Faller].Since(before.People[(int)CrewRole.Faller], amount);
            if (man.Stem == 0 || man.Task is CrewTask.Fell) continue;
            float fall = man.Task == CrewTask.StandClear ? (float)(man.Time / ProcessorStem.FallSeconds) : 1;
            float last = man.Task == CrewTask.Limb && man.Round == ForestryLogistics.LimbPlaces - 1 ? (float)(man.Time / ForestryLogistics.LimbSeconds) : 0;
            byHand[man.Stem] = (fall, man.At, last);
        }
        // The log just cut leaves the stem and rolls to the pile.
        foreach (var m in logistics.Machines) if (m.Crew?.Presentation.Published == true) Track(m, m.Crew.Presentation.At(alpha).To);
        rolling.RemoveAll(r => seconds < r.Since || seconds - r.Since > 6);

        void Track(ForestMachine m, SkidderView now)
        {
            bool had = sawn.TryGetValue(m.Id, out var last);
            if (now.Landed.Length > 0) sawn[m.Id] = now.Landed[0]; else sawn.Remove(m.Id);
            if (!had || now.Landed.Length > 0 && now.Landed[0].Pieces[0] == last.Pieces[0]) return;
            foreach (var piece in last.Pieces) {
                if (now.Landed.Length > 0 && now.Landed[0].Pieces[0].TreeId == piece.TreeId && now.Landed[0].Pieces[0].Start <= piece.Start) break;
                var along = last.Tip - last.Butt; along *= 1 / along.Length;
                var middle = last.Butt + along * (piece.Start - last.Pieces[0].Start + piece.Length / 2);
                float x = (float)middle.X * MetreScale, y = (float)middle.Y * MetreScale;
                terrain.TryGetVisualDrivingSurface(x, y, out float z);
                rolling.Add((piece.TreeId, piece.Start, new(x, y, z + piece.Diameter / 2 * MetreScale), new((float)along.X, (float)along.Y, 0), seconds));
            }
        }
    }

    private void DrawLanded(Terrain terrain, ForestryLogistics logistics)
    {
        foreach (var m in logistics.Machines) {
            if (m.Crew?.Presentation.Published != true) continue;
            var landed = m.Crew.Presentation.At(1).To.Landed;
            if (landed.Length > 0) DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
                foreach (var stem in landed) {
                    var parts = new ArraySegment<CutLog>(stem.Pieces);
                    float left = 0, whole = stem.Pieces[0].Start; foreach (var p in stem.Pieces) left += p.Length;
                    whole += left;
                    // What is left of a sawn stem is as thin at its new end as it was there before.
                    float thick = StemDiameter(parts) / 2;
                    float Radius(float at) => thick * (1 - (1 - StemTaper) * at / whole);
                    float a = Radius(stem.Pieces[0].Start), b = Radius(whole);
                    Vector3 At(PlanPoint p, float radius) { float x = (float)p.X * MetreScale, y = (float)p.Y * MetreScale; terrain.TryGetVisualDrivingSurface(x, y, out float z); return new(x, y, z + radius * MetreScale); }
                    RoundLog(Matrix4.Identity, At(stem.Butt, a), At(stem.Tip, b), a * MetreScale, StemSeed(stem.Pieces[0].TreeId), b / a);
                }
            });
        }
    }
}
