using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace ForesTycoon;

internal enum StemChoice { Automatic, Cut, Keep }
internal sealed record StemMarking(bool Automatic, ulong[] Cut, ulong[] Keep)
{
    internal static readonly StemMarking Suggested = new(true, [], []);
    internal bool Matches(StemMarking other) => other?.Valid == true && Automatic == other.Automatic &&
        Cut.ToHashSet().SetEquals(other.Cut) && Keep.ToHashSet().SetEquals(other.Keep);
    internal bool Valid => Cut != null && Keep != null && !Cut.Intersect(Keep).Any() &&
        Cut.Distinct().Count() == Cut.Length && Keep.Distinct().Count() == Keep.Length;
}

internal sealed record ReviewedThinning(ulong[] Expected, StemMarking Marking)
{
    // Older queued orders stored just the expected IDs.
    internal static ReviewedThinning Read(string json) => json.TrimStart().StartsWith("[")
        ? new(JsonSerializer.Deserialize<ulong[]>(json), StemMarking.Suggested)
        : JsonSerializer.Deserialize<ReviewedThinning>(json);
}

internal sealed class CompartmentThinningPreview(ForestCompartment parcel, int percent, double year)
{
    internal readonly record struct Stem(int Tile, ulong Id, float U, float V, float CrownRadius, float Diameter);
    internal ForestCompartment Parcel { get; } = parcel;
    internal int Percent { get; } = percent;
    internal double Year { get; } = year;
    internal readonly List<Stem> Stems = new();
    internal readonly List<Stem> MarkedStems = new();
    internal readonly HashSet<ulong> Marks = new();
    internal readonly HashSet<ulong> Eligible = new();
    internal readonly HashSet<int> CutTiles = new();
    internal readonly Dictionary<int, double> AreaLimit = new();
    private readonly HashSet<ulong> suggestions = new(), cut = new(), keep = new();
    private readonly Dictionary<ulong, Stem> byId = new();
    private readonly Stack<(ulong Id, StemChoice Previous)> undo = new();
    private bool automatic;
    internal string Problem { get; private set; }
    internal bool CanIssue => Marks.Count > 0 && Problem == null;
    internal bool CanUndo => undo.Count != 0;
    internal StemMarking Marking => new(automatic, cut.Order().ToArray(), keep.Order().ToArray());
    internal StemChoice Choice(ulong id) => keep.Contains(id) ? StemChoice.Keep : cut.Contains(id) ? StemChoice.Cut : StemChoice.Automatic;
    internal ReviewedThinning Order() => new(Marks.Order().ToArray(), Marking);
    internal ThinningPrescription Survey;
    internal int OccupiedTiles;

    internal void Initialize(StemMarking marking)
    {
        automatic = marking.Automatic;
        suggestions.UnionWith(Marks);
        foreach (var stem in Stems) byId.Add(stem.Id, stem);
        cut.UnionWith(marking.Cut); keep.UnionWith(marking.Keep);
        Recalculate();
    }

    internal bool Edit(ulong id, StemChoice choice)
    {
        if (!byId.ContainsKey(id) || choice == StemChoice.Cut && !Eligible.Contains(id) || Choice(id) == choice) return false;
        undo.Push((id,Choice(id)));
        SetChoice(id,choice);
        return true;
    }

    internal void Undo()
    {
        if (undo.TryPop(out var previous)) SetChoice(previous.Id,previous.Previous);
    }

    internal void DropUnavailableCuts()
    {
        cut.RemoveWhere(id => !Eligible.Contains(id));
        undo.Clear(); Recalculate();
    }
    internal bool HasUnavailableCuts => !cut.IsSubsetOf(Eligible);

    private void SetChoice(ulong id, StemChoice choice)
    {
        cut.Remove(id); keep.Remove(id);
        if (choice == StemChoice.Cut) cut.Add(id);
        if (choice == StemChoice.Keep) keep.Add(id);
        Recalculate();
    }

    private void Recalculate()
    {
        Marks.Clear(); CutTiles.Clear(); MarkedStems.Clear();
        if (automatic) Marks.UnionWith(suggestions);
        Marks.ExceptWith(keep);
        foreach (ulong id in cut) if (Eligible.Contains(id)) Marks.Add(id);
        var areaByTile = new Dictionary<int,double>();
        double total = 0;
        foreach (var stem in Stems) {
            if (!Marks.Contains(stem.Id)) continue;
            MarkedStems.Add(stem); CutTiles.Add(stem.Tile);
            double area = Math.PI / 4 * stem.Diameter * stem.Diameter;
            areaByTile[stem.Tile] = areaByTile.GetValueOrDefault(stem.Tile) + area;
            total += area;
        }
        Survey = Survey with { MarkedTrees = Marks.Count, MarkedBasalArea = total };
        Problem = HasUnavailableCuts ? "Egy kézzel kiválasztott fa már nem vágható. Frissítsd a jelölést." : null;
        foreach (var (tile, area) in areaByTile)
            if (area > AreaLimit[tile] + 1e-8 * Math.Max(1, area)) {
                Problem ??= $"A(z) #{tile} csempe körlapkerete túllépve. Hagyj meg ott egy jelölt fát.";
                break;
            }
    }
}

internal sealed partial class ForestryLogistics
{
    internal IEnumerable<int> PreviewCompartmentThinningWork(ForestCompartment parcel, int percent, WorkResult<CompartmentThinningPreview> result, StemMarking marking = null)
    {
        if (percent is < 1 or > 99) throw new ArgumentOutOfRangeException(nameof(percent));
        var preview = new CompartmentThinningPreview(parcel, percent, forest.ForestYear);
        var survey = new WorkResult<ThinningPrescription> { Value = new(percent, 0, 0, 0, 0) };
        var access = new ForestAccess(terrain, this);
        foreach (int unit in access.SurveyWork()) yield return unit;
        var occupied = new HashSet<int>();
        foreach (int unit in CollectOccupiedWork(occupied, null)) yield return unit;
        foreach (int tile in parcel.Tiles) {
            yield return 1;
            if (occupied.Contains(tile)) preview.OccupiedTiles++;
            else if (access.Serves(tile) && CanDesignate(tile, out _)) {
                double before = survey.Value.StandingBasalArea;
                foreach (int unit in MarkThinningWork(tile, percent, preview.Marks, survey, preview.Eligible)) yield return unit;
                preview.AreaLimit[tile] = (survey.Value.StandingBasalArea-before) * AllowedThinningPercent(tile, percent) / 100;
            }
            if (!forest.IndividualTrees.TryGet(tile, out var patch)) continue;
            for (int i = 0; i < patch.Count; i++) {
                var tree = patch.Trees[i];
                var size = tree.At(preview.Year);
                var stem = new CompartmentThinningPreview.Stem(tile, tree.Id, tree.U, tree.V, size.CrownRadius, size.Diameter);
                preview.Stems.Add(stem);
                yield return 1;
            }
        }
        preview.Survey = survey.Value;
        preview.Initialize(marking ?? StemMarking.Suggested);
        result.Value = preview;
    }
}
