using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

// One draft boundary and one published tree snapshot belong to both the map and terrain.
internal sealed class CompartmentSelection
{
    private ForestryLogistics owner;
    internal bool Drawing { get; private set; }
    internal ForestCompartment EditingBoundary { get; private set; }
    /// <summary>Why the last stroke was taken back; the draft itself stays valid.</summary>
    internal string Error { get; private set; }
    /// <summary>Dims the ground around the selected compartment. Off where the pointer alone picks it.</summary>
    internal bool Spotlight { get; init; } = true;
    internal ForestCompartment Parcel { get; private set; }
    internal ForestBoundary.Span[] Outline { get; private set; } = [];
    internal IReadOnlySet<int> SelectedTiles { get; private set; }
    // Replaced, never changed in place: the terrain caches its fill by the set itself.
    internal HashSet<int> DraftTiles { get; private set; } = new();
    internal ForestBoundary.Span[] DraftOutline { get; private set; } = [];
    internal HashSet<int> StrokeBase { get; private set; }
    internal bool CanSave => Drawing && StrokeBase == null && DraftTiles.Count >= ForestBoundary.MinTiles;
    private readonly Stack<HashSet<int>> undo = new();
    private bool strokeAdds;
    private int strokeLast;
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
            Outline = parcel == null ? [] : Edges(parcel.Tiles, world);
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
        SetDraft(world, Parcel.Tiles.ToHashSet());
    }

    internal void EndBoundary()
    {
        DraftTiles = new(); DraftOutline = []; StrokeBase = null; Error = null; Drawing = false;
        EditingBoundary = null; undo.Clear();
    }

    private void SetDraft(GameWorld world, HashSet<int> tiles)
    {
        DraftTiles = tiles;
        DraftOutline = Edges(tiles.ToArray(), world);
    }

    /// <summary>What the brush does on this tile: true adds, false takes away, null where another compartment owns it.</summary>
    internal bool? BrushAt(GameWorld world, int tile) =>
        world.Logistics.CompartmentAt(tile) is {} other && other != EditingBoundary ? null : StrokeBase != null ? strokeAdds : !DraftTiles.Contains(tile);

    /// <summary>Paints while the button is down. A stroke begun outside the area adds tiles, one begun inside takes them away.</summary>
    internal void Paint(GameWorld world, int tile, bool first)
    {
        if (!Drawing || tile < 0) return;
        if (first) {
            Error = null;
            strokeAdds = !DraftTiles.Contains(tile);
            StrokeBase = DraftTiles; strokeLast = tile;
        }
        if (StrokeBase == null) return;
        // A quick hand skips tiles between two frames: walk edge to edge so the stroke never breaks.
        int rows = world.Map.Settings.TileRows;
        int x = strokeLast / rows, y = strokeLast % rows, tx = tile / rows, ty = tile % rows;
        int w = Math.Abs(tx - x), h = Math.Abs(ty - y), stepX = Math.Sign(tx - x), stepY = Math.Sign(ty - y);
        HashSet<int> next = null;
        for (int i = 0, j = 0; ; ) {
            int id = x * rows + y;
            if ((next ?? DraftTiles).Contains(id) != strokeAdds && BrushAt(world, id) != null) {
                next ??= new(DraftTiles);
                if (strokeAdds) next.Add(id); else next.Remove(id);
            }
            if (i == w && j == h) break;
            if (j == h || i < w && (2 * i + 1) * h < (2 * j + 1) * w) { x += stepX; i++; } else { y += stepY; j++; }
        }
        strokeLast = tile;
        if (next != null) SetDraft(world, next);
    }

    /// <summary>Ends the stroke: a drawn ring fills up; a stroke that would leave an invalid area is taken back with its reason.</summary>
    internal void ReleaseStroke(GameWorld world)
    {
        if (StrokeBase is not {} before) return;
        StrokeBase = null;
        if (DraftTiles.SetEquals(before)) { SetDraft(world, before); return; }
        int rows = world.Map.Settings.TileRows;
        var holes = strokeAdds ? Holes(DraftTiles, rows) : [];
        if (holes.Exists(t => BrushAt(world, t) == null)) Error = "A terület nem foghat közre másik részletet.";
        else {
            if (holes.Count > 0) SetDraft(world, DraftTiles.Concat(holes).ToHashSet());
            if (DraftTiles.Count > 0 && !ForestBoundary.HasSinglePerimeter(DraftTiles, rows))
                Error = strokeAdds ? "Az új rész nem ér össze a területtel. A széle mellől kezdd a festést."
                    : "Ettől kettészakadna vagy kilyukadna a részlet.";
            else if (EditingBoundary != null) Error = world.Logistics.BoundaryChangeProblem(EditingBoundary, DraftTiles.Order().ToArray());
        }
        if (Error != null) SetDraft(world, before);
        else undo.Push(before);
    }

    // Free tiles that no path along tile edges connects to the outside of the area.
    private static List<int> Holes(HashSet<int> tiles, int rows)
    {
        int x0 = tiles.Min(t => t / rows) - 1, x1 = tiles.Max(t => t / rows) + 1, y0 = tiles.Min(t => t % rows) - 1, y1 = tiles.Max(t => t % rows) + 1;
        var outside = new HashSet<(int X, int Y)> { (x0, y0) };
        var pending = new Stack<(int X, int Y)>(outside);
        while (pending.TryPop(out var p)) {
            Visit(p.X - 1, p.Y); Visit(p.X + 1, p.Y); Visit(p.X, p.Y - 1); Visit(p.X, p.Y + 1);
        }
        var holes = new List<int>();
        for (int x = x0 + 1; x < x1; x++) for (int y = y0 + 1; y < y1; y++)
            if (!tiles.Contains(x * rows + y) && !outside.Contains((x, y))) holes.Add(x * rows + y);
        return holes;
        void Visit(int x, int y) {
            // The ring around the area may lie off the map, where an id would name another tile.
            bool inner = x > x0 && x < x1 && y > y0 && y < y1;
            if (x >= x0 && x <= x1 && y >= y0 && y <= y1 && !(inner && tiles.Contains(x * rows + y)) && outside.Add((x, y))) pending.Push((x, y));
        }
    }

    internal void UndoStroke(GameWorld world)
    {
        Error = null;
        if (StrokeBase is {} before) { StrokeBase = null; SetDraft(world, before); }
        else if (undo.TryPop(out var previous)) SetDraft(world, previous);
    }

    /// <summary>
    /// The two halves of a straight cut across the compartment's longer axis, at the median tile;
    /// null when a half would be too small or fall apart.
    /// </summary>
    internal static (int[] Corners, int[] Tiles)[] Halves(ForestCompartment parcel, int columns, int rows)
    {
        var tiles = parcel.Tiles;
        int Span(Func<int, int> axis) => tiles.Max(axis) - tiles.Min(axis);
        Func<int, int> along = Span(t => t / rows) >= Span(t => t % rows) ? t => t / rows : t => t % rows;
        int cut = tiles.Select(along).Order().ElementAt(tiles.Length / 2);
        var halves = new[] { tiles.Where(t => along(t) < cut).ToArray(), tiles.Where(t => along(t) >= cut).ToArray() };
        if (halves.Any(h => h.Length < ForestBoundary.MinTiles || !ForestBoundary.HasSinglePerimeter(h.ToHashSet(), rows))) return null;
        return halves.Select(h => (ForestBoundary.Encode(h, columns, rows), h)).ToArray();
    }

    internal static ForestBoundary.Span[] Edges(int[] tiles, GameWorld world) =>
        ForestBoundary.TileOutline(tiles, world.Map.Settings.TileRows).ToArray();

    internal int FinishBoundary(GameWorld world, Action<int[]> define)
    {
        if (!CanSave) return -1;
        var settings = world.Map.Settings;
        var boundary = ForestBoundary.Encode(DraftTiles, settings.TileColumns, settings.TileRows);
        if (EditingBoundary == null) define(boundary);
        else if (!DraftTiles.SetEquals(EditingBoundary.Tiles)) world.QueueBoundaryChange(EditingBoundary, boundary);
        EndBoundary(); return boundary[0];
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
