using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

// One draft boundary and one published tree snapshot belong to both the map and terrain.
internal sealed class CompartmentSelection
{
    private ForestryLogistics owner;
    internal readonly List<int> Corners = new();
    internal bool Drawing { get; private set; }
    internal bool BoundaryClosed { get; private set; }
    internal ForestCompartment EditingBoundary { get; private set; }
    private int strokeStart = -1, movingCorner = -1, movedFrom;
    private bool strokeMoved;
    private readonly Stack<(int Index, int Tile)> movedCorners = new();
    internal string Error { get; private set; }
    internal ForestBoundary.Span[] DraftOutline { get; private set; } = [];
    internal ForestCompartment Parcel { get; private set; }
    internal ForestBoundary.Span[] Outline { get; private set; } = [];
    internal IReadOnlySet<int> SelectedTiles { get; private set; }
    internal IReadOnlySet<int> DraftTiles { get; private set; }
    internal CompartmentThinningPreview Preview { get; private set; }
    internal bool EditingStems => Preview != null || Computing;
    private WorkResult<CompartmentThinningPreview> pending;
    private IEnumerator<int> work;
    private bool started;
    private int requestedPercent;
    private StemMarking requestedMarking;
    private Action<StemMarking> edited;
    internal bool PlanningPreview => edited != null;
    private StandTreatment treatment;
    internal bool Computing => pending != null;

    internal void Select(GameWorld world, int tile)
    {
        if (owner != world.Logistics) { owner = world.Logistics; EndBoundary(); ClearPreview(); }
        var parcel = owner.CompartmentAt(tile);
        var plan = owner.TreatmentAt(tile);
        if (Parcel != parcel || treatment != plan) ClearPreview();
        if (Parcel != parcel) {
            Outline = parcel == null ? [] : Edges(parcel.Corners, parcel.Tiles, world);
            SelectedTiles = parcel?.Tiles.ToHashSet();
        }
        Parcel = parcel;
        treatment = plan;
    }

    internal void BeginBoundary() { EndBoundary(); ClearPreview(); Drawing = true; }
    internal void EditBoundary(GameWorld world)
    {
        if (Parcel == null) return;
        BeginBoundary();
        EditingBoundary = Parcel;
        Corners.AddRange(Parcel.Corners); traced.AddRange(Parcel.Corners);
        CloseBoundary(world);
    }

    internal void EndBoundary()
    {
        Corners.Clear(); traced.Clear(); DraftOutline = []; DraftTiles = null; Error = null; Drawing = BoundaryClosed = false;
        EditingBoundary = null; strokeStart = movingCorner = -1; movedCorners.Clear();
    }

    internal void TracePoint(GameWorld world, int tile, bool first)
    {
        if (!Drawing || tile < 0) return;
        if (first) {
            if (!BoundaryClosed && Corners.Count >= 3 && tile == Corners[0]) {
                CloseBoundary(world);
                return;
            }
            strokeStart = tile; strokeMoved = false;
            movingCorner = BoundaryClosed ? Corners.IndexOf(tile) : -1;
            movedFrom = tile;
        }
        if (strokeStart < 0) return;
        strokeMoved |= tile != strokeStart;
        if (!BoundaryClosed) AddPoint(world, tile);
        else if (movingCorner >= 0 && Corners[movingCorner] != tile) {
            Corners[movingCorner] = tile;
            UpdateBoundary(world);
        }
    }

    internal bool ReleaseStroke(GameWorld world)
    {
        if (strokeStart < 0) return false;
        if (movingCorner >= 0 && Corners[movingCorner] != movedFrom) movedCorners.Push((movingCorner, movedFrom));
        strokeStart = movingCorner = -1;
        return Drawing && !BoundaryClosed && strokeMoved && Corners.Count >= 3 && CloseBoundary(world);
    }

    internal bool CloseBoundary(GameWorld world)
    {
        UpdateBoundary(world);
        if (DraftOutline.Length == 0) {
            Error ??= "A lezáráshoz legalább három, területet közrefogó pont szükséges.";
            return false;
        }
        BoundaryClosed = true;
        return true;
    }

    internal void ReopenBoundary() { BoundaryClosed = false; movedCorners.Clear(); strokeStart = movingCorner = -1; }

    internal void AddPoint(GameWorld world, int tile)
    {
        if (!Drawing || BoundaryClosed || tile < 0 || traced.Contains(tile)) return;
        traced.Add(tile);
        Rehull(world);
    }

    // A compartment is convex, so a wobbly hand stroke becomes the hull of everything it touched.
    private readonly List<int> traced = new();
    private void Rehull(GameWorld world)
    {
        int rows = world.Map.Settings.TileRows;
        Corners.Clear();
        if (traced.Count > 0) {
            var hull = ForestBoundary.ConvexHull(traced, rows);
            int start = Math.Max(0, Array.IndexOf(hull, traced[0]));
            for (int i = 0; i < hull.Length; i++) Corners.Add(hull[(start + i) % hull.Length]);
        }
        UpdateBoundary(world);
    }

    internal void UndoPoint(GameWorld world)
    {
        if (movedCorners.TryPop(out var previous)) {
            Corners[previous.Index] = previous.Tile; UpdateBoundary(world); return;
        }
        if (Corners.Count == 0) return;
        if (BoundaryClosed) { traced.Clear(); traced.AddRange(Corners); }
        ReopenBoundary();
        traced.RemoveAt(traced.Count - 1); Rehull(world);
    }

    private void UpdateBoundary(GameWorld world)
    {
        DraftOutline = []; DraftTiles = null;
        Error = null;
        if (Corners.Count < 3) return;
        int rows = world.Map.Settings.TileRows;
        if (!ForestBoundary.TryFill(Corners.ToArray(), world.Map.Settings.TileColumns, rows, out var tiles)) {
            Error = "A vonal önmagát metszi vagy nem zár közre területet."; return;
        }
        if (!Convex(Corners, rows)) {
            Error = "Az erdőrészlet csak konvex lehet: minden sarok kifelé álljon."; return;
        }
        if (Array.Exists(tiles, t => world.Logistics.CompartmentAt(t) is {} owner && owner != EditingBoundary)) {
            Error = "A határ átfed egy meglévő részlettel."; return;
        }
        if (EditingBoundary != null && world.Logistics.BoundaryChangeProblem(EditingBoundary, tiles) is {} problem) {
            Error = problem; return;
        }
        var footprint = tiles.ToHashSet();
        if (!ForestBoundary.HasSinglePerimeter(footprint, rows)) {
            Error = "A keskeny átjárónál megszakad a részlethatár. Húzd kijjebb a vonalat, hogy egyetlen zárt területet kapj."; return;
        }
        DraftOutline = Edges(Corners, tiles, world);
        DraftTiles = footprint;
    }

    /// <summary>
    /// The two halves of a straight cut across the compartment's longer axis, at the median tile. A convex compartment
    /// always gives two convex halves; null when a half would be too thin to stand alone or the parcel is not convex.
    /// </summary>
    internal static (int[] Corners, int[] Tiles)[] Halves(ForestCompartment parcel, int columns, int rows)
    {
        var tiles = parcel.Tiles;
        int Span(Func<int, int> axis) => tiles.Max(axis) - tiles.Min(axis);
        Func<int, int> along = Span(t => t / rows) >= Span(t => t % rows) ? t => t / rows : t => t % rows;
        int cut = tiles.Select(along).Order().ElementAt(tiles.Length / 2);
        var halves = new[] { tiles.Where(t => along(t) < cut).ToArray(), tiles.Where(t => along(t) >= cut).ToArray() };
        var result = new (int[], int[])[2];
        for (int i = 0; i < 2; i++) {
            var corners = ForestBoundary.ConvexHull(halves[i], rows);
            if (corners.Length < 3 || !ForestBoundary.TryFill(corners, columns, rows, out var filled) ||
                filled.Length != halves[i].Length || !filled.All(halves[i].Contains)) return null;
            result[i] = (corners, halves[i]);
        }
        return result;
    }

    // Older concave compartments keep their tile-following outline.
    internal static ForestBoundary.Span[] Edges(IReadOnlyList<int> corners, int[] tiles, GameWorld world)
    {
        int rows = world.Map.Settings.TileRows;
        return (Convex(corners, rows) ? ForestBoundary.ConvexOutline(corners, world.Map.Settings.TileColumns, rows)
            : ForestBoundary.SelectionOutline(tiles, rows)).ToArray();
    }

    // Every turn goes the same way; straight-through corners are allowed. TryFill already rejected self-crossing.
    internal static bool Convex(IReadOnlyList<int> corners, int rows)
    {
        int sign = 0;
        for (int i = 0; i < corners.Count; i++) {
            int a = corners[i], b = corners[(i + 1) % corners.Count], c = corners[(i + 2) % corners.Count];
            long cross = (long)(b / rows - a / rows) * (c % rows - b % rows) - (long)(b % rows - a % rows) * (c / rows - b / rows);
            int s = Math.Sign(cross);
            if (s == 0) continue;
            if (sign != 0 && s != sign) return false;
            sign = s;
        }
        return true;
    }

    internal int FinishBoundary(GameWorld world, Action<int[]> define)
    {
        UpdateBoundary(world);
        if (DraftOutline.Length == 0) return -1;
        int anchor = Corners[0];
        if (EditingBoundary != null) world.QueueBoundaryChange(EditingBoundary, Corners.ToArray());
        else define(Corners.ToArray());
        EndBoundary(); return anchor;
    }

    internal void RequestPreview(GameWorld world, int tile, int percent, StemMarking marking = null, Action<StemMarking> onEdit = null)
    {
        Select(world, tile); ClearPreview();
        if (Parcel == null) return;
        requestedPercent = percent;
        requestedMarking = marking ?? StemMarking.Suggested;
        edited = onEdit;
        pending = new();
        work = owner.PreviewCompartmentThinningWork(Parcel, percent, pending, requestedMarking).GetEnumerator();
    }

    internal void ToggleStem(ulong id, bool reset = false)
    {
        if (Preview == null) return;
        var choice = reset ? StemChoice.Automatic :
            Preview.Marks.Contains(id) || !Preview.Eligible.Contains(id) ? StemChoice.Keep : StemChoice.Cut;
        if (Preview.Edit(id, choice)) NotifyEdited();
    }

    internal void UndoStem()
    {
        if (Preview?.CanUndo != true) return;
        Preview.Undo(); NotifyEdited();
    }

    internal void DropUnavailableCuts()
    {
        if (Preview?.HasUnavailableCuts != true) return;
        Preview.DropUnavailableCuts(); NotifyEdited();
    }

    private void NotifyEdited()
    {
        requestedMarking = Preview.Marking;
        edited?.Invoke(requestedMarking);
    }

    // Take bounded slices between simulation ticks. Both views see the result only when complete.
    internal bool Advance(GameWorld world, int tile)
    {
        Select(world, tile);
        if (work == null) return false;
        if (world.BoundaryPending || world.HasQueuedOrRunningCommands) {
            if (started) RequestPreview(world, tile, requestedPercent, requestedMarking, edited);
            return false;
        }
        started = true;
        return world.WithSpecies(() => {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int i = 0; i < 2048; i++) {
                if (!SimulationWork.MoveNext(work)) {
                    Preview = pending.Value;
                    work.Dispose(); work = null; pending = null; break;
                }
                if ((i & 31) == 31 && System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds >= 2) break;
            }
            return work != null;
        });
    }

    internal void ClearPreview()
    {
        work?.Dispose(); work = null; pending = null; Preview = null; started = false;
        edited = null; requestedMarking = null;
    }
}
