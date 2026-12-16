using System;
using System.Collections.Generic;
using ForesTycoon.Ecology;

namespace ForesTycoon;

/// <summary>
/// One stand survey of a compartment: what a forester measures on site. Means are over the measurable trees
/// (at least breast height), stem number and health over every living tree.
/// </summary>
internal sealed record StandSurvey(double Year, float MeanHeight, float MeanDiameterCm, float VolumePerHa, float BasalAreaPerHa,
    float StemsPerHa, float Health, float DamagedShare, float MeanAge, ForestSpecies MainSpecies)
{
    internal const float BreastHeight = 1.3f;

    internal static StandSurvey Measure(ForestSystem forest, IReadOnlyList<int> tiles, double tileArea)
    {
        double year = forest.ForestYear, hectares = tiles.Count * tileArea / 10000;
        int all = 0, measured = 0, damaged = 0;
        double height = 0, diameter = 0, volume = 0, basal = 0, health = 0, age = 0;
        var counts = new int[256];
        foreach (int tile in tiles) {
            if (!forest.IndividualTrees.TryGet(tile, out var patch)) continue;
            for (int i = 0; i < patch.Count; i++) {
                var tree = patch.Trees[i];
                var size = tree.At(year);
                all++;
                health += tree.Health;
                age += tree.Age(year);
                counts[(byte)tree.Species]++;
                if (tree.BrowsedHeight > 0 || tree.Health < .5f || tree.StressYears > 0) damaged++;
                volume += ForestTree.Volume(size);
                basal += Math.PI * size.Diameter * size.Diameter / 4;
                if (size.Height < BreastHeight) continue;
                measured++;
                height += size.Height;
                diameter += size.Diameter * 100;
            }
        }
        int main = 0;
        for (int i = 1; i < counts.Length; i++) if (counts[i] > counts[main]) main = i;
        double perHa = hectares > 0 ? 1 / hectares : 0;
        return new(year, measured == 0 ? 0 : (float)(height / measured), measured == 0 ? 0 : (float)(diameter / measured),
            (float)(volume * perHa), (float)(basal * perHa), (float)(all * perHa), all == 0 ? 0 : (float)(health / all),
            all == 0 ? 0 : (float)damaged / all, all == 0 ? 0 : (float)(age / all), all == 0 ? ForestSpecies.None : (ForestSpecies)main);
    }
}

internal sealed partial class ForestryLogistics
{
    /// <summary>Survey history per compartment number, oldest first.</summary>
    internal readonly Dictionary<int, List<StandSurvey>> Surveys = new();
    internal const int SurveyHistoryLimit = 200;

    internal void AddSurvey(int compartment, StandSurvey survey)
    {
        if (!Surveys.TryGetValue(compartment, out var list)) Surveys.Add(compartment, list = new());
        // A second survey in the same forest year replaces the first.
        if (list.Count > 0 && Math.Floor(list[^1].Year) == Math.Floor(survey.Year)) list[^1] = survey;
        else list.Add(survey);
        if (list.Count > SurveyHistoryLimit) list.RemoveAt(0);
        SurveyRevision++;
    }

    internal int SurveyRevision { get; private set; }
    /// <summary>The forest year whose annual surveys were issued; saved, so a reload does not skip or repeat a round.</summary>
    internal int SurveyedYear = int.MinValue;
    internal IReadOnlyList<StandSurvey> SurveysOf(int compartment) =>
        Surveys.TryGetValue(compartment, out var list) ? list : Array.Empty<StandSurvey>();
}

partial class SimulationWorld
{

    internal void RecordStandSurvey(ForestCompartment parcel)
    {
        Logistics.AddSurvey(parcel.Number, StandSurvey.Measure(forest, parcel.Tiles, TileArea));
        Logistics.Status = $"{Logistics.CompartmentName(parcel.Number)} · felmérés kész.";
    }

    /// <summary>Once a forest year every compartment is surveyed: by a forester where the estate is supervised.</summary>
    private IEnumerable<int> AnnualSurveysWork()
    {
        int year = (int)Math.Floor(forest.ForestYear + 1e-9);
        if (Logistics.SurveyedYear == int.MinValue) { Logistics.SurveyedYear = year; yield break; }
        if (year <= Logistics.SurveyedYear) yield break;
        Logistics.SurveyedYear = year;
        foreach (var parcel in Logistics.Compartments) {
            yield return 1;
            if (!Logistics.SupervisionActive) { Logistics.AddSurvey(parcel.Number, StandSurvey.Measure(forest, parcel.Tiles, TileArea)); continue; }
            if (Logistics.HasPendingSurvey(parcel.Number) || !Logistics.AccessOf(parcel).Connected) continue;
            Logistics.QueueForesterOrder(parcel, parcel.Tiles[0], 0, 0, null, forest.ForestYear, ForesterJobKind.Survey, announce: false);
        }
    }
}
