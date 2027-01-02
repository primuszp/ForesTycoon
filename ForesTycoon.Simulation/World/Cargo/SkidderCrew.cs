using System;
using System.Collections.Generic;

namespace ForesTycoon;

internal enum CrewRole : byte { Faller, Choker, Bucker }

internal enum CrewTask : byte { Aboard, Idle, Walk, Fell, Limb, HaulRope, Choke, StandClear, Unhook, Buck }

internal enum SkidderPhase : byte { ToStand, AwaitStems, Choke, Winch, ToLanding, Unhook, Finished }

/// <summary>One of the three people who belong to a skidder. Places are physical metres, as for the machines.</summary>
internal sealed class CrewMember(CrewRole role)
{
    internal CrewRole Role { get; } = role;
    internal CrewTask Task;
    internal PlanPoint At;
    /// <summary>Seconds spent in the present task; it drives the figure's motion.</summary>
    internal double Yaw, Time;
    internal PlanPoint? Goal;
    /// <summary>The tree or stem in hand and the tile that keeps it; no other crew touches it.</summary>
    internal ulong Stem;
    internal int Tile = -1;
    /// <summary>The direction the tree in hand is to fall.</summary>
    internal double Angle;
    /// <summary>The way round he has chosen past an obstacle: 1 left, -1 right.</summary>
    internal int Side;
    /// <summary>Which handhold of a task in several parts: strokes of a felling cut, places of the limbing.</summary>
    internal int Round;
    internal double Blocked;

    internal void Begin(CrewTask task) { Task = task; Time = 0; Goal = null; Round = 0; Blocked = 0; Side = 0; if (task is CrewTask.Aboard or CrewTask.Idle) { Stem = 0; Tile = -1; } }
}

/// <summary>A felled stem on the forest floor, with the tile that keeps it.</summary>
internal readonly record struct LyingStem(int Tile, ulong Id);

/// <summary>Where a stem of the load lay when the winch took it, and which end the rope is round.</summary>
internal readonly record struct RopedStem(ulong Id, PlanPoint Butt, PlanPoint Tip, bool TipFirst, float Diameter = .4f);

/// <summary>A whole stem put down at the landing, sawn from its butt.</summary>
internal readonly record struct LandedStem(CutLog[] Pieces, PlanPoint Butt, PlanPoint Tip);

/// <summary>What a picture shows of one of the people.</summary>
internal readonly record struct CrewPose(CrewTask Task, PlanPoint At, double Yaw, double Time, ulong Stem, int Tile, int Round)
{
    /// <summary>Between the picture before and this one. The figure and the tree in its hands have to ask the same clock.</summary>
    internal CrewPose Since(in CrewPose before, double amount) => this with {
        At = before.At + (At - before.At) * amount, Time = before.Task == Task && before.Time <= Time ? before.Time + (Time - before.Time) * amount : Time };
}

/// <summary>What a picture shows of a crew: published whole at the end of a tick, never changed afterwards.</summary>
/// <param name="OnRopes">Stems the choker has hooked that still lie where they fell.</param>
/// <param name="Laying">While the bucker lets go: where the stems still on the machine come to rest, in their order.</param>
internal sealed record SkidderView(SkidderPhase Phase, double Winched, CrewPose[] People, RopedStem[] OnRopes, RopedStem[] Roped, LandedStem[] Laying, LandedStem[] Landed);

/// <summary>The people and the present turn of a skidder. The machine drives; everything else is done by hand and winch.</summary>
internal sealed class SkidderCrew
{
    internal readonly Presented<SkidderView> Presentation = new();
    internal SkidderPhase Phase;
    /// <summary>The trail tile the machine works from. The rope is measured from its middle, -1 without a job.</summary>
    internal int Stand = -1;
    internal readonly CrewMember[] Members = [new(CrewRole.Faller), new(CrewRole.Choker), new(CrewRole.Bucker)];
    internal CrewMember Faller => Members[0];
    internal CrewMember Choker => Members[1];
    internal CrewMember Bucker => Members[2];
    /// <summary>Somebody works or walks: the crew's time is being paid.</summary>
    internal bool Busy => Array.Exists(Members, m => m.Task is not (CrewTask.Aboard or CrewTask.Idle));
    /// <summary>Stems of the coming load in the order they are hooked; the first <see cref="Hooked"/> hang on the rope.</summary>
    internal List<LyingStem> Choked = [];
    internal int Hooked;
    /// <summary>How far the hooked stems have come in, 0 … 1.</summary>
    internal double Winched;
    internal List<LandedStem> Landed = [];
    internal List<RopedStem> Roped = [];
    /// <summary>Where the player wants it next, once its hands are empty; -1 for nowhere else.</summary>
    internal int Next = -1;
    /// <summary>The machine has passed the mouth of the trail, or stands on it: it reverses to its stand, winch to the timber.</summary>
    internal bool Backing;
    /// <summary>The faller looked and found no tree he may or can fell from this stand now.</summary>
    internal bool NoTree;
    /// <summary>Nothing is left that any stand would reach: the bucker finishes, and the job is done.</summary>
    internal bool Exhausted;

    /// <summary>A new job: everyone aboard and nothing chosen. Wood already put down stays what it is.</summary>
    internal void Clear()
    {
        (Phase, Stand, Hooked, Winched, Next, NoTree, Backing, Exhausted) = (SkidderPhase.ToStand, -1, 0, 0, -1, false, false, false);
        Choked.Clear(); Roped.Clear();
        foreach (var man in Members) man.Begin(CrewTask.Aboard);
    }

    internal SkidderCrewCheckpoint Capture() => new(Phase, Stand,
        Array.ConvertAll(Members, m => new CrewMemberCheckpoint(m.Task, m.At, m.Yaw, m.Time, m.Goal, m.Stem, m.Tile, m.Angle, m.Side, m.Round, m.Blocked)),
        [.. Choked], Hooked, Winched, [.. Landed], Next, NoTree, Backing, Exhausted, [.. Roped]);

    internal static SkidderCrew Restore(SkidderCrewCheckpoint s, Predicate<int> validTile)
    {
        static bool Place(PlanPoint p) => double.IsFinite(p.X) && double.IsFinite(p.Y);
        var crew = new SkidderCrew();
        if (s == null) return crew;
        CheckpointGuard.Require(Enum.IsDefined(s.Phase) && (s.Stand == -1 || validTile(s.Stand)) && s.Members?.Length == crew.Members.Length &&
            s.Choked != null && s.Hooked >= 0 && s.Hooked <= s.Choked.Length && Array.TrueForAll(s.Choked, c => validTile(c.Tile)) && s.Landed != null && s.Roped != null &&
            (s.Next == -1 || validTile(s.Next)), "skidder crew");
        CheckpointGuard.Require(s.Winched is >= 0 and <= 1, "winch");
        (crew.Phase, crew.Stand, crew.Hooked, crew.Winched, crew.Next, crew.NoTree, crew.Backing, crew.Exhausted) = (s.Phase, s.Stand, s.Hooked, s.Winched, s.Next, s.NoTree, s.Backing, s.Exhausted);
        crew.Choked.AddRange(s.Choked);
        foreach (var rope in s.Roped) CheckpointGuard.Require(Place(rope.Butt) && Place(rope.Tip), "roped stem");
        crew.Roped.AddRange(s.Roped);
        for (int i = 0; i < s.Members.Length; i++) {
            var m = s.Members[i];
            CheckpointGuard.Require(m != null && Enum.IsDefined(m.Task) && Place(m.At) && double.IsFinite(m.Yaw) && (m.Goal is not { } goal || Place(goal)) && m.Round >= 0 &&
                double.IsFinite(m.Angle) && m.Side is >= -1 and <= 1 && (m.Tile == -1 || validTile(m.Tile)), "crew member");
            CheckpointGuard.NonNegative(m.Time, "crew task time"); CheckpointGuard.NonNegative(m.Blocked, "crew waiting time");
            var man = crew.Members[i];
            (man.Task, man.At, man.Yaw, man.Time, man.Goal, man.Stem, man.Tile, man.Angle, man.Side, man.Round, man.Blocked) =
                (m.Task, m.At, m.Yaw, m.Time, m.Goal, m.Stem, m.Tile, m.Angle, m.Side, m.Round, m.Blocked);
        }
        foreach (var stem in s.Landed) {
            CheckpointGuard.Require(stem.Pieces is { Length: > 0 } && Place(stem.Butt) && Place(stem.Tip), "landed stem");
            CutLog.Restore(stem.Pieces, float.MaxValue, double.MaxValue);
            crew.Landed.Add(stem);
        }
        return crew;
    }
}

internal sealed record CrewMemberCheckpoint(CrewTask Task, PlanPoint At, double Yaw, double Time, PlanPoint? Goal, ulong Stem, int Tile, double Angle, int Side, int Round, double Blocked);

internal sealed record SkidderCrewCheckpoint(SkidderPhase Phase, int Stand, CrewMemberCheckpoint[] Members, LyingStem[] Choked, int Hooked,
    double Winched, LandedStem[] Landed, int Next, bool NoTree, bool Backing, bool Exhausted, RopedStem[] Roped);
